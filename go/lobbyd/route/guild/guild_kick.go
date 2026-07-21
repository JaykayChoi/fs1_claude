// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#KickAsync — change both sides (US-006 twin)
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

// handleKick ejects a member (AC-16). Manager-only. The target must be a member of the caller's
// guild and must NOT be the Master. On a permission/target violation nothing is mutated (AC-20).
func handleKick(c *gin.Context) {
	packet := &c2l.FGuildKick{}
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
	if guild == nil || !wguild.IsManager(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotManager)
		return
	}
	// The Master cannot be kicked (checked BEFORE membership so it always wins for the master id).
	if packet.UserId == guild.MasterUserId {
		rtutil.JsonSerr(c, serr.CodeGuildCannotTargetMaster)
		return
	}
	// The target must be a member of this guild.
	if !containsUser(members, packet.UserId) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	// Atomic: clear the target's users.guild_id pointer + delete their guild_members row.
	if err := wdb.SaveGuildKick(packet.UserId, guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N4: notify the kicked member (best-effort — log and continue).
	if err := notifier.SendGuildKickedNotification(packet.UserId, guild.GuildId); err != nil {
		zapper.Warn("guild_kick: SendGuildKickedNotification failed",
			"GuildId", guild.GuildId, "UserId", packet.UserId, "Error", err)
	}
	// B6 feed: record the "kicked" notice (best-effort, not in the tx).
	if err := wdb.WriteGuildNotice(guild.GuildId, guild.ServerId, cms.GuildNoticeKindKicked, packet.UserId); err != nil {
		zapper.Warn("guild_kick: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
	}

	respGuild, respMembers, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildKick{Members: respMembers}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
