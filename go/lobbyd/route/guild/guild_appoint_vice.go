// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#AppointViceAsync — change both sides (US-006 twin)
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

// handleAppointVice promotes a member to Vice (AC-18). Master-only. The target must be a
// non-master member, and the promotion must fit under the current-level vice cap. Violations
// mutate nothing (AC-20).
func handleAppointVice(c *gin.Context) {
	packet := &c2l.FGuildAppointVice{}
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
	// The target must be a non-master member (the master appointing itself is invalid).
	if packet.UserId == guild.MasterUserId || !containsUser(members, packet.UserId) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	// Vice-cap re-check under the current-level cap (handler-side count read).
	viceCount, err := wdb.CountVices(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if !wguild.CanAddVice(viceCount, wguild.CalcLevel(guild.Exp)) {
		rtutil.JsonSerr(c, serr.CodeGuildViceUserLimitExceeded)
		return
	}

	if err := wdb.SaveGuildSetVice(guild.GuildId, packet.UserId, cms.GuildRoleVice); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N6: notify the member their role changed (best-effort — log and continue). Shared with
	// guild_remove_vice — both appoint and remove fire this same notification.
	if err := notifier.SendGuildRoleChangedNotification(packet.UserId, guild.GuildId, cms.GuildRoleVice); err != nil {
		zapper.Warn("guild_appoint_vice: SendGuildRoleChangedNotification failed",
			"GuildId", guild.GuildId, "UserId", packet.UserId, "Error", err)
	}
	// B6 feed: record the "role_changed" notice (best-effort, not in the tx).
	if err := wdb.WriteGuildNotice(guild.GuildId, guild.ServerId, cms.GuildNoticeKindRoleChanged, packet.UserId); err != nil {
		zapper.Warn("guild_appoint_vice: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
	}

	respGuild, respMembers, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildAppointVice{Members: respMembers}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
