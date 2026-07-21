// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#ApproveAsync — change both sides (US-006 twin)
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

// handleApprove promotes a pending applicant to a member (AC-11). Manager-only (Master or Vice).
// The applicant becomes a member atomically AND their other pending applications are cleared
// (wdb.SaveGuildApprove). On a permission/target violation nothing is mutated (AC-20).
//
// The caller's own guild (resolved from the DB) is the authority for the mutation target — the
// caller can only manage the guild they belong to; packet.GuildId is informational.
func handleApprove(c *gin.Context) {
	packet := &c2l.FGuildApprove{}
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
	// Not in a guild, or not a manager → not permitted (mutates nothing).
	if guild == nil || !wguild.IsManager(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotManager)
		return
	}

	// The target must currently be a pending applicant of this guild.
	applicants, err := wdb.LoadGuildApplicants(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if !containsApplicant(applicants, packet.UserId) {
		rtutil.JsonSerr(c, serr.CodeGuildNotApplicant)
		return
	}

	// Member-cap re-check under the current-level cap before admitting (handler-side count read).
	count, err := wdb.CountMembers(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if !wguild.CanAddMember(count, wguild.CalcLevel(guild.Exp)) {
		rtutil.JsonSerr(c, serr.CodeGuildMemberLimitExceeded)
		return
	}

	// Atomic: applicant → member (role=member) + clear the applicant's entire pending set. The
	// new member's server_id matches the guild's (approval-apply was same-server only).
	if err := wdb.SaveGuildApprove(packet.UserId, guild.ServerId, guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N2: notify the approved applicant they are now a member (best-effort — log and continue).
	if err := notifier.SendGuildApprovedNotification(packet.UserId, guild.GuildId); err != nil {
		zapper.Warn("guild_approve: SendGuildApprovedNotification failed",
			"GuildId", guild.GuildId, "UserId", packet.UserId, "Error", err)
	}
	// B6 feed: record the "approved" notice (best-effort, not in the tx).
	if err := wdb.WriteGuildNotice(guild.GuildId, guild.ServerId, cms.GuildNoticeKindApproved, packet.UserId); err != nil {
		zapper.Warn("guild_approve: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
	}

	respGuild, members, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildApprove{Members: members}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
