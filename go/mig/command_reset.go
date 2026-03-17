package main

import (
	"context"
	"flag"
	"fmt"
	"fs1/common/zapper"
	"fs1/mig/gconf"
	"strings"

	"github.com/redis/go-redis/v9"
)

type FResetCommand struct{}

func (*FResetCommand) Help() string {
	helpText := `
Usage: mig reset ...

  Drop database if exists and create empty database

`
	return strings.TrimSpace(helpText)
}

func (*FResetCommand) Synopsis() string {
	return "Drop database if exists and create empty database"
}

func (this *FResetCommand) Run(args []string) error {
	cmdFlags := flag.NewFlagSet("reset", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	db, name, err := getConnectionWithoutSelectingDb()
	if err != nil {
		return err
	}
	zapper.Debug("Database name extracted", "Name", name)

	dropQuery := fmt.Sprintf("DROP DATABASE IF EXISTS %s", name)
	_, err = db.Exec(dropQuery)
	if err != nil {
		return err
	}

	createQuery := fmt.Sprintf(
		"CREATE DATABASE %s CHARACTER SET = utf8mb4 COLLATE = utf8mb4_unicode_ci", name)
	_, err = db.Exec(createQuery)
	if err != nil {
		zapper.Warn("Removed database but failed to create", "Name", name)
		return err
	}

	zapper.Info("Reset database complete", "Name", name)

	if err := redisFlushDb(); err != nil {
		zapper.Warn("Failed to flush redis db", "Error", err,
			"Address", gconf.RedisEnv.Addr, "Db", gconf.RedisEnv.Db)
		return nil
	}

	return nil
}

func redisFlushDb() error {
	ctx := context.Background()

	if gconf.RedisEnv.Clustered {
		client := redis.NewClusterClient(&redis.ClusterOptions{
			Addrs:    []string{gconf.RedisEnv.Addr},
			Password: gconf.RedisEnv.Password,
		})

		if err := client.Ping(ctx).Err(); err != nil {
			return err
		}

		if err := client.FlushAll(ctx).Err(); err != nil {
			return fmt.Errorf("cannot flushall redis: %w", err)
		}

		zapper.Info("Flushed all redis cluster", "Address", gconf.RedisEnv.Addr)
	} else {
		client := redis.NewClient(&redis.Options{
			Addr:     gconf.RedisEnv.Addr,
			Password: gconf.RedisEnv.Password,
			DB:       gconf.RedisEnv.Db,
		})

		if err := client.Ping(ctx).Err(); err != nil {
			return err
		}

		if err := client.FlushDB(ctx).Err(); err != nil {
			return fmt.Errorf("cannot flush redis db: %w", err)
		}

		zapper.Info("Flushed redis db", "Address", gconf.RedisEnv.Addr, "Db", gconf.RedisEnv.Db)
	}

	return nil
}
