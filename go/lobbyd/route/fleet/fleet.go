package fleet

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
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
	secure.POST("/fleet/arrive", handleArrive)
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

// handleTarget records the client-reported current position + new target
// position + move_start_dt (= now) for a fleet. Storing the current position
// alongside the target lets a mid-flight retarget resume from where the client
// actually is, not a stale pre-move snapshot. When PosX/Y == TargetPosX/Y the
// fleet is interpreted as stationary (used by the client arrival ACK to flip
// the server-side "moving" state off).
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
		packet.PosX, packet.PosY, packet.TargetPosX, packet.TargetPosY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	item.PosX = packet.PosX
	item.PosY = packet.PosY
	item.TargetPosX = packet.TargetPosX
	item.TargetPosY = packet.TargetPosY
	item.MoveStartTime = now

	rtutil.Log(c,
		zapper.Int("FleetIdx", int(packet.FleetIdx)),
		zapper.Int("PosX", int(packet.PosX)), zapper.Int("PosY", int(packet.PosY)),
		zapper.Int("TargetPosX", int(packet.TargetPosX)), zapper.Int("TargetPosY", int(packet.TargetPosY)))

	c.JSON(http.StatusOK, &l2c.FFleetTarget{Fleet: toProtoFleet(item)})
}

// handleArrive snaps the fleet's PosX/Y to its existing TargetPosX/Y and
// stamps MoveStartTime = now. The client invokes this when its calculator
// reports arrival so the server-side row also reflects "fleet at rest"
// (PosXY == TargetXY). Body carries only FleetIdx; response carries the
// updated co.FFleet.
func handleArrive(c *gin.Context) {
	packet := &c2l.FFleetArrive{}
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
	arrivedX := item.TargetPosX
	arrivedY := item.TargetPosY

	if err := wdb.SetFleetArrive(s.UserId(), packet.FleetIdx,
		arrivedX, arrivedY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	item.PosX = arrivedX
	item.PosY = arrivedY
	item.MoveStartTime = now

	rtutil.Log(c,
		zapper.Int("FleetIdx", int(packet.FleetIdx)),
		zapper.Int("ArrivedX", int(arrivedX)), zapper.Int("ArrivedY", int(arrivedY)))

	c.JSON(http.StatusOK, &l2c.FFleetArrive{Fleet: toProtoFleet(item)})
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
