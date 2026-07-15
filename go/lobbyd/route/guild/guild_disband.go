// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#DisbandAsync — change both sides (US-006 twin)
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

// handleDisband deletes the caller's guild (AC-19). Master-only, solo-only: the guild is deleted
// only when the master is its sole member. A guild with other members must eject/transfer first
// (CodeGuildHasMembers). Deletes the guild + members + applicants + vault + the master's pointer,
// atomically. Violations mutate nothing (AC-20).
func handleDisband(c *gin.Context) {
	packet := &c2l.FGuildDisband{}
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
	// Solo-only: any member beyond the master blocks disband.
	if len(members) > 1 {
		rtutil.JsonSerr(c, serr.CodeGuildHasMembers)
		return
	}

	if err := wdb.SaveGuildDisband(s.UserId(), guild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// N7 = none (disband emits no notification — the solo master is the only party).
	// Guild chat unsubscribe is client<->pushd driven (go-only, no lobbyd action): the client calls
	// pushd's handleLeaveGuildChannel to leave chat:guild:{guildId} on disband. See the package doc.

	c.JSON(http.StatusOK, &l2c.FGuildDisband{})
}
