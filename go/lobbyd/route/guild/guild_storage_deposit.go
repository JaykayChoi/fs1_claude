// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalGuildBackend.cs#StorageDepositAsync — change both sides (US-006 twin)
package guild

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/wguild"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStorageDeposit moves `amount` of `itemNo` from the caller's inventory into the shared
// guild vault (AC-43, AC-53). Member-only. Guards, in order:
//
//   - member          — non-member → CodeGuildNotMember (mutates nothing).
//   - fleet-docked     — the deposit is a physical hand-off at the homestead, so the caller's
//     FirstFleet must be docked at the homestead port. Reuses the exact
//     server-authoritative predicate the facility cargo-fallback consume uses
//     (wfleet.IsFirstFleetDockedAtHomestead); a not-docked fleet is rejected
//     with CodePortTooFar — the same "you are not at the port" toast the
//     trade/cargo handlers emit (facility-cargo precedent).
//   - stackable-only   — guild_items has no item_id/lv/opt columns (a stackable-only vault, PK
//     (guild_id, item_no)), so an instanced/unique item CANNOT be stored
//     without silently flattening its per-instance state. Reject a unique-type
//     (or Money) item with CodeGuildStorageItemNotStackable BEFORE the consume
//     (FS-B2). Money is excluded too: the vault holds Goods, and
//     ConsumeWarehouseFor panics on a Money itemNo (wrong door).
//   - capacity         — a NEW distinct item_no consumes one vault slot; the distinct-slot count
//     is capped by the current guild level (MaxStorageSlots(CalcLevel(exp))).
//     Depositing a new item_no into a full vault → CodeGuildStorageFull.
//     Topping up an item_no already in the vault takes no new slot, so it is
//     never blocked by the cap.
//   - sufficiency      — ConsumeWarehouseFor marks a warehouse shortfall on the diff, which
//     ValidateOptionalDiff turns into CodeInsufficientItem.
//
// The move is ONE tx (items consume → guild_items UPSERT). A deposit is a SPEND, not an
// acquisition, so there is deliberately NO GetItem/trackDiff or users.level fold (Money/Exp are
// never Goods; the withdraw side is where the grant-site standing rules apply).
func handleStorageDeposit(c *gin.Context) {
	packet := &c2l.FGuildStorageDeposit{}
	if !bindGuild(c, packet) {
		return
	}
	// Amount must be positive — a zero/negative deposit is a malformed request, not a routine
	// gameplay rejection.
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

	// Fleet-docked gate — same server-authoritative predicate as the facility cargo consume.
	// A fleet that is not docked at the homestead cannot hand items to the guild vault.
	if !wfleet.IsFirstFleetDockedAtHomestead(s.Store()) {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// Stackable-only guard (FS-B2): the item must be a real, stackable, non-Money good. A
	// non-existent, unique-type, or Money itemNo can never occupy a (guild_id, item_no) vault
	// slot, so reject it BEFORE touching inventory (also avoids the ConsumeWarehouseFor panic).
	row, ok := cms.Item[packet.ItemNo]
	if !ok || row.ItemType == cms.ItemTypeMoney || cms.IsUniqueType(row.ItemType) {
		rtutil.JsonSerr(c, serr.CodeGuildStorageItemNotStackable)
		return
	}

	// Capacity gate: a deposit of an item_no not already in the vault would open a NEW distinct
	// slot, so it is blocked when the vault is at the current-level slot cap. A top-up of an
	// existing item_no reuses its slot and is never blocked. The slot count is re-read here
	// (handler-side, before the tx) — the accepted mild count-race is the same FOR-UPDATE-less
	// residual the rest of the guild domain lives with (wdb/guild.go header).
	existing, err := wdb.LoadGuildItems(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if !guildItemsContain(existing, packet.ItemNo) {
		if int32(len(existing)) >= wguild.MaxStorageSlots(wguild.CalcLevel(guild.Exp)) {
			rtutil.JsonSerr(c, serr.CodeGuildStorageFull)
			return
		}
	}

	// Consume from the itemstore (warehouse) ONLY — a deposit draws from the player's held goods,
	// never from fleet 선창 cargo. ConsumeWarehouseFor marks a shortfall on the diff, which
	// ValidateOptionalDiff rejects with CodeInsufficientItem (also runs the storage gate).
	itemDiff := genv.NewItemDiff()
	witem.ConsumeWarehouseFor(s.Store().Inven, packet.ItemNo, int(packet.Amount), itemDiff)
	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Persist in ONE tx: items consume (8) → guild_items UPSERT (23) — ascending lock order.
	if err := wdb.SaveGuildStorageDeposit(s.UserId(), s.ServerId(), guild.GuildId,
		packet.ItemNo, packet.Amount, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Memory: apply the consume only after tx success (GO_RULE API Coding Flow step 5).
	witem.ApplyToInventory(s, itemDiff)

	// Reload the vault for the response (post-deposit contents).
	items, err := wdb.LoadGuildItems(guild.GuildId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	out := &l2c.FGuildStorageDeposit{
		Items: items,
		// ItemDiffToProtoItems requires Applied state and flips it to Packetized, so it runs
		// AFTER ApplyToInventory (mirrors handleExpandTile ordering). The signed delta (negative
		// for the consume) lets the client update its ItemStore additively.
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
