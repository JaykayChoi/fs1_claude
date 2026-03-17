package main

import (
	"flag"
	"fmt"
	"fs1/common/zapper"
	"fs1/mig/gconf"
	"os"
	"strings"
	"time"

	"github.com/olekukonko/tablewriter"

	migrate "github.com/rubenv/sql-migrate"
)

type FStatusCommand struct{}

func (*FStatusCommand) Help() string {
	helpText := `
Usage: mig status ...

  Show migration status.

`
	return strings.TrimSpace(helpText)
}

func (*FStatusCommand) Synopsis() string {
	return "Show migration status"
}

func (this *FStatusCommand) Run(args []string) error {
	cmdFlags := flag.NewFlagSet("status", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }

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
	migrations, err := source.FindMigrations()
	if err != nil {
		return err
	}

	records, err := migrate.GetMigrationRecords(db, dialect)
	if err != nil {
		return err
	}

	table := tablewriter.NewWriter(os.Stdout)
	table.SetHeader([]string{"Migration", "Applied"})
	table.SetColWidth(60)

	rows := make(map[string]*fStatusRow)

	for _, m := range migrations {
		rows[m.Id] = &fStatusRow{
			Id:       m.Id,
			Migrated: false,
		}
	}

	for _, r := range records {
		if rows[r.Id] == nil {
			zapper.Warn("Could not find migration file", "File", r.Id)
			continue
		}

		rows[r.Id].Migrated = true
		rows[r.Id].AppliedAt = r.AppliedAt
	}

	for _, m := range migrations {
		if rows[m.Id] != nil && rows[m.Id].Migrated {
			table.Append([]string{
				m.Id,
				rows[m.Id].AppliedAt.String(),
			})
		} else {
			table.Append([]string{
				m.Id,
				"no",
			})
		}
	}

	table.Render()

	return nil
}

type fStatusRow struct {
	Id        string
	Migrated  bool
	AppliedAt time.Time
}
