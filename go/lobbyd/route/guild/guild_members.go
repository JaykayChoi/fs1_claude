// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#MembersAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleMembers returns the member list (role + join time) of the requested guild (AC-22). Plain
// read. Server-scoped: a guild on another server_id is treated as not found (no cross-server leak).
func handleMembers(c *gin.Context) {
	packet := &c2l.FGuildMembers{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Verify the guild exists on the caller's server before listing its members.
	guild, err := wdb.LoadGuild(packet.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil || guild.ServerId != s.ServerId() {
		rtutil.JsonSerr(c, serr.CodeGuildNotFound)
		return
	}

	members, err := wdb.LoadGuildMembers(packet.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FGuildMembers{Members: members})
}
