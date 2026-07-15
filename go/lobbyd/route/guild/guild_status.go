// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#StatusAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStatus returns the caller's own guild and its member list (AC-21). Plain read (no lock).
// A caller in no guild gets an empty payload (zero-value Guild, nil Members) — not an error.
func handleStatus(c *gin.Context) {
	packet := &c2l.FGuildStatus{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guild, members, _, err := resolveCallerGuild(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	out := &l2c.FGuildStatus{Members: members}
	if guild != nil {
		out.Guild = *guild
	}
	c.JSON(http.StatusOK, out)
}
