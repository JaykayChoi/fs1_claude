package main

import (
	"flag"
	"fmt"
	"fs1/mig/gconf"
	"strings"

	migrate "github.com/rubenv/sql-migrate"
)

type FSkipCommand struct{}

func (*FSkipCommand) Help() string {
	helpText := `
Usage: mig skip [options] ...

  Set the database level to the most recent version available, without actually running the migrations.

Options:

  -limit=0               Limit the number of migrations (0 = unlimited).

`
	return strings.TrimSpace(helpText)
}

func (*FSkipCommand) Synopsis() string {
	return "Sets the database level to the most recent version available, without running the migrations"
}

func (this *FSkipCommand) Run(args []string) error {
	var limit int

	cmdFlags := flag.NewFlagSet("up", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }
	cmdFlags.IntVar(&limit, "limit", 0, "Max number of migrations to skip.")

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	return skipMigrations(migrate.Up, limit)
}

func skipMigrations(dir migrate.MigrationDirection, limit int) error {
	env := &gconf.DbEnv

	db, dialect, err := getConnection()
	if err != nil {
		return err
	}
	defer db.Close()

	source := migrate.FileMigrationSource{
		Dir: env.Dir,
	}

	n, err := migrate.SkipMax(db, dialect, source, dir, limit)
	if err != nil {
		return fmt.Errorf("Migration failed: %w", err)
	}

	switch n {
	case 0:
		fmt.Println("All migrations have already been applied")
	case 1:
		fmt.Println("Skipped 1 migration")
	default:
		fmt.Println(fmt.Sprintf("Skipped %d migrations", n))
	}

	return nil
}
