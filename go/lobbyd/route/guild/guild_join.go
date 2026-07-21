// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#JoinAsync — change both sides (US-006 twin)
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

// handleJoin joins (Auto policy) or applies to (Approval policy) a guild on the caller's server
// (AC-9, AC-10, AC-13).
//
// Server scoping (the uwo trap): guild_id is globally unique, but a guild on ANOTHER server_id is
// invisible here — a cross-server target simply misses (CodeGuildNotFound), so no cross-server
// existence is leaked. The caller must not already belong to a guild.
func handleJoin(c *gin.Context) {
	packet := &c2l.FGuildJoin{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Already-in-a-guild gate: one guild per user (guild_members PK(user_id)). Applies to both
	// auto-join AND approval-apply — a member may not apply elsewhere.
	if existing, err := wdb.LoadGuildByUser(s.UserId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if existing != nil {
		rtutil.JsonSerr(c, serr.CodeGuildAlreadyJoinedAnotherGuild)
		return
	}

	// Load the target guild and apply the server-scope visibility rule. LoadGuild is not
	// server-filtered (guild_id is global), so the ServerId compare is what enforces same-server.
	guild, err := wdb.LoadGuild(packet.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil || guild.ServerId != s.ServerId() {
		rtutil.JsonSerr(c, serr.CodeGuildNotFound)
		return
	}

	level := wguild.CalcLevel(guild.Exp)

	switch guild.JoinPolicy {
	case cms.GuildJoinPolicyAuto:
		// Auto: join immediately if under the current-level member cap. The count is re-read
		// handler-side (the FOR-UPDATE-less model — see wdb/guild.go header); the accepted residual
		// is a mild count-race, the same one the auction domain tolerates.
		count, err := wdb.CountMembers(guild.GuildId)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		if !wguild.CanAddMember(count, level) {
			rtutil.JsonSerr(c, serr.CodeGuildMemberLimitExceeded)
			return
		}
		if err := wdb.SaveGuildJoinAuto(s.UserId(), s.ServerId(), guild.GuildId); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		// Respond with the guild + the updated member set (now including the caller).
		respGuild, members, err := buildGuildResult(guild.GuildId)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		out := &l2c.FGuildJoin{Members: members}
		if respGuild != nil {
			out.Guild = *respGuild
		}
		c.JSON(http.StatusOK, out)

	default:
		// Application-message length gate (rune count), mirroring the notice cap. A too-long message
		// is a malformed request → CodeInvalidParam (like the guild-name length gate in handleCreate):
		// the shipped client sends an empty message, so this guards the exposed API from a DB-level
		// truncation on the VARCHAR(200) guild_applicants.message column. Localbackend has no twin —
		// its join is an SF-3 no-op (single-player never applies with a message).
		if !wguild.IsValidGuildApplyMessage(packet.Message) {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		// Approval: record a pending application if under the flat applicant cap (NOT level-scaled).
		count, err := wdb.CountApplicants(guild.GuildId)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		if !wguild.CanAddApplicant(count) {
			rtutil.JsonSerr(c, serr.CodeGuildApplicantLimitExceeded)
			return
		}
		if err := wdb.SaveGuildApply(s.UserId(), s.ServerId(), guild.GuildId, packet.Message); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		// B6 feed: record the "application" notice (best-effort, not in the tx).
		if err := wdb.WriteGuildNotice(guild.GuildId, s.ServerId(), cms.GuildNoticeKindApplication, s.UserId()); err != nil {
			zapper.Warn("guild_join: WriteGuildNotice failed", "GuildId", guild.GuildId, "Error", err)
		}
		// N1: notify the guild's managers (master + vices) of the new application. Best-effort —
		// a notification failure must not roll back the already-committed application (mirrors
		// wmail.NotifyNewMail: log and continue, never propagate).
		if members, mErr := wdb.LoadGuildMembers(guild.GuildId); mErr != nil {
			zapper.Warn("guild_join: LoadGuildMembers for N1 failed",
				"GuildId", guild.GuildId, "Error", mErr)
		} else {
			// Stamp the derived MemberCount for the response (LoadGuild leaves it 0). Reuses the
			// member set already loaded for N1; on the best-effort load-fail path above it stays 0.
			guild.MemberCount = int32(len(members))
			managerIds := make([]cms.FUserId, 0, len(members))
			for i := range members {
				if wguild.IsManager(members[i].Role) {
					managerIds = append(managerIds, members[i].UserId)
				}
			}
			if err := notifier.SendGuildApplicationNotification(managerIds, guild.GuildId, s.UserId()); err != nil {
				zapper.Warn("guild_join: SendGuildApplicationNotification failed",
					"GuildId", guild.GuildId, "Error", err)
			}
		}
		// The applicant is not yet a member, so no member list is returned.
		out := &l2c.FGuildJoin{Guild: *guild}
		c.JSON(http.StatusOK, out)
	}
}
