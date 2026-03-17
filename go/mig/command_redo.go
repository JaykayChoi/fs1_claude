package main

import (
	"flag"
	"fmt"
	"fs1/mig/gconf"
	"strings"

	migrate "github.com/rubenv/sql-migrate"
)

type FRedoCommand struct{}

func (*FRedoCommand) Help() string {
	helpText := `
Usage: mig redo [options] ...

  Reapply the last migration.

Options:

  -dryrun                Don't apply migrations, just print them.

`
	return strings.TrimSpace(helpText)
}

func (*FRedoCommand) Synopsis() string {
	return "Reapply the last migration"
}

func (this *FRedoCommand) Run(args []string) error {
	var dryrun bool

	cmdFlags := flag.NewFlagSet("redo", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }
	cmdFlags.BoolVar(&dryrun, "dryrun", false, "Don't apply migrations, just print them.")

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	env := &gconf.DbEnv

	db, dialect, err := getConnection()
	if err != nil {
		return err
	}
	defer db.Close()

	source := migrate.FileMigrationSource{
		Dir: env.Dir,
	}

	migrations, _, err := migrate.PlanMigration(db, dialect, source, migrate.Down, 1)
	if err != nil {
		return err
	} else if len(migrations) == 0 {
		fmt.Println("Nothing to do!")
		return nil
	}

	if dryrun {
		printMigration(migrations[0], migrate.Down)
		printMigration(migrations[0], migrate.Up)
	} else {
		_, err := migrate.ExecMax(db, dialect, source, migrate.Down, 1)
		if err != nil {
			return err
		}

		_, err = migrate.ExecMax(db, dialect, source, migrate.Up, 1)
		if err != nil {
			return err
		}

		fmt.Println(fmt.Sprintf("Reapplied migration %s.", migrations[0].Id))
	}

	return nil
}
