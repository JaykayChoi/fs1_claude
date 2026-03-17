package gconf

import (
	"fmt"
	"fs1/common/config"

	migrate "github.com/rubenv/sql-migrate"
)

const AppName string = "mig"
const AppShortName string = "MG"

type FDbEnv struct {
	Dialect       string `yaml:"dialect"`
	DataSource    string `yaml:"datasource"`
	Dir           string `yaml:"dir"`
	TableName     string `yaml:"table"`
	SchemaName    string `yaml:"schema"`
	IgnoreUnknown bool   `yaml:"ignoreunknown"`
}

type FRedisEnv struct {
	Clustered bool
	Addr      string
	Password  string
	Db        int
}

var RunEnv string
var Version string
var DbEnv FDbEnv
var RedisEnv FRedisEnv

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()
	Version = config.GetString("version")

	if err := initDbEnv(); err != nil {
		return err
	}

	if err := initRedisEnv(); err != nil {
		return err
	}

	return nil
}

func initDbEnv() error {
	cfg := config.Sub("database")
	if cfg.Viper == nil {
		return fmt.Errorf("no database config")
	}

	DbEnv.Dialect = cfg.GetString("dialect")
	if DbEnv.Dialect != "mysql" {
		return fmt.Errorf("bad dialect %s: only mysql is supported", DbEnv.Dialect)
	}

	DbEnv.DataSource = cfg.GetString("datasource")
	DbEnv.Dir = cfg.GetString("dir")

	DbEnv.TableName = cfg.GetString("table")
	migrate.SetTable(DbEnv.TableName)

	if cfg.IsSet("schema") {
		DbEnv.SchemaName = cfg.GetString("schema")
		migrate.SetSchema(DbEnv.SchemaName)
	}

	DbEnv.IgnoreUnknown = cfg.GetBool("ignoreunknown")
	migrate.SetIgnoreUnknown(DbEnv.IgnoreUnknown)

	return nil
}

func initRedisEnv() error {
	cfg := config.Sub("redis")
	if cfg.Viper == nil {
		return fmt.Errorf("no redis config")
	}

	RedisEnv.Clustered = cfg.GetBool("clustered")
	RedisEnv.Addr = cfg.GetString("addr")
	if RedisEnv.Addr == "" {
		return fmt.Errorf("empty redis addr")
	}
	RedisEnv.Password = cfg.GetString("password")
	RedisEnv.Db = cfg.GetInt("db")

	return nil
}
