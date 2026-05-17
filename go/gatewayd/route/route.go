package route

import (
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/gatewayd/gconf"
)

func Init(svcs []*websvc.FWebSvc) {
	initLogger()

	for _, w := range svcs {
		initRoute(w)
	}
}

func initRoute(w *websvc.FWebSvc) {
	if len(gconf.TrustedProxies) > 0 {
		w.Engine().SetTrustedProxies(gconf.TrustedProxies)
		zapper.Info("TrustedProxies enabled", "Addresses", gconf.TrustedProxies)
	} else {
		w.Engine().SetTrustedProxies(nil)
		zapper.Debug("TrustedProxies disabled")
	}

	w.Engine().Use(ginLogger)
	w.Configure()
}
