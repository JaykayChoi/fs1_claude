package crew

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/crew/status", handleStatus)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	crew := s.Store().Crew
	if crew == nil {
		loaded, err := wdb.LoadCrew(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeCrewLoadFailed, err)
			return
		}
		s.Store().Crew = loaded
		crew = loaded
	}

	out := &l2c.FCrewStatus{
		Crews: wcrew.ToProtoCrews(crew),
	}

	c.JSON(http.StatusOK, out)
}
