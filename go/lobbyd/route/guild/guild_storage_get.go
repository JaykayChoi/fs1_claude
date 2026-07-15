// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#StorageGetAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStorageGet lists the caller's guild vault contents (AC-43). Member-only
// (CodeGuildNotMember). Plain read — NOT fleet-gated: the fleet-docked-at-homestead gate guards
// only the MUTATIONS (deposit/withdraw), so a member can always inspect the vault (matches the
// plan's §10 error table, which lists only CodeGuildNotMember for storage-get).
func handleStorageGet(c *gin.Context) {
	packet := &c2l.FGuildStorageGet{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// resolveCallerGuild resolves the guild via guild_members, so guild != nil == the caller is
	// a member of it (and it is on their server_id by construction — membership is server-scoped).
	guild, _, _, err := resolveCallerGuild(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	items, err := wdb.LoadGuildItems(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FGuildStorageGet{Items: items})
}
