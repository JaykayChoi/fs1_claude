// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#RemoveViceAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wguild"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleRemoveVice demotes a Vice back to a plain member (AC-18). Master-only. The target must be
// a non-master member of the caller's guild. No cap applies to a demotion. Violations mutate
// nothing (AC-20).
func handleRemoveVice(c *gin.Context) {
	packet := &c2l.FGuildRemoveVice{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guild, members, role, err := resolveCallerGuild(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil || !wguild.IsMaster(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMaster)
		return
	}
	if packet.UserId == guild.MasterUserId || !containsUser(members, packet.UserId) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	// Set the role back to member (SaveGuildSetVice covers both appoint and remove via the role arg).
	if err := wdb.SaveGuildSetVice(guild.GuildId, packet.UserId, cms.GuildRoleMember); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N6: notify the member their role changed (best-effort — log and continue). Shared with
	// guild_appoint_vice — both appoint and remove fire this same notification.
	if err := notifier.SendGuildRoleChangedNotification(packet.UserId, guild.GuildId, cms.GuildRoleMember); err != nil {
		zapper.Warn("guild_remove_vice: SendGuildRoleChangedNotification failed",
			"GuildId", guild.GuildId, "UserId", packet.UserId, "Error", err)
	}
	// B6 feed: record the "role_changed" notice (best-effort, not in the tx).
	if err := wdb.WriteGuildNotice(guild.GuildId, guild.ServerId, cms.GuildNoticeKindRoleChanged, packet.UserId); err != nil {
		zapper.Warn("guild_remove_vice: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
	}

	respGuild, respMembers, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildRemoveVice{Members: respMembers}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
