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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCrewBackend.cs#LocalCrewBackend — change both sides
// (crew/status is load-only; LocalCrewBackend is its localbackend twin.)
func Route(secure *gin.RouterGroup) {
	secure.POST("/crew/status", handleStatus)
	secure.POST("/crew/port_status", handleCrewPortStatus)
	secure.POST("/crew/hire", handleCrewHire)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
//
// crew/status is sent BEFORE facility/status and fleet/status in the client's login
// sweep (item → crew → facility → fleet → mail → track). That ordering is REQUIRED: the
// derived assigned_crew_no on each facility, and each ship's roster, are filled by
// facility/status and fleet/status respectively from the crew store loaded HERE — so crew
// must already be in the store when those status calls derive their views. crew/status
// itself derives nothing (it runs first; no facility/fleet store to derive into yet).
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
