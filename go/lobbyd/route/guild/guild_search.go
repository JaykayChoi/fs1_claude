// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#SearchAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleSearch returns up to GuildMaxRecommend guilds on the caller's server whose name contains
// the search text (case-insensitive substring, AC-23). Plain read, server-scoped. An empty text
// matches all, so this doubles as the "recommended guilds" list (bounded by the same cap).
//
// Each result carries its live MemberCount so the browse row can show "member/cap"; wdb.SearchGuilds
// fills it with a correlated COUNT subquery in the same SELECT (one round-trip, bounded by the cap).
func handleSearch(c *gin.Context) {
	packet := &c2l.FGuildSearch{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	found, err := wdb.SearchGuilds(s.ServerId(), packet.Text, int(cms.GuildMaxRecommend))
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// wdb returns []*co.FGuild; the wire response carries values.
	guilds := make([]co.FGuild, 0, len(found))
	for _, g := range found {
		guilds = append(guilds, *g)
	}
	c.JSON(http.StatusOK, &l2c.FGuildSearch{Guilds: guilds})
}
