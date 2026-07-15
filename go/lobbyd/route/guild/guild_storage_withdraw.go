// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#StorageWithdrawAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStorageWithdraw moves `amount` of `itemNo` from the shared guild vault into the caller's
// inventory (AC-43, AC-54). Member-only. Guards, in order:
//
//   - member       — non-member → CodeGuildNotMember (mutates nothing).
//   - fleet-docked  — same physical hand-off constraint as deposit: the caller's FirstFleet must
//     be docked at the homestead (wfleet.IsFirstFleetDockedAtHomestead), else
//     CodePortTooFar.
//   - stock         — the vault must hold at least `amount` of `itemNo`. This is re-checked
//     handler-side (below) so an under-stock withdraw returns the specific
//     CodeGuildStorageInsufficient toast; the wdb decrement ALSO carries an
//     `amount >= ?` guard as the concurrency backstop (a lost race fails the batch
//     and rolls back rather than driving the stack negative).
//
// A withdraw IS an item acquisition, so — unlike deposit — it threads BOTH grant-site standing
// rules in the SAME transaction as the grant (GO_RULE.md), mirroring the mail-attachment receive
// template:
//
//   - GetItem accumulation: every granted item is folded into a trackDiff via
//     wtrack.AccumulateToDiff(TrackingTypeGetItem, …) and committed in the grant tx, so
//     GetItem quest progress is durable-atomic with the grant (a separate post-commit write
//     could be lost on a crash between commit and the second write).
//   - users.level write-only shadow (Part D): a withdrawn set COULD fold cms.ExpItemNo (guild
//     storage is stackable-goods only, but the detector is centralized and cheap), so
//     witem.UserLevelDeltaFromDiff is computed BEFORE ApplyToInventory (it reads the OLD Exp
//     total from memory) and threaded into the tx-owning Save so users.level updates in the
//     same tx. Skipping it would silently drift the shadow at a new grant site.
func handleStorageWithdraw(c *gin.Context) {
	packet := &c2l.FGuildStorageWithdraw{}
	if !bindGuild(c, packet) {
		return
	}
	if packet.Amount <= 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guild, _, _, err := resolveCallerGuild(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guild == nil {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	// Fleet-docked gate — same predicate as deposit.
	if !wfleet.IsFirstFleetDockedAtHomestead(s.Store()) {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// The vault row must exist and hold >= the requested amount. The itemNo is a stored
	// guild_items key, so it is a valid stackable good by construction (deposit is the only
	// writer and it guards stackable-only) — but validate the CMS row defensively before the
	// grant pipeline dereferences it.
	row, ok := cms.Item[packet.ItemNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	items, err := wdb.LoadGuildItems(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if guildItemsAmount(items, packet.ItemNo) < packet.Amount {
		rtutil.JsonSerr(c, serr.CodeGuildStorageInsufficient)
		return
	}

	// Build the grant diff through the shared item pipeline (the ONLY sanctioned grant door).
	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{Row: row, Amount: int(packet.Amount)}, itemDiff)
	// Capacity/overflow gate on the RECEIVING inventory (a grant can exceed the user's storage).
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Grant-site standing rule #1 — GetItem accumulation for the granted item, committed in the
	// withdraw tx (main_quests row atomic with the grant).
	trackDiff := genv.NewTrackDiff()
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, int(packet.Amount), int(packet.ItemNo), 0, trackDiff)

	// Grant-site standing rule #2 — users.level shadow: detect a level change from the folded Exp
	// BEFORE ApplyToInventory (reads the OLD Exp total), thread it into the tx-owning Save.
	var userLevel *int32
	if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
		userLevel = &lv
	}

	// Persist in ONE tx: users(5, level shadow) → items(8, grant) → main_quests(16, trackDiff) →
	// guild_items(23, guarded decrement + zero-row cleanup) — ascending lock order.
	if err := wdb.SaveGuildStorageWithdraw(s.UserId(), guild.GuildId, packet.ItemNo,
		packet.Amount, itemDiff, trackDiff, userLevel); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Memory: apply grant + track progress only after tx success (GO_RULE step 5).
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	// Reload the vault for the response (post-withdraw contents).
	respItems, err := wdb.LoadGuildItems(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// l2c.FGuildStorageWithdraw carries no TrackDiff field, so the GetItem progress is committed
	// + applied to memory but not echoed on the wire (the client re-reads track state elsewhere).
	out := &l2c.FGuildStorageWithdraw{
		Items:    respItems,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
