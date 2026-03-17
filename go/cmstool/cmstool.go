package main

import (
	"flag"
	"fs1/cmstool/internal"
	"fs1/codegen/option"
	"fs1/codegen/schema"
	"fs1/common/app"
	"fs1/common/zapper"
	"os"
	"strings"
)

const appName string = "cmstool"
const appShortName string = "CT"

var gRunEnv string
var gFilterArg string
var gFilterByFile bool
var gOutput string

type fMapFileFilter map[string]bool

func main() {
	initFlag()

	app.Init(&app.FContext{
		Name:      appName,
		ShortName: appShortName,
		RunEnv:    gRunEnv,
	})

	defer app.Cleanup()

	// share common option with codegen
	option.ChooseOutputfile(gOutput)

	filter := initFilter(gFilterArg)

	internal.Init(gFilterByFile)

	if err := schema.Init("../codegen/schema", schema.UsageExport); err != nil {
		zapper.Error("Failed to init codegen schema", "Error", err.Error())
		os.Exit(1)
	}

	zapper.Info("Loaded schema")

	if err := internal.Export(filter); err != nil {
		zapper.Fatal("Cannot export", "Error", err.Error())
	}
}

func (this fMapFileFilter) Filter(name string) bool {
	if len(this) == 0 {
		return true
	}

	return this[strings.ToUpper(name)]
}

func initFlag() {
	flag.StringVar(&gRunEnv, "env", "development", "run environment of development or production")
	flag.StringVar(&gFilterArg, "filter", "", "sheet name to export ex) -filter=a,b,c")
	flag.BoolVar(&gFilterByFile, "file", false, "use file name to filter instead of sheet name")
	flag.StringVar(&gOutput, "output", "all", "output of all, golang, or unity")
	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func initFilter(args string) fMapFileFilter {
	filter := make(map[string]bool)
	if args == "" {
		zapper.Info("No filter")
		return filter
	}

	params := strings.Split(args, ",")

	for _, v := range params {
		filter[strings.ToUpper(v)] = true
	}

	zapper.Info("Filter", "Filter", filter, "Params", params)

	return filter
}
