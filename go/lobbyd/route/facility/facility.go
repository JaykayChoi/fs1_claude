package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// RouteStatus registers the /facility/status endpoint on the secure group.
// Mirrors item.RouteStatus — clients pull facility state after login.
func RouteStatus(secure *gin.RouterGroup) {
	secure.POST("/facility/status", handleStatus)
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
