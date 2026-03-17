package main

import (
	"fs1/botv/ctrl"
	"fs1/botv/gconf"
	"fs1/botv/net"
	"fs1/botv/ui"
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/zapper"
)

func main() {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	defer app.Cleanup()

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "error", err)
	}

	if err := cms.Init("", ""); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	net.Init()
	controller := ctrl.NewController()
	ui.Run(controller)

	controller.Terminate()
}
