// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#RejectAsync — change both sides (US-006 twin)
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

// handleReject removes a pending application (AC-12). Manager-only. On a permission/target
// violation nothing is mutated (AC-20).
func handleReject(c *gin.Context) {
	packet := &c2l.FGuildReject{}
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

	if err := wdb.SaveGuildReject(packet.UserId, guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N3: notify the applicant their application was rejected (best-effort — log and continue).
	if err := notifier.SendGuildRejectedNotification(packet.UserId, guild.GuildId); err != nil {
		zapper.Warn("guild_reject: SendGuildRejectedNotification failed",
			"GuildId", guild.GuildId, "UserId", packet.UserId, "Error", err)
	}
	// B6 feed: record the "rejected" notice (best-effort, not in the tx).
	if err := wdb.WriteGuildNotice(guild.GuildId, guild.ServerId, cms.GuildNoticeKindRejected, packet.UserId); err != nil {
		zapper.Warn("guild_reject: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
	}

	respGuild, members, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildReject{Members: members}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
