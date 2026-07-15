// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#SetEmblemAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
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

// handleSetEmblem sets the guild emblem (AC-39). Master/vice only (CodeGuildNotManager). The
// requested emblem_no must exist in the GuildEmblem CMS (CodeGuildEmblemNotFound).
//
// UNGATED — deliberately NO level gate: the GuildEmblem CMS is {No, Image} with no `Level`
// column, so any existing emblem (1..N) is selectable regardless of guild level. Existence +
// manager permission are the only checks; there is no cost and no cooldown. Single-table tx
// (guilds). Violations mutate nothing.
func handleSetEmblem(c *gin.Context) {
	packet := &c2l.FGuildSetEmblem{}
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

	// Existence-only validation (no level gate): the emblem_no must be a defined GuildEmblem
	// row. A missing row is a routine, recoverable rejection (handle:toast), never invalid_state.
	if _, ok := cms.GuildEmblem[cms.FGuildEmblemNo(packet.EmblemNo)]; !ok {
		rtutil.JsonSerr(c, serr.CodeGuildEmblemNotFound)
		return
	}

	if err := wdb.SaveGuildSetEmblem(guild.GuildId, packet.EmblemNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Echo the updated guild (the emblem_no is a guilds column, so a fresh load reflects it).
	respGuild, _, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildSetEmblem{}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
