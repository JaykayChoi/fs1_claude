package main

import (
	"flag"
	"fs1/common/app"
	"fs1/common/zapper"
	"fs1/runner/aws"
	"fs1/runner/gconf"
	"fs1/runner/process"
	"fs1/runner/ui"
)

var gAwsMode *bool
var gCmd *string
var gProfile *string
var gRegion *string
var gEc2 *string
var gInstType *string
var gHostedZone *string
var gR53Record *string

func main() {
	initFlags()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	defer app.Cleanup()

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "error", err)
	}

	if err := process.CleanOnStart(); err != nil {
		zapper.Fatal("Cannot clean on start", "error", err)
	}

	if *gAwsMode {
		aws.RunCommand(*gCmd, *gProfile, *gRegion, *gEc2, *gInstType, *gHostedZone, *gR53Record)
	} else {
		mainWin := ui.CreateMainWindow(gconf.AppName)
		mainWin.SetContent()
		mainWin.ShowAndRun()
	}
}

func initFlags() {
	gAwsMode = flag.Bool("aws", false, "If you give aws flag then it will run in aws mode")
	gCmd = flag.String("cmd", "list", "list, start, stop, modify, upsert")
	gProfile = flag.String("profile", "default", "AWS profile name")
	gRegion = flag.String("region", "ap-northeast-2", "AWS region")
	gEc2 = flag.String("ec2", "", "EC2 instance id")
	gInstType = flag.String("type", "t2.micro", "EC2 instance type")
	gHostedZone = flag.String("hostedZone", "", "Hosted zone id")
	gR53Record = flag.String("record", "", "route53 record name to update")

	flag.Parse()
}
