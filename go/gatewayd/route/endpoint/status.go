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

	// "NA" parses to a valid enum value but the Redirect map is only populated
	// for NA+1..Max, so NA is not a serviceable platform — reject it explicitly
	// rather than letting it flow through the selector.
	if platform == cms.ClientPlatformNA {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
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

	// Phase E2: live node 선택은 wredis.PickP2C — 무작위 2-sample 후 lower-ccu 승.
	// registry miss / error 시 static fallback 유지.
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

// fnP2CIntn — E2 P2C random source 의 테스트 seam. nil 이면 wredis.PickP2C 의
// 기본 (math/rand/v2) 사용. 단위 테스트가 deterministic intn 주입해 lower-ccu
// 선택 검증.
var fnP2CIntn func(int) int

// resolveDynamicUrl reads the live node list from the Redis registry and
// returns one node's URL using Power-of-Two-Choices (lower ccu wins). On Redis
// miss / no live entries / error, falls back to staticFallback so gatewayd
// degrades gracefully when registry is empty (e.g. fresh deployment before any
// lobbyd has registered).
//
// addr convention: "host:port" — gatewayd prepends "http://" (TLS termination
// at ALB in production).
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
	return "http://" + wredis.PickP2C(nodes, fnP2CIntn).Addr
}
