package facility

import (
	"fs1/cms"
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
	secure.POST("/facility/status", handleStatus)
	secure.POST("/facility/place", handlePlace)
	secure.POST("/facility/keep", handleKeep)
	secure.POST("/facility/move", handleMove)
	secure.POST("/facility/buy", handleBuy)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
// Memory is used as a cache here; write APIs maintain the memory as the source
// of truth (see .claude/memory/go.md API Coding Flow).
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		loaded, err := wdb.LoadFacility(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().Facility = loaded
		facility = loaded
	}

	out := &l2c.FFacilityStatus{
		Facilities: toProtoFacilities(facility),
	}

	c.JSON(http.StatusOK, out)
}

func toProtoFacilities(facility *genv.FFacility) []co.FFacility {
	result := make([]co.FFacility, 0, facility.Count())
	for _, item := range facility.MapByFacilityId {
		result = append(result, toProtoFacility(item))
	}
	return result
}

func toProtoFacility(f *genv.FFacilityItem) co.FFacility {
	producingStartUs := cms.FI64Id(0)
	if !f.ProducingStartTime.IsZero() {
		producingStartUs = cms.FI64Id(f.ProducingStartTime.Unix())
	}
	return co.FFacility{
		Id:               f.Id,
		No:               f.No,
		State:            f.State,
		PosX:             f.PosX,
		PosY:             f.PosY,
		ProducingItemNo:  f.ProducingItemNo,
		ProducedCount:    f.ProducedCount,
		ProducingStartUs: producingStartUs,
		AssignedCrewNo:   f.AssignedCrewNo,
	}
}

func handlePlace(c *gin.Context) {
	packet := &c2l.FFacilityPlace{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if item.State != cms.FacilityStateInventory {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if err := wdb.PlaceFacility(s.UserId(), packet.FacilityId, packet.PosX, packet.PosY); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	item.State = cms.FacilityStatePlaced
	item.PosX = packet.PosX
	item.PosY = packet.PosY

	c.JSON(http.StatusOK, &l2c.FFacilityPlace{Facility: toProtoFacility(item)})
}

func handleKeep(c *gin.Context) {
	packet := &c2l.FFacilityKeep{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if item.State != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if item.ProducedCount > 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	cmsRow, ok := cms.Facility[item.No]
	if !ok || !cmsRow.IsKeepable {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if err := wdb.KeepFacility(s.UserId(), packet.FacilityId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	item.State = cms.FacilityStateInventory
	item.AssignedCrewNo = cms.FCrewNo(0)
	item.PosX = 0
	item.PosY = 0
	item.ProducingItemNo = cms.FItemNo(0)

	c.JSON(http.StatusOK, &l2c.FFacilityKeep{Facility: toProtoFacility(item)})
}

func handleMove(c *gin.Context) {
	packet := &c2l.FFacilityMove{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	switch item.State {
	case cms.FacilityStateInventory:
		if err := wdb.PlaceFacility(s.UserId(), packet.FacilityId, packet.PosX, packet.PosY); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		item.State = cms.FacilityStatePlaced
	case cms.FacilityStatePlaced:
		if item.PosX == packet.PosX && item.PosY == packet.PosY {
			c.JSON(http.StatusOK, &l2c.FFacilityMove{Facility: toProtoFacility(item)})
			return
		}
		cmsRow, ok := cms.Facility[item.No]
		if !ok || !cmsRow.IsMovable {
			rtutil.JsonSerr(c, serr.CodeInvalidState)
			return
		}
		if err := wdb.MoveFacility(s.UserId(), packet.FacilityId, packet.PosX, packet.PosY); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item.PosX = packet.PosX
	item.PosY = packet.PosY

	c.JSON(http.StatusOK, &l2c.FFacilityMove{Facility: toProtoFacility(item)})
}
