package main

import (
	"flag"
	"fmt"
	"strings"

	migrate "github.com/rubenv/sql-migrate"
)

type FUpCommand struct{}

func (*FUpCommand) Help() string {
	helpText := `
Usage: mig up [options] ...

  Migrates the database to the most recent version available.

Options:

  -limit=0               Limit the number of migrations (0 = unlimited).
  -version               Run migrate up to a specific version, eg: the version number of migration 1_initial.sql is 1.
  -dryrun                Don't apply migrations, just print them.

`
	return strings.TrimSpace(helpText)
}

func (*FUpCommand) Synopsis() string {
	return "Migrates the database to the most recent version available"
}

func (this *FUpCommand) Run(args []string) error {
	var limit int
	var version int64
	var dryrun bool

	cmdFlags := flag.NewFlagSet("up", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }
	cmdFlags.IntVar(&limit, "limit", 0, "Max number of migrations to apply.")
	cmdFlags.Int64Var(&version, "version", -1, "Migrate up to a specific version.")
	cmdFlags.BoolVar(&dryrun, "dryrun", false, "Don't apply migrations, just print them.")

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	return applyMigrations(migrate.Up, dryrun, limit, version)
}
