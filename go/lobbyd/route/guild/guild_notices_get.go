// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#GetNoticesAsync — change both sides (B6 twin)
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

// guildNoticeFeedLimit caps how many notice-feed rows a get returns (newest first).
const guildNoticeFeedLimit = 50

// handleNoticesGet returns the caller's guild notice feed (알림, B6). Manager-only (Master or Vice).
// The caller's own guild (resolved from the DB) is the authority. Read-only: no tx, no memory
// mutation. Each notice carries the actor's current nickname + read flag (wdb.LoadGuildNotices).
func handleNoticesGet(c *gin.Context) {
	packet := &c2l.FGuildNoticesGet{}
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

	notices, err := wdb.LoadGuildNotices(guild.GuildId, guildNoticeFeedLimit)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	c.JSON(http.StatusOK, &l2c.FGuildNoticesGet{Notices: notices})
}
