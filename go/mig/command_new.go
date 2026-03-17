package main

import (
	"errors"
	"flag"
	"fmt"
	"fs1/common/timeop"
	"fs1/mig/gconf"
	"os"
	"path"
	"strings"
	"text/template"
)

var templateContent = `
-- +migrate Up

-- +migrate Down
`
var tpl = template.Must(template.New("new_migration").Parse(templateContent))

type FNewCommand struct{}

func (*FNewCommand) Help() string {
	helpText := `
Usage: mig new name

  Create a new database migration.

Options:

  name                   The name of the migration
`
	return strings.TrimSpace(helpText)
}

func (*FNewCommand) Synopsis() string {
	return "Create a new migration"
}

func (this *FNewCommand) Run(args []string) error {
	cmdFlags := flag.NewFlagSet("new", flag.ContinueOnError)
	cmdFlags.Usage = func() { fmt.Println(this.Help()) }

	if len(args) < 1 {
		return errors.New("A name for the migration is needed")
	}

	if err := cmdFlags.Parse(args); err != nil {
		return err
	}

	return createMigration(cmdFlags.Arg(0))
}

func createMigration(name string) error {
	env := &gconf.DbEnv

	if _, err := os.Stat(env.Dir); os.IsNotExist(err) {
		return err
	}

	fileName := fmt.Sprintf("%s-%s.sql", timeop.UnixSecNow().Format("20060102150405"), strings.TrimSpace(name))
	pathName := path.Join(env.Dir, fileName)
	f, err := os.Create(pathName)
	if err != nil {
		return err
	}
	defer func() { _ = f.Close() }()

	if err := tpl.Execute(f, nil); err != nil {
		return err
	}

	fmt.Println(fmt.Sprintf("Created migration %s", pathName))
	return nil
}
