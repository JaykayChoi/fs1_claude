package port

import (
	"net/http"

	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalPortBackend.cs#LocalPortBackend — change both sides
// (port/status load is folded into LocalPortBackend's ILocalStatusLoader role.)
func Route(secure *gin.RouterGroup) {
	secure.POST("/port/status", handleStatus)
}

// handleStatus is a READ endpoint registered immediately BEFORE track/status in
// the login sweep. It loads ALL of the user's ports rows into the session store
// (s.Store().Port) and returns nothing meaningful — the inn snapshots are
// consumed later by crew/port_status and crew/hire. Load → cache → respond, the
// GO_RULE read-API exception (no memory-mutation-before-DB concern here).
func handleStatus(c *gin.Context) {
	packet := &c2l.FPortStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	loaded, err := wdb.LoadPorts(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePortLoadFailed, err)
		return
	}
	s.Store().Port = loaded

	c.JSON(http.StatusOK, &l2c.FPortStatus{})
}
