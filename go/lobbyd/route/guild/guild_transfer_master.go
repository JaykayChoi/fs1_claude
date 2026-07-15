// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#TransferMasterAsync — change both sides (US-006 twin)
package guild

import (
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

// handleTransferMaster hands mastership to another member (AC-17). Master-only. The target must
// be a member of the caller's guild. The old master is demoted to a plain member and the new
// master promoted, atomically (wdb.SaveGuildTransferMaster). Violations mutate nothing (AC-20).
func handleTransferMaster(c *gin.Context) {
	packet := &c2l.FGuildTransferMaster{}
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
	// Master-only. A non-member or non-master caller is rejected (mutates nothing).
	if guild == nil || !wguild.IsMaster(role) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMaster)
		return
	}
	// The target must be a (different) member of this guild.
	if packet.UserId == s.UserId() || !containsUser(members, packet.UserId) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	if err := wdb.SaveGuildTransferMaster(guild.GuildId, s.UserId(), packet.UserId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N5: notify the NEW master only (D-3/§9.7 — the old master does not get a notification).
	// Best-effort — log and continue.
	if err := notifier.SendGuildMasterChangedNotification(packet.UserId, guild.GuildId, s.UserId()); err != nil {
		zapper.Warn("guild_transfer_master: SendGuildMasterChangedNotification failed",
			"GuildId", guild.GuildId, "NewMasterId", packet.UserId, "Error", err)
	}

	respGuild, respMembers, err := buildGuildResult(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildTransferMaster{Members: respMembers}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
