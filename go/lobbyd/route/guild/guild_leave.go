// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#LeaveAsync — change both sides (US-006 twin)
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

// handleLeave removes the caller from their guild and clears the users.guild_id pointer (AC-14,
// AC-15). The Master may NOT leave (they must transfer mastership or disband first).
func handleLeave(c *gin.Context) {
	packet := &c2l.FGuildLeave{}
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
	if guild == nil {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}
	if wguild.IsMaster(role) {
		rtutil.JsonSerr(c, serr.CodeGuildMasterCannotLeave)
		return
	}

	// Atomic: clear the caller's users.guild_id pointer + delete their guild_members row.
	if err := wdb.SaveGuildLeave(s.UserId(), guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// Guild chat unsubscribe is client<->pushd driven (go-only, no lobbyd action): the client calls
	// pushd's handleLeaveGuildChannel to leave chat:guild:{guildId} on exit. See the package doc.

	c.JSON(http.StatusOK, &l2c.FGuildLeave{})
}
