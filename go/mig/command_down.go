package main

import (
	"flag"
	"fmt"
	"strings"

	migrate "github.com/rubenv/sql-migrate"
)

type FDownCommand struct{}

func (*FDownCommand) Help() string {
	helpText := `
Usage: mig down [options] ...

  Undo a database migration.

Options:

  -limit=1               Limit the number of migrations (0 = unlimited).
  -version               Run migrate down to a specific version, eg: the version number of migration 1_initial.sql is 1.
  -dryrun                Don't apply migrations, just print them.

`
	return strings.TrimSpace(helpText)
}

func (*FDownCommand) Synopsis() string {
	return "Undo a database migration"
}

func (this *FDownCommand) Run(args []string) error {
	var limit int
	var version int64
	var dryrun bool

	cmdFlags := flag.NewFlagSet("down", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }
	cmdFlags.IntVar(&limit, "limit", 1, "Max number of migrations to apply.")
	cmdFlags.Int64Var(&version, "version", -1, "Migrate down to a specific version.")
	cmdFlags.BoolVar(&dryrun, "dryrun", false, "Don't apply migrations, just print them.")

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	return applyMigrations(migrate.Down, dryrun, limit, version)
}
