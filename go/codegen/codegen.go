package main

import (
	"flag"
	"fs1/codegen/cmspro"
	"fs1/codegen/localepro"
	"fs1/codegen/option"
	"fs1/codegen/protopro"
	"fs1/codegen/schema"
	protoschema "fs1/codegen/schema/proto"
	"fs1/common/app"
	"fs1/common/zapper"
	"os"
)

const appName string = "codegen"
const appShortName string = "CG"

var gRunEnv string
var gOutput string
var gTarget string

func main() {
	initFlag()

	app.Init(&app.FContext{
		Name:      appName,
		ShortName: appShortName,
		RunEnv:    gRunEnv,
	})

	defer app.Cleanup()

	option.ChooseOutputfile(gOutput)
	option.ChooseTarget(gTarget)
	genCms()
	genProto()
	genLocalization()
}

func initFlag() {
	flag.StringVar(&gRunEnv, "env", "development", "run environment of development or production")
	flag.StringVar(&gOutput, "output", "all", "output of all, golang, or unity")
	flag.StringVar(&gTarget, "target", "all", "target of all, cms or proto")
	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func genCms() {
	if !option.ShouldTargetCms() {
		return
	}

	if err := schema.Init("./schema", schema.UsageCodegen); err != nil {
		zapper.Fatal("Failed to initialize schema", "Error", err)
	}

	if err := cmspro.Init(); err != nil {
		zapper.Fatal("Failed to initialize cmspro", "Error", err)
	}

	if err := cmspro.Golang(); err != nil {
		zapper.Fatal("Cannot produce cms golang", "Error", err)
	}

	if err := cmspro.Unity(); err != nil {
		zapper.Fatal("Cannot produce cms unity", "Error", err)
	}
}

func genProto() {
	if !option.ShouldTargetProto() {
		return
	}

	if err := protoschema.Init(); err != nil {
		zapper.Fatal("Failed to initialize protocol schema", "Error", err)
	}

	if err := protopro.Init(); err != nil {
		zapper.Fatal("Failed to initialize protocol", "Error", err)
	}

	if err := protopro.Golang(); err != nil {
		zapper.Fatal("Cannot produce protocol golang", "Error", err)
	}

	if err := protopro.Unity(); err != nil {
		zapper.Fatal("Cannot produce protocol unity", "Error", err)
	}
}

func genLocalization() {
	if !option.ShouldTargetLocalization() {
		return
	}

	if err := localepro.Sync(); err != nil {
		zapper.Fatal("Cannot sync ServerError localization", "Error", err)
	}
}
