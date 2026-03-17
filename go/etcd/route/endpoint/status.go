package endpoint

import (
	"fs1/cms"
	"fs1/etcd/gconf"
	"fs1/etcd/maintenance"
	"fs1/etcd/route/rtutil"
	"fs1/etcd/selector"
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

	out := &e2c.FStatus{
		Locale:           gconf.PlayerSvcConfig.Locale,
		NeedUpdate:       needUpdate,
		ForceUpdate:      forceUpdate,
		NeedReview:       needReview,
		MaintenanceOn:    maintanenceOn,
		MaintenanceStart: maintanenceStart,
		MaintenanceEnd:   maintanenceEnd,
		PatchUrl:         gconf.SvcUrls[redirectionType].Patch,
		ServerUrl:        gconf.SvcUrls[redirectionType].Lobbyd,
		ChatUrl:          gconf.SvcUrls[redirectionType].Chat,
		PreferenceUrl:    gconf.SvcUrls[redirectionType].Preference,
		KvForClient:      gconf.KvForClent,
	}
	c.JSON(http.StatusOK, out)
}
