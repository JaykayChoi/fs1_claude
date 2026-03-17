package main

import (
	"flag"
	"fmt"
	"fs1/common/app"
	"fs1/common/zapper"
	"fs1/mig/gconf"
	"os"
)

var gRunEnv string
var gCommandMap map[string]ICommand
var gCmdName string
var gCmdArgs []string

func main() {
	code := realMain()
	os.Exit(code)
}

func realMain() int {
	initFlag()

	app.Init(&app.FContext{
		Name:              gconf.AppName,
		ShortName:         gconf.AppShortName,
		RunEnv:            gRunEnv,
		IgnoreUnusedFlags: true,
	})

	defer app.Cleanup()

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "error", err)
	}

	if err := gCommandMap[gCmdName].Run(gCmdArgs); err != nil {
		zapper.Error("Failed to run", "Command", gCmdName, "Error", err)
		return 1
	}

	return 0
}

func initFlag() {
	gCommandMap = map[string]ICommand{
		"reset":  &FResetCommand{},
		"up":     &FUpCommand{},
		"down":   &FDownCommand{},
		"redo":   &FRedoCommand{},
		"status": &FStatusCommand{},
		"new":    &FNewCommand{},
		"skip":   &FSkipCommand{},
	}

	cmdIndex := findCommandArg()
	if cmdIndex == -1 {
		printUsage()
		os.Exit(1)
	}

	args := os.Args[1:cmdIndex]

	cmdFlags := flag.NewFlagSet("cli", flag.ContinueOnError)
	cmdFlags.StringVar(&gRunEnv, "env", "development", "run environment of development or production")
	usage := cmdFlags.Bool("help", false, "show usage")

	cmdFlags.Parse(args)

	gCmdName = os.Args[cmdIndex]
	gCmdArgs = os.Args[cmdIndex+1:]

	if *usage {
		fmt.Println(gCommandMap[gCmdName].Help())
		os.Exit(0)
	}
}

func findCommandArg() int {
	for i, v := range os.Args[1:] {
		if _, ok := gCommandMap[v]; ok {
			// it is command
			return i + 1
		}
	}
	return -1
}

func printUsage() {
	fmt.Println("Usage: mig [-help] [-env <environment>] <command> [<args>]")
	fmt.Println("")
	fmt.Println("Available commands are:")
	for k, v := range gCommandMap {
		fmt.Printf("    %-10s%s\n", k, v.Synopsis())
	}
	fmt.Println("")
}
