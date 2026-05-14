package fleet

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/fleet/status", handleStatus)
	secure.POST("/fleet/target", handleTarget)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
// Mirrors facility.handleStatus.
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	fleet := s.Store().Fleet
	if fleet == nil {
		loaded, err := wdb.LoadFleet(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().Fleet = loaded
		fleet = loaded
	}

	out := &l2c.FFleetStatus{
		Fleets: toProtoFleets(fleet),
	}

	c.JSON(http.StatusOK, out)
}

// handleTarget sets a fleet's target position and move_start_dt (= now).
// Memory + DB updated; response carries the updated co.FFleet.
func handleTarget(c *gin.Context) {
	packet := &c2l.FFleetTarget{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	fleet := s.Store().Fleet
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := fleet.MapByIdx[packet.FleetIdx]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	now := timeop.UnixSecNow()

	if err := wdb.SetFleetTarget(s.UserId(), packet.FleetIdx,
		packet.PosX, packet.PosY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	item.TargetPosX = packet.PosX
	item.TargetPosY = packet.PosY
	item.MoveStartTime = now

	c.JSON(http.StatusOK, &l2c.FFleetTarget{Fleet: toProtoFleet(item)})
}

func toProtoFleets(fleet *genv.FFleet) []co.FFleet {
	result := make([]co.FFleet, 0, fleet.Count())
	for _, item := range fleet.MapByIdx {
		result = append(result, toProtoFleet(item))
	}
	return result
}

func toProtoFleet(f *genv.FFleetItem) co.FFleet {
	moveStartUs := cms.FI64Id(0)
	if !f.MoveStartTime.IsZero() {
		moveStartUs = cms.FI64Id(f.MoveStartTime.Unix())
	}
	return co.FFleet{
		No:          f.Idx,
		PosX:        f.PosX,
		PosY:        f.PosY,
		TargetPosX:  f.TargetPosX,
		TargetPosY:  f.TargetPosY,
		MoveStartUs: moveStartUs,
	}
}
