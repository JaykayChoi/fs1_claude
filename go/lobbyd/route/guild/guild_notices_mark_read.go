// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#MarkNoticesReadAsync — change both sides (B6 twin)
package guild

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wguild"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleNoticesMarkRead marks the caller's guild notice feed all-read (B6). Manager-only. The read
// flag is per-guild shared, so this clears the unread state for the whole guild. Empty-success
// payload (mirror guild_leave/disband).
func handleNoticesMarkRead(c *gin.Context) {
	packet := &c2l.FGuildNoticesMarkRead{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guild, _, role, err := resolveCallerGuild(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil || !wguild.IsManager(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotManager)
		return
	}

	if err := wdb.MarkGuildNoticesRead(guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	c.JSON(http.StatusOK, &l2c.FGuildNoticesMarkRead{})
}
