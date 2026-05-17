package gm

import (
	"fs1/gatewayd/gconf"
	"fs1/gatewayd/maintenance"
	"fs1/gatewayd/route/rtutil"
	"fs1/gatewayd/selector"
	"fs1/proto/e2g"
	"fs1/proto/g2e"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleVersionStatus(c *gin.Context) {
	packet := &g2e.FVersionStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	vInfo, err := selector.RefreshVersion()
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	out := &e2g.FVersionStatus{
		BucketName:  gconf.S3Config.BucketName,
		ObjectKey:   gconf.S3Config.VObjectKey,
		VersionInfo: *vInfo,
	}
	c.JSON(http.StatusOK, out)
}

func handleMaintenanceStatus(c *gin.Context) {
	packet := &g2e.FMaintenanceStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	mInfo, err := maintenance.RefreshMaintenance()
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	out := &e2g.FMaintenanceStatus{
		BucketName:             gconf.S3Config.BucketName,
		ObjectKey:              gconf.S3Config.MObjectKey,
		ScheduledOn:            mInfo.ScheduledOn,
		ScheduledStartCron:     gconf.MaintenanceSchedule.StartCron,
		ScheduledDurationInMin: int32(gconf.MaintenanceSchedule.DurationInMin),
		TemporaryStart:         mInfo.TemporaryStart,
		TemporaryEnd:           mInfo.TemporaryEnd,
	}
	c.JSON(http.StatusOK, out)
}
