package crew

import (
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

// RouteStatus registers the /crew/status endpoint on the secure group.
// Mirrors facility.RouteStatus — clients pull crew state after login.
func RouteStatus(secure *gin.RouterGroup) {
	secure.POST("/crew/status", handleStatus)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	crew := s.Store().Crew
	if crew == nil {
		loaded, err := wdb.LoadCrew(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().Crew = loaded
		crew = loaded
	}

	out := &l2c.FCrewStatus{
		Crews: toProtoCrews(crew),
	}

	c.JSON(http.StatusOK, out)
}

func toProtoCrews(crew *genv.FCrew) []co.FCrew {
	result := make([]co.FCrew, 0, crew.Count())
	for _, item := range crew.Map {
		result = append(result, co.FCrew{No: item.No})
	}
	return result
}
