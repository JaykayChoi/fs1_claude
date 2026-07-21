// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#SetNoticeAsync — change both sides (B1 twin)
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

// handleSetNotice sets the guild notice (공지, B1). Master/vice only (CodeGuildNotManager). The
// notice rune length must be within wguild.GuildNoticeMaxLength (CodeGuildNoticeTooLong); an EMPTY
// notice is allowed and clears it. Single-table tx (guilds). Violations mutate nothing. Mirrors
// handleSetEmblem (manager-gated single-column guild update that echoes the updated snapshot).
func handleSetNotice(c *gin.Context) {
	packet := &c2l.FGuildSetNotice{}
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
	// Manager-only (master OR vice). A non-member (guild == nil) is likewise not a manager.
	if guild == nil || !wguild.IsManager(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotManager)
		return
	}

	// Length gate (rune count). A too-long notice is a routine, recoverable rejection
	// (handle:toast), never invalid_state.
	if !wguild.IsValidGuildNotice(packet.Notice) {
		rtutil.JsonSerr(c, serr.CodeGuildNoticeTooLong)
		return
	}

	if err := wdb.SaveGuildSetNotice(guild.GuildId, packet.Notice); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Echo the updated guild (notice is a guilds column, so a fresh load reflects it).
	respGuild, _, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildSetNotice{}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
