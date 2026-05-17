package endpoint

import (
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/gatewayd/gconf"
	"fs1/gatewayd/maintenance"
	"fs1/gatewayd/route/rtutil"
	"fs1/gatewayd/selector"
	"fs1/proto/c2e"
	"fs1/proto/e2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	packet := &c2e.FStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	var platform cms.EClientPlatform
	if err := platform.Set(packet.Platform); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	version, err := selector.DecodeAppVersion(packet.Version)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	needUpdate, forceUpdate := selector.IsUpdateNeededVersion(platform, version)
	maintanenceOn, maintanenceStart, maintanenceEnd := maintenance.GetCurMaintanenceInfo()
	redirectionType := selector.GetRedirectionType(platform, version)
	needReview := false
	if redirectionType == gconf.Review {
		needReview = true
		maintanenceOn = false
	}

	// Phase A0 walking skeleton: try Redis registry first, fall back to static
	// URL on miss/error. Walking-skeleton P2C is "pick first" — Phase E2 will
	// replace with real Power-of-Two-Choices comparing ccu.
	serverUrl := resolveDynamicUrl("lobbyd", gconf.SvcUrls[redirectionType].Lobbyd)
	chatUrl := resolveDynamicUrl("pushd", gconf.SvcUrls[redirectionType].Chat)

	out := &e2c.FStatus{
		Locale:           gconf.UserSvcConfig.Locale,
		NeedUpdate:       needUpdate,
		ForceUpdate:      forceUpdate,
		NeedReview:       needReview,
		MaintenanceOn:    maintanenceOn,
		MaintenanceStart: maintanenceStart,
		MaintenanceEnd:   maintanenceEnd,
		PatchUrl:         gconf.SvcUrls[redirectionType].Patch,
		ServerUrl:        serverUrl,
		ChatUrl:          chatUrl,
		PreferenceUrl:    gconf.SvcUrls[redirectionType].Preference,
		KvForClient:      gconf.KvForClent,
	}
	c.JSON(http.StatusOK, out)
}

// resolveDynamicUrl reads the live node list from the Redis registry and
// returns one node's URL. On Redis miss / no live entries / error, falls back
// to staticFallback so gatewayd degrades gracefully when registry is empty
// (e.g. fresh deployment before any lobbyd has registered).
//
// Walking-skeleton: returns nodes[0].Addr. Phase E2 will replace with P2C
// (Power-of-Two-Choices comparing ccu) and stale-entry filtering.
func resolveDynamicUrl(serviceType, staticFallback string) string {
	if wredis.Client() == nil {
		return staticFallback
	}
	nodes, err := wredis.ListLive(serviceType)
	if err != nil {
		zapper.Warn("wredis.ListLive failed — using static fallback",
			"ServiceType", serviceType, "Error", err)
		return staticFallback
	}
	if len(nodes) == 0 {
		return staticFallback
	}
	// Walking-skeleton: first node. Convention: addr stored as "host:port";
	// gatewayd prepends "http://" (TLS termination at ALB in production).
	return "http://" + nodes[0].Addr
}
