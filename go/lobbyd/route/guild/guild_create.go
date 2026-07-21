// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#CreateAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wguild"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleCreate creates a new guild with the caller as its Master (AC-5..AC-8).
//
// The creation-cost + guild-INSERT must be ONE atomic transaction (AC-24): the cost is charged
// only if the guild row is actually created, and a globally-duplicate name (caught at the INSERT)
// rolls the whole tx — cost included — back. The id is minted BEFORE the tx (wguild.GenId) so the
// users.guild_id pointer is written FIRST and the whole lock order stays ascending (see wguild.GenId
// and wdb.SaveGuildCreate for the full rationale).
//
// Flow (GO_RULE API Coding Flow): parse → session/store validate → name/policy gates →
// already-in-guild gate → mint id → build the gold-cost item diff (SpendCurrency) + ValidateOptionalDiff
// → single DB tx (users → items → guilds → guild_members) → memory apply → respond.
func handleCreate(c *gin.Context) {
	packet := &c2l.FGuildCreate{}
	if !bindGuild(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Name gate: rune-length validation (reuses the nickname length rule). A routine,
	// player-correctable rejection → specific toast code, never invalid_state.
	if !wguild.IsValidGuildName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	// Join-policy gate: reject an out-of-range enum value from a malformed client.
	if !cms.IsValidGuildJoinPolicy(int32(packet.JoinPolicy)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Already-in-a-guild gate: a user may belong to exactly one guild (guild_members PK(user_id)).
	// Resolve the caller's current membership from the DB (the store carries no guild_id pointer).
	existing, err := wdb.LoadGuildByUser(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if existing != nil {
		rtutil.JsonSerr(c, serr.CodeGuildAlreadyJoinedAnotherGuild)
		return
	}

	// Mint the guild id BEFORE opening the tx (see wguild.GenId — this is what keeps the create
	// composite users-first / ascending). A minted-but-unused id from a rolled-back tx is harmless.
	guildId := wguild.GenId()

	// Build the creation-cost spend. The cost item is Money (ItemNoGold), so it is a currency
	// SPEND via witem.SpendCurrency (Money-guarded — panics on a non-Money itemNo), NOT a grant.
	// A zero/negative GuildCreateCost means free creation → the diff stays empty and no items row
	// is written (mirrors handleExpandTile's free-row branch). A create is a spend, not an
	// acquisition, so there is deliberately NO GetItem/track accumulation here.
	itemDiff := genv.NewItemDiff()
	if cms.GuildCreateCost > 0 {
		witem.SpendCurrency(s.Store().Inven, cms.ItemNoGold, int(cms.GuildCreateCost), itemDiff)
		// ValidateOptionalDiff runs the storage gate + insufficiency path; a true shortfall (no
		// gold) is rejected with CodeInsufficientItem inside JsonSerrFull.
		if verr := witem.ValidateOptionalDiff(c, s, itemDiff); verr != nil {
			rtutil.JsonSerrFull(c, verr)
			return
		}
	}

	// Resolve the create-time emblem: the client picks one in the 길드 창설 popup. A 0 / unknown
	// emblem_no (malformed or "not picked") falls back to the default emblem (guild_amblem_001)
	// rather than rejecting — creation must not fail on a cosmetic pick. Mirrors handleSetEmblem's
	// existence check (GuildEmblem CMS is {No, Image}, no level gate).
	emblemNo := packet.EmblemNo
	if _, ok := cms.GuildEmblem[cms.FGuildEmblemNo(emblemNo)]; !ok {
		emblemNo = 1
	}

	// The guild row to INSERT. EmblemNo is the resolved pick; the INSERT names the column, so the
	// DB DEFAULT does not apply. Exp starts 0 (level 1 — no exp source this build). created_dt
	// relies on the column DEFAULT CURRENT_TIMESTAMP.
	guild := &co.FGuild{
		GuildId:      guildId,
		ServerId:     s.ServerId(),
		MasterUserId: s.UserId(),
		Name:         packet.Name,
		JoinPolicy:   packet.JoinPolicy,
		Exp:          0,
		EmblemNo:     emblemNo,
	}

	// Single atomic tx: users(guild_id) → items(spend) → guilds(INSERT) → guild_members(master).
	if err := wdb.SaveGuildCreate(s.UserId(), s.ServerId(), guildId, guild, itemDiff); err != nil {
		// The guilds INSERT relies on UNIQUE(name); a globally-duplicate name surfaces as a MySQL
		// 1062 duplicate-key error (the pre-check is a fast-path only, not the guard — TOCTOU-safe).
		if dbe.IsUniqueViolationMySQL(err) {
			rtutil.JsonSerrWithError(c, serr.CodeGuildNameAlreadyExists, err)
			return
		}
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Memory mirror ONLY after tx success (API flow step 5): apply the gold spend to the inventory.
	// The guild_id pointer lives only in the DB (the store carries no guild_id field), so nothing
	// else needs mirroring here.
	witem.ApplyToInventory(s, itemDiff)

	// Reload the authoritative post-create guild + members (self as master) for the response.
	respGuild, members, err := buildGuildResult(guildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	out := &l2c.FGuildCreate{
		Members: members,
		// ItemDiffToProtoItems requires Applied state and flips it to Packetized, so it runs AFTER
		// ApplyToInventory (mirrors every other spend handler's ordering). Empty for a free create.
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if respGuild != nil {
		out.Guild = *respGuild
	}
	c.JSON(http.StatusOK, out)
}
