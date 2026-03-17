package main

import (
	"database/sql"
	"fmt"
	"fs1/common/zapper"
	"fs1/mig/gconf"
	"strings"

	migrate "github.com/rubenv/sql-migrate"

	_ "github.com/go-sql-driver/mysql"
)

type ICommand interface {
	// Help should return long-form help text that includes the command-line
	// usage, a brief few sentences explaining the function of the command,
	// and the complete list of flags the command accepts.
	Help() string

	// Run should run the actual command with the given CLI instance and
	// command-line arguments. It should return the exit status when it is
	// finished.
	//
	// There are a handful of special exit codes this can return documented
	// above that change behavior.
	Run(args []string) error

	// Synopsis should return a one-line, short synopsis of the command.
	// This should be less than 50 characters ideally.
	Synopsis() string
}

func applyMigrations(dir migrate.MigrationDirection, dryrun bool, limit int, version int64) error {
	env := &gconf.DbEnv

	db, dialect, err := getConnection()
	if err != nil {
		return err
	}
	defer db.Close()

	source := migrate.FileMigrationSource{
		Dir: env.Dir,
	}

	var migrations []*migrate.PlannedMigration

	if version >= 0 {
		migrations, _, err = migrate.PlanMigrationToVersion(db, dialect, source, dir, version)
	} else {
		migrations, _, err = migrate.PlanMigration(db, dialect, source, dir, limit)
	}

	if err != nil {
		return fmt.Errorf("Cannot plan migration: %w", err)
	}

	if dryrun {
		for _, m := range migrations {
			printMigration(m, dir)
		}
	} else {
		for _, m := range migrations {
			printMigrationId(m, dir)
		}

		var n int

		if version >= 0 {
			n, err = migrate.ExecVersion(db, dialect, source, dir, version)
		} else {
			n, err = migrate.ExecMax(db, dialect, source, dir, limit)
		}

		if err != nil {
			return fmt.Errorf("Migration failed: %w", err)
		}

		zapper.Info("Applied migrations", "Count", n)
	}

	return nil
}

func printMigration(m *migrate.PlannedMigration, dir migrate.MigrationDirection) {
	if dir == migrate.Up {
		fmt.Println(fmt.Sprintf("==> Would apply migration %s (up)", m.Id))
		for _, q := range m.Up {
			fmt.Println(q)
		}
	} else if dir == migrate.Down {
		fmt.Println(fmt.Sprintf("==> Would apply migration %s (down)", m.Id))
		for _, q := range m.Down {
			fmt.Println(q)
		}
	} else {
		panic("Not reached")
	}
}

func printMigrationId(m *migrate.PlannedMigration, dir migrate.MigrationDirection) {
	if dir == migrate.Up {
		zapper.Info("Would apply migration", "Direction", "Up", "Id", m.Id)
	} else if dir == migrate.Down {
		zapper.Info("Would apply migration", "Direction", "Down", "Id", m.Id)
	} else {
		panic("Not reached")
	}
}

func getConnection() (*sql.DB, string, error) {
	env := &gconf.DbEnv
	db, err := sql.Open(env.Dialect, env.DataSource)
	if err != nil {
		return nil, "", fmt.Errorf("cannot connect to database: %w", err)
	}

	return db, env.Dialect, nil
}

func getConnectionWithoutSelectingDb() (*sql.DB, string, error) {
	env := &gconf.DbEnv
	ds := env.DataSource
	start := strings.Index(ds, "/")
	if start == -1 {
		return nil, "", fmt.Errorf("no database name in datasource")
	}
	end := strings.Index(ds, "?")
	if end == -1 {
		end = len(ds)
	}
	dbName := ds[start+1 : end]
	dsNew := strings.ReplaceAll(ds, dbName, "")

	db, err := sql.Open(env.Dialect, dsNew)
	if err != nil {
		return nil, "", fmt.Errorf("cannot connect to database: %w", err)
	}

	return db, dbName, nil
}
