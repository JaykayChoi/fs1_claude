// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#GetApplicantsAsync — change both sides (B2 twin)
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

// handleApplicants returns the caller's guild's pending join applicants (B2). Manager-only (Master
// or Vice) — an ordinary member cannot see the applicant queue. The caller's own guild (resolved
// from the DB) is the mutation-target authority; packet.GuildId is informational. Read-only: no tx,
// no memory mutation (mirrors handleMembers/handleStatus). Each applicant carries name + user level
// + the application message (wdb.LoadGuildApplicants joins nicknames + users).
func handleApplicants(c *gin.Context) {
	packet := &c2l.FGuildApplicants{}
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

	applicants, err := wdb.LoadGuildApplicants(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	c.JSON(http.StatusOK, &l2c.FGuildApplicants{Applicants: applicants})
}
