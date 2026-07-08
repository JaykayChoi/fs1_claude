#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Local;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Errors;

namespace FS1.Backend.Local.World
{
    // The result of splitting a folded material requirement itemstore-first / 선창-fallback —
    // the localbackend mirror of the go server's witem.ConsumeWithCargoFallback return
    // (go witem/cargo_fallback.go). Defined here as the single source so both this world and its
    // consumer reference one struct. `InvSpends` is the per-distinct-item_no
    // ITEMSTORE part (invPart) the route's DB deducts + the model SpendStacks (NOT the full
    // need — the cargo part is consumed separately); `CargoSlots` is the parsed cargo manifest
    // with the cargo parts already removed (in place, AverageCost preserved, slots dropped at 0);
    // `NewCargoJson` is that list marshaled (NULL when emptied); `CargoChanged` is true iff any
    // cargo part was drawn (the gate on persisting/publishing the fleet); `Ok` is false when
    // itemstore+cargo together cannot cover some material (the caller drives the existing
    // InsufficientItem reject). On Ok the invariant invPart + cargoPart == need holds per
    // material by construction.
    //
    // internal (not public) despite spanning the world + its consumer: it exposes a
    // List<CargoSlot>, and CargoSlot is an internal model-only type — a public struct cannot
    // surface it. internal already lets both the world (FS1.Backend.Local.World) and the
    // consumer (FS1.Backend.Local) reference it, since they share the one Assembly-CSharp.
    internal struct CargoFallbackSplit
    {
        public Dictionary<int, long> InvSpends;
        public List<CargoSlot> CargoSlots;
        public string NewCargoJson;
        public bool CargoChanged;
        public bool Ok;
    }
    // The localbackend `world/witem` mirror — the consolidation point for the item-economy logic
    // currently inlined/scattered across the 6 mutation backends (Facility / Mail / Cargo /
    // Trade / Cheat / Track). Method names map 1:1 against the go server's `world/witem`
    // package so the localbackend authority greps against the same vocabulary as the server it
    // mirrors (route -> world -> store): a backend route owns tx/lock/publish/freshness; this
    // world owns the math + model ops; the model/statics own the storage primitives.
    //
    // What stays on the ROUTE (per LOCALBACKEND.md), NOT here: the SQLite transaction, the
    // per-backend mutationLock, the LoadedForSaveId freshness guard, and every
    // eventBus.Publish call (each endpoint chooses delta vs post-state — R8). The world is the
    // pure-math / model-op layer the route calls INSIDE that envelope.
    //
    // Parity-by-delegation: every method here DELEGATES to the existing shared statics
    // (LocalStorageGuard / CargoCostBlend) or the shared model (LocalItemModel /
    // LocalFacilityModel) rather than re-deriving the arithmetic. Wrapping (not re-implementing)
    // keeps the localbackend behaviour byte-identical to the code it consolidates — there is exactly
    // one copy of each rule, and this class only wires the calls together.
    //
    // Two layers live here. The PURE / read methods (validation, folds, reads) may be called
    // pre-tx. The model-MUTATING consume/grant methods (ConsumeStackItemToDiff /
    // ConsumeUniqueItemToDiff / ApplyGrantedRows / ApplyGrantedRowsWithCost / AddStackItemToDiff)
    // mutate LocalItemModel and so MUST be called POST-COMMIT by the route (mutate-after-commit,
    // R9): the route owns the tx, the freshness guard, and every eventBus.Publish — each endpoint
    // chooses delta vs post-state (R8), so these methods only BUILD the Item lists and never
    // publish. BuildGrantedItemDiff is PURE (reads the granted rows, no mutation) and is
    // golden-testable. No consumer is re-pointed onto these yet — a later task moves each
    // consumer's inline block onto the matching method here; this checkpoint adds the methods so
    // that re-point is behavior-identical.
    //
    // SERVER-PARITY: go/lobbyd/world/witem/item.go#ValidateOptionalDiff — change both sides
    // SERVER-PARITY: go/lobbyd/world/witem/storage.go#UsedCapacity — change both sides
    // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#ConsumeWithCargoFallback — change both sides
    public sealed class LocalItemWorld
    {
        private readonly LocalItemModel itemModel;
        private readonly ICmsProvider cms;

        public LocalItemWorld(LocalItemModel itemModel, ICmsProvider cms)
        {
            this.itemModel = itemModel;
            this.cms = cms;
        }

        // Total Goods-type amount currently owned (go witem.UsedCapacity). Delegates to the
        // single storage-gate static so the Goods-only filter + missing-CMS=0 rule live in one
        // place.
        // SERVER-PARITY: go/lobbyd/world/witem/storage.go#UsedCapacity — change both sides
        public long UsedCapacity()
        {
            return LocalStorageGuard.UsedGoods(itemModel, cms);
        }

        // The net Goods increase a pending grant describes (go witem.GoodsNetIncreaseOf) — sums
        // only the Goods portion of the grant dict. Delegates to LocalStorageGuard.NetGoodsDelta.
        // SERVER-PARITY: go/lobbyd/world/witem/storage.go#GoodsNetIncreaseOf — change both sides
        public long GoodsNetIncreaseOf(IReadOnlyDictionary<int, long> grants)
        {
            return LocalStorageGuard.NetGoodsDelta(grants, cms);
        }

        // The Goods capacity granted by the user's placed storage (go witem.StorageCapacity).
        // Capacity is a FACILITY concern, so it is read off the facility model passed per-call
        // (the world never holds the facility model — a route may validate a grant against a
        // freshly loaded facility model).
        // SERVER-PARITY: go/lobbyd/world/witem/storage.go#StorageCapacity — change both sides
        public long StorageCapacity(LocalFacilityModel facilityModel)
        {
            return facilityModel.PlacedStorageCapacity(cms);
        }

        // Remaining Goods headroom (go witem.GoodsHeadroom): capacity minus used, clamped >= 0.
        // The two batch sites (GetAll/UnloadAll/Settle) compute this inline today; this is the
        // single clamped form.
        // SERVER-PARITY: go/lobbyd/world/witem/storage.go#GoodsHeadroom — change both sides
        public long GoodsHeadroom(LocalFacilityModel facilityModel)
        {
            return Math.Max(0, StorageCapacity(facilityModel) - UsedCapacity());
        }

        // The full storage gate (go witem.CheckStorageCapacity): wraps the four-call block
        // (net/used/capacity -> Check) into one call so a route validates a Goods grant with a
        // single predicate. net <= 0 grandfathers; used+net == capacity passes (inclusive).
        // SERVER-PARITY: go/lobbyd/world/witem/storage.go#CheckStorageCapacity — change both sides
        public bool CheckStorageCapacity(
            IReadOnlyDictionary<int, long> grants, LocalFacilityModel facilityModel)
        {
            return LocalStorageGuard.Check(
                UsedCapacity(), GoodsNetIncreaseOf(grants), StorageCapacity(facilityModel));
        }

        // The pre-tx validation judgment for a Goods grant (go witem.ValidateOptionalDiff):
        // returns null when the grant is allowed, or the SPECIFIC reject code otherwise. The
        // ORDER is load-bearing (R3, go ordering): the per-no MaxAmount cap clause runs FIRST —
        // an over-cap grant must fail with ItemLimitExceeded, NOT StorageCapacityExceeded — and
        // the storage clause runs SECOND. Mirrors the Mail/Track inline order
        // (ValidateGrantWithinCaps then ValidateStorageCapacity).
        // SERVER-PARITY: go/lobbyd/world/witem/item.go#ValidateOptionalDiff — change both sides
        public EErrorCode? ValidateOptionalDiff(
            IReadOnlyDictionary<int, long> grants, LocalFacilityModel facilityModel)
        {
            if (grants != null)
            {
                foreach (KeyValuePair<int, long> g in grants)
                {
                    if (!CheckCanInc(g.Key, g.Value))
                    {
                        return EErrorCode.ItemLimitExceeded;
                    }
                }
            }

            if (!CheckStorageCapacity(grants, facilityModel))
            {
                return EErrorCode.StorageCapacityExceeded;
            }

            return null;
        }

        // The STRICT per-item MaxAmount cap (go cms.CanIncItemAmount / GetItemMaxAmount), the
        // exact mirror of the Mail ValidateGrantWithinCaps loop and the Track reward cap loop:
        //   - a missing / invalid CMS row is treated as uncapped (skip -> true), matching the
        //     existing inline code (Track skips IsInvalid rows; Mail treats a null row as max 0);
        //   - MaxAmount == 0 means UNLIMITED (go GetItemMaxAmount returns math.MaxInt) -> true;
        //   - the int64-overflow guard: when amount > 0 and owned+amount wraps back to <= owned,
        //     reject (the candidate overflowed) -> false;
        //   - otherwise STRICT boundary: owned+amount <= MaxAmount passes (== max lands exactly
        //     at the cap and is allowed); owned+amount > MaxAmount rejects.
        public bool CheckCanInc(int itemNo, long amount)
        {
            CmsItemRow row = cms.GetItem(itemNo);
            if (row == null || row.IsInvalid())
            {
                return true;
            }
            long max = row.MaxAmount;
            if (max == 0L)
            {
                return true;
            }
            long owned = itemModel.OwnedAmount(itemNo);
            long candidate = owned + amount;
            if (amount > 0 && candidate <= owned)
            {
                return false;
            }
            return candidate <= max;
        }

        // Affordability of one stack spend (go witem.CheckCost) — does the stack item_no hold at
        // least `cost`. Trade gold gate + Buy/LevelUp material gate. Delegates to the model's
        // HasStack (false when absent).
        // SERVER-PARITY: go/lobbyd/world/witem/item.go#CheckCost — change both sides
        public bool CheckCost(int itemNo, long cost)
        {
            return itemModel.HasStack(itemNo, cost);
        }

        // Goods-type predicate (the Cargo/Trade IsGoods mirror): true only when the item_no
        // resolves to a Goods-type CMS row. An unknown item_no (null row) or a non-Goods type is
        // false — the exact predicate the cargo backends use to gate which items may ride cargo.
        public bool IsGoodsItem(int itemNo)
        {
            CmsItemRow row = cms.GetItem(itemNo);
            return row != null && row.ItemType == EItemType.Goods;
        }

        // Validates a warehouse-ONLY stack consume (go witem.ConsumeWarehouseFor) — the auction
        // escrow door: a listing removes exactly what the player sees in the warehouse and must
        // NEVER draw a shortfall from fleet cargo as a side effect (unlike the build/facility
        // material consume, where ConsumeWithCargoFallback is the intended door). Pre-tx
        // validate-only: true when every (item_no -> amount) entry is held in the itemstore at
        // its full amount; false on any shortfall (the backend rejects InsufficientItem). The
        // in-tx deduct is itemDb.DeductStack per entry; the post-commit model apply + diff build
        // is ConsumeStackItemToDiff — the standard three-phase spend envelope.
        //
        // Guards (programmer errors, loud by design — the wrong door must never silently pass,
        // mirroring the go panic): a Money item_no throws (currency spends go through
        // SpendCurrency) and a unique-type item_no throws (unique instances go through
        // ConsumeUniqueItemToDiff).
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#ConsumeWarehouseFor — change both sides
        public bool ConsumeWarehouseFor(IReadOnlyDictionary<int, long> needByNo)
        {
            if (needByNo == null || needByNo.Count == 0)
            {
                return true;
            }

            foreach (KeyValuePair<int, long> kv in needByNo)
            {
                CmsItemRow row = cms.GetItem(kv.Key);
                if (row == null || row.ItemType == EItemType.Money ||
                    ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    throw new System.InvalidOperationException(
                        $"ConsumeWarehouseFor called with non-stack or Money itemNo {kv.Key} (wrong door)");
                }
                if (kv.Value <= 0)
                {
                    continue;
                }
                if (!itemModel.HasStack(kv.Key, kv.Value))
                {
                    return false;
                }
            }
            return true;
        }

        // Folds parallel (nos, amounts) into per-distinct-item_no totals, mirroring go
        // witem.FoldMaterialNeeds: a MISSING amount index defaults to 1; a PRESENT amount is taken
        // verbatim, and a present amount <= 0 is DROPPED (go folds it as 0, which the downstream
        // required<=0 skip ignores — same net consume), never bumped to 1. Duplicate nos sum.
        // Used for the Buy `needByNo` / LevelUp / AddProducedCount material folds.
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#FoldMaterialNeeds — change both sides
        public Dictionary<int, long> FoldMaterialNeeds(
            IReadOnlyList<int> nos, IReadOnlyList<int> amounts)
        {
            return FoldGrant(nos, amounts, 1L);
        }

        // Generic parallel-array fold mirroring go's per-site folds: `missingDefault` applies ONLY
        // to a MISSING amount index; a PRESENT amount is taken verbatim. Any resulting amount <= 0
        // is DROPPED, never bumped to the default — matching go, where a present <= 0 material folds
        // as 0 (skipped downstream by required<=0) and a product/reward with grantAmount <= 0 is
        // skipped. So material/product pass default 1 (missing -> 1; present-<=0 dropped) and the
        // Track REWARD fold passes 0 (missing -> dropped; present-<=0 dropped). Duplicate nos sum.
        public Dictionary<int, long> FoldGrant(
            IReadOnlyList<int> nos, IReadOnlyList<int> amounts, long missingDefault)
        {
            var folded = new Dictionary<int, long>();
            int count = nos != null ? nos.Count : 0;
            for (int i = 0; i < count; i++)
            {
                long amount = (amounts != null && i < amounts.Count) ? amounts[i] : missingDefault;
                if (amount <= 0)
                {
                    // Present-<=0 (or a missing amount when missingDefault is 0, the reward fold):
                    // dropped, never bumped to the default — go folds the present value verbatim
                    // (material sums 0 -> skipped downstream; product/reward skip grantAmount<=0).
                    // A missing index with default 1 is already > 0 and never reaches here.
                    continue;
                }
                folded.TryGetValue(nos[i], out long running);
                folded[nos[i]] = running + amount;
            }
            return folded;
        }

        // Total owned for an item_no (go CountByNo) — the model read every affordability /
        // completion / cap check uses. Delegates to LocalItemModel.OwnedAmount (0 if none).
        public long OwnedAmount(int itemNo)
        {
            return itemModel.OwnedAmount(itemNo);
        }

        // The stack's current weighted-average acquisition cost (the cargo-blend old-cost read).
        // Delegates to LocalItemModel.StackAverageCost (0 if absent).
        public int StackAverageCost(int itemNo)
        {
            return itemModel.StackAverageCost(itemNo);
        }

        // Spends each (item_no -> amount) entry from the stack itemstore and builds the matching
        // NEGATIVE-delta Item list (go witem.ConsumeStackItemToDiff) — the consolidation of the
        // identical spend loop in Facility (Buy/LevelUp/AddProducedCount/Settle), Cargo-load, and
        // Trade-buy. Each entry: SpendStack(no, amount) -> Item{ Amount = -amount } built from the
        // spent entry's identity/display fields (Id/No/Lv/Opt), matching the inline blocks
        // field-for-field (the (ItemId)(ulong) / (ItemNo) / (I64Id) casts). A null spent entry
        // (item_no absent — a caller-contract violation HasStack/CheckCost would have rejected) is
        // SKIPPED, never appended, exactly as every inline loop guards `if (spent != null)`.
        // Sufficiency is the caller's pre-tx concern (CheckCost): this is a pure apply.
        //
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish (R8).
        // SERVER-PARITY: go/lobbyd/world/witem/item.go#ConsumeStackItemToDiff — change both sides
        public List<Item> ConsumeStackItemToDiff(IReadOnlyDictionary<int, long> invSpends)
        {
            var itemDiff = new List<Item>(invSpends != null ? invSpends.Count : 0);
            if (invSpends == null)
            {
                return itemDiff;
            }
            foreach (KeyValuePair<int, long> spend in invSpends)
            {
                ItemModelEntry spent = itemModel.SpendStack(spend.Key, spend.Value);
                if (spent != null)
                {
                    itemDiff.Add(new Item
                    {
                        Id = (ItemId)(ulong)spent.Id,
                        No = (ItemNo)spent.No,
                        Amount = (I64Id)(-spend.Value),
                        Lv = spent.Lv,
                        Opt = spent.Opt,
                    });
                }
            }
            return itemDiff;
        }

        // Removes a UNIQUE instance by item_id and builds its amount-0 post-state Item (go
        // witem.ConsumeUniqueItemToDiff) — the localbackend mirror of Cheat.CheatDelUniqueItem
        // (RemoveById -> Item{ Amount = 0 }, the go DiffToProtoStatus post-state of a consumed
        // unique, so ItemStore drops the cache entry by id). The Item is built from the REMOVED
        // entry's post-state (Id/No/Lv/Opt) — identical to the inline block, where the same
        // instance is read for the DTO. Returns null when no entry matched (a caller-contract
        // violation FindById would have rejected ItemNotFound first), mirroring RemoveById's null.
        // SERVER-PARITY: go/lobbyd/world/witem/item.go#ConsumeUniqueItemToDiff — change both sides
        //
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish (R8).
        public Item ConsumeUniqueItemToDiff(long itemId)
        {
            ItemModelEntry removed = itemModel.RemoveById(itemId);
            if (removed == null)
            {
                return null;
            }
            return new Item
            {
                Id = (ItemId)(ulong)removed.Id,
                No = (ItemNo)removed.No,
                Amount = (I64Id)0,
                Lv = removed.Lv,
                Opt = removed.Opt,
            };
        }

        // Mirrors each DB-granted post-state row into the shared itemstore via ApplyGrant (cost-0:
        // AverageCost UNTOUCHED, R5) and returns the POST-STATE Item list (go witem.ApplyToInventory
        // status half) — the consolidation of Mail.ApplyGrantToModel, Facility
        // GetProducedItems/GetAll grant loops, Cheat stack/unique grant, and the Track reward grant
        // mirror. Each row: ApplyGrant(ItemId, ItemNo, Amount, Lv, Opt) -> itemModel.ToDto(entry).
        // null granted -> empty list (the inline guard). Use this ONLY for cost-0 grants; a grant
        // that changes the stack's acquisition cost (cargo unload) MUST use ApplyGrantedRowsWithCost
        // (R5 — the three grant paths stay distinct).
        //
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish (R8).
        //
        // Part D pointer (F5): the users.level write-only shadow is NOT written here — this funnel is
        // POST-COMMIT, so a users.level UPDATE at this site would fall outside the grant tx (violating
        // the same-tx rule). Instead the level change is DETECTED PRE-apply via
        // LocalUserLevel.DeltaFromGrant (against the pre-grant Exp total, before this method mirrors
        // the grant) and WRITTEN inside the tx-owning SaveXxxAsync (LocalUserLevel.WriteInTransaction).
        public List<Item> ApplyGrantedRows(List<ItemRow> granted)
        {
            var itemStatus = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return itemStatus;
            }
            foreach (ItemRow row in granted)
            {
                ItemModelEntry entry = itemModel.ApplyGrant(
                    row.ItemId, row.ItemNo, row.Amount, row.Lv, row.Opt);
                itemStatus.Add(itemModel.ToDto(entry));
            }
            return itemStatus;
        }

        // Mirrors each DB-granted post-state row into the shared itemstore via ApplyGrantWithCost
        // (writes the DB-returned blended ABSOLUTE average_cost, R5) and returns the POST-STATE Item
        // list — the consolidation of Cargo.ApplyGrantsAndBuildDiff (the cargo UNLOAD grant). Each
        // row: ApplyGrantWithCost(ItemId, ItemNo, Amount, AverageCost, Lv, Opt) ->
        // itemModel.ToDto(entry). null granted -> empty list. DISTINCT from ApplyGrantedRows by the
        // average_cost write (R5) — the only cost-recording grant path; never unify the two.
        //
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish (R8).
        public List<Item> ApplyGrantedRowsWithCost(List<ItemRow> granted)
        {
            var itemDiff = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return itemDiff;
            }
            foreach (ItemRow row in granted)
            {
                ItemModelEntry entry = itemModel.ApplyGrantWithCost(
                    row.ItemId, row.ItemNo, row.Amount, row.AverageCost, row.Lv, row.Opt);
                itemDiff.Add(itemModel.ToDto(entry));
            }
            return itemDiff;
        }

        // Credits a KNOWN stack item amount-only and builds its single SIGNED-delta Item (go
        // witem.AddStackItemToDiff) — the localbackend mirror of Trade SELL gold credit
        // (SpendStack(no, -amount) -> BuildGoldDiff(credited, +amount)). The credit goes through
        // SpendStack with a NEGATIVE spend so the stack's average_cost is left UNTOUCHED (R5): a
        // positive ApplyGrantWithCost would stamp a cost and corrupt the gold row. The Item carries
        // the SIGNED +amount (positive credit), built from the credited entry's identity/display
        // fields — identical to BuildGoldDiff field-for-field. Returns null when the stack is absent
        // (SpendStack returned null), mirroring the inline `if (gold != null)` guard.
        //
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish (R8).
        // SERVER-PARITY: go/lobbyd/world/witem/item.go#AddStackItemToDiff — change both sides
        public Item AddStackItemToDiff(int itemNo, long amount)
        {
            ItemModelEntry credited = itemModel.SpendStack(itemNo, -amount);
            if (credited == null)
            {
                return null;
            }
            return new Item
            {
                Id = (ItemId)(ulong)credited.Id,
                No = (ItemNo)credited.No,
                Amount = (I64Id)amount,
                Lv = credited.Lv,
                Opt = credited.Opt,
            };
        }

        // Builds the granted items as a SIGNED DELTA list (positive amounts) — the localbackend mirror of
        // go witem.ItemDiffToProtoItems, the payload both the wire ItemDiff and the ItemDiffEvent
        // carry (the reward popup renders it). PURE: reads the granted rows + CMS, mutates nothing,
        // so it is golden-testable. Consolidates Mail.BuildGrantedItemDiff + the Track reward delta
        // build. The DELTA differs from the granted ROW amount:
        //   - Unique: row.Amount is 1 per unit, but the delta is +1 each (branch on
        //     ItemTypeEx.IsUniqueType, exactly as the Mail/Track inline code).
        //   - Stack: GrantAttachments folds a whole item_no into ONE post-state row, so the delta is
        //     the ACQUIRED amount grants[item_no].
        // CAP-DROP GATE (R13): a requested item_no that is ABSENT from `granted` (dropped by the
        // DB-side MaxAmount cap) is naturally excluded — iterating `granted` never visits it — and a
        // computed delta <= 0 is SKIPPED, so an over-cap-dropped item never reaches the reward popup.
        // Each surviving row reuses ItemRowMapper.Map (the wrapper-struct casts) then overrides the
        // post-state Amount with the signed delta — field-for-field with Mail's inline block.
        public List<Item> BuildGrantedItemDiff(
            List<ItemRow> granted, IReadOnlyDictionary<int, long> grants)
        {
            var diff = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return diff;
            }
            foreach (ItemRow row in granted)
            {
                CmsItemRow ir = cms.GetItem(row.ItemNo);
                long delta;
                if (ir != null && ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    delta = 1L;
                }
                else
                {
                    long requested = 0L;
                    if (grants != null)
                    {
                        grants.TryGetValue(row.ItemNo, out requested);
                    }
                    delta = requested;
                }
                if (delta <= 0)
                {
                    continue;
                }
                Item item = ItemRowMapper.Map(row);
                item.Amount = (I64Id)delta;
                diff.Add(item);
            }
            return diff;
        }

        // ConsumeWithCargoFallback computes the itemstore-first / 선창-fallback split for a folded
        // per-item_no material requirement — the localbackend mirror of the go server's
        // witem.ConsumeWithCargoFallback (go witem/cargo_fallback.go). The single implementation
        // the four facility-consume sites — Buy / LevelUp / AddProducedCount / Settle — all call.
        // The itemstore is drawn
        // FIRST; any shortfall is taken from the FirstFleet's cargo, but ONLY when `docked` (the
        // caller passes its IsFirstFleetDockedAtHomestead, so cargo is simply not counted when not
        // docked — preserving today's itemstore-only behavior). `fleet` is the FirstFleet model
        // entry (the cargo source); it may be null when no fleet is loaded, in which case cargo is
        // not counted regardless of `docked`. `fleetModel` owns the cargo-slot ops
        // (ParseCargoSlots / CargoAmountByNo, plus the static DecrementCargoSlot / MarshalCargoSlots)
        // — those STAY on LocalFleetModel; the world only orchestrates them.
        //
        // For each material: inv = OwnedAmount; cargoAvail = (docked && fleet != null) ?
        // CargoAmountByNo : 0. If inv + cargoAvail < need → Ok=false (the caller rejects exactly as
        // its itemstore-only path does). Else invPart = min(need, inv), cargoPart = need - invPart;
        // invPart folds into InvSpends, and cargoPart (when > 0) decrements the parsed cargo slot
        // list (DecrementCargoSlot — AverageCost preserved, slot dropped at 0). The cargo list is
        // parsed ONCE from the entry and mutated across all materials, then marshaled once into
        // NewCargoJson, so a multi-material consume folds into ONE cargo delta (the server's single
        // newCargo). NOT model-mutating: it splits on a PARSED COPY of the cargo manifest; the
        // route applies InvSpends (ConsumeStackItemToDiff) and the cargo merge (fleetModel.ApplyCargo)
        // post-commit.
        // internal (not public) because its return type CargoFallbackSplit is internal (it exposes
        // an internal CargoSlot list). The sole caller — LocalFacilityBackend — is same-assembly, so
        // internal is sufficient; a public method may not surface an internal return type.
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#ConsumeWithCargoFallback — change both sides
        internal CargoFallbackSplit ConsumeWithCargoFallback(
            IReadOnlyDictionary<int, long> needByNo, bool docked,
            FleetModelEntry fleet, LocalFleetModel fleetModel)
        {
            var result = new CargoFallbackSplit
            {
                InvSpends = new Dictionary<int, long>(needByNo.Count),
                Ok = true,
            };

            // Parse the cargo manifest ONCE — every material's cargo draw decrements THIS list, so
            // a later material sees the reduction an earlier one made (a recipe listing the same
            // item_no twice was already folded by the caller, so this is per distinct item_no, but
            // the single shared list is still the correct discipline). Null when no fleet / not docked.
            List<CargoSlot> cargoSlots =
                (docked && fleet != null) ? fleetModel.ParseCargoSlots(fleet) : null;

            foreach (KeyValuePair<int, long> need in needByNo)
            {
                long required = need.Value;
                if (required <= 0)
                {
                    continue;
                }

                long inv = itemModel.OwnedAmount(need.Key);
                long cargoAvail = cargoSlots != null
                    ? fleetModel.CargoAmountByNo(fleet, need.Key)
                    : 0;

                if (inv + cargoAvail < required)
                {
                    // Even itemstore + cargo cannot cover this material — drive the caller's
                    // existing InsufficientItem reject (no new error code).
                    result.Ok = false;
                    return result;
                }

                long invPart = required < inv ? required : inv; // min(required, inv)
                long cargoPart = required - invPart;             // invPart + cargoPart == required

                if (invPart > 0)
                {
                    result.InvSpends[need.Key] = invPart;
                }
                if (cargoPart > 0)
                {
                    // DecrementCargoSlot returns false only on an over-draw / missing slot, which
                    // the inv + cargoAvail >= required guard above already precludes — but keep the
                    // result honest: a false here means the cargo could not actually cover the part,
                    // so treat it as insufficient rather than silently under-consuming.
                    if (!LocalFleetModel.DecrementCargoSlot(cargoSlots, need.Key, cargoPart))
                    {
                        result.Ok = false;
                        return result;
                    }
                    result.CargoChanged = true;
                }
            }

            result.CargoSlots = cargoSlots;
            result.NewCargoJson = result.CargoChanged
                ? LocalFleetModel.MarshalCargoSlots(cargoSlots)
                : null;
            return result;
        }

        // ConsumeWithCargoFallbackBatch consumes ONE material spend (itemNo × amount) for the
        // facility status-batch settlement, itemstore-FIRST then 선창 cargo — the cargo-aware per-spend
        // split extracted from LocalFacilityBackend.SettleAllFacilities. The facility iteration, the
        // affordability (ownedByNo) pre-pass, and the settle bookkeeping STAY on the backend (L6); this
        // op owns ONLY the split, so the settle loop routes every cargo-aware spend through the SAME
        // named door as the single-shot ConsumeWithCargoFallback. It is a legitimate cargo-aware door
        // (itemstore FIRST, cargo covers the shortfall) — NOT a warehouse-only Goods consume.
        //
        // The two batch-cumulative accumulators are advanced BY REFERENCE so the next (higher
        // facility_id) facility in the pass sees BOTH reductions — the invariant that stops an
        // intra-batch double-spend:
        //   - consumed:      itemstore units drawn so far this batch (per item_no) — the caller's
        //     ownedByNo subtracts it, and this op adds each drawn invPart into it.
        //   - consumedCargo: 선창 cargo units drawn so far this batch (per item_no).
        // `mergedSpends` is the pass-wide per-item_no ITEMSTORE total the caller persists +
        // ConsumeStackItemToDiff-es post-commit (the localbackend defers the diff build to post-commit,
        // where go builds it inline into mergedDiff — the pre-tx/post-commit split, otherwise identical).
        // `cargoSlots` is the running shared parsed cargo list, mutated IN PLACE (DecrementCargoSlot),
        // or null when the fleet is not docked (then cargoPart is always 0 by the caller's ownedByNo,
        // so no cargo is drawn). Returns whether THIS spend drew from cargo — the caller ORs it into its
        // running cargoChanged flag. The caller's ownedByNo already guaranteed combined sufficiency
        // (invAvail + cargoAvail >= amount), so the cargo part never exceeds the remaining cargo; a
        // no-op DecrementCargoSlot (accounting/cargo divergence — unreachable given ownedByNo) does NOT
        // advance consumedCargo, so a later facility never under-sees the remaining cargo.
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#ConsumeWithCargoFallbackBatch — change both sides
        internal bool ConsumeWithCargoFallbackBatch(
            int itemNo, long amount,
            Dictionary<int, long> mergedSpends, List<CargoSlot> cargoSlots,
            Dictionary<int, long> consumed, Dictionary<int, long> consumedCargo)
        {
            // Net-available itemstore for this spend = live owned minus what earlier (lower
            // facility_id) facilities already drew this pass. Clamp at 0 defensively.
            consumed.TryGetValue(itemNo, out long invAlready);
            long invAvail = itemModel.OwnedAmount(itemNo) - invAlready;
            if (invAvail < 0)
            {
                invAvail = 0;
            }
            long invPart = amount < invAvail ? amount : invAvail; // min(amount, invAvail)
            long cargoPart = amount - invPart;

            bool cargoChanged = false;
            if (invPart > 0)
            {
                mergedSpends.TryGetValue(itemNo, out long mergedRunning);
                mergedSpends[itemNo] = mergedRunning + invPart;
                consumed[itemNo] = invAlready + invPart;
            }
            if (cargoPart > 0 && cargoSlots != null)
            {
                if (LocalFleetModel.DecrementCargoSlot(cargoSlots, itemNo, cargoPart))
                {
                    consumedCargo.TryGetValue(itemNo, out long cargoRunning);
                    consumedCargo[itemNo] = cargoRunning + cargoPart;
                    cargoChanged = true;
                }
            }
            return cargoChanged;
        }

        // MoveWarehouseToCargo debits `count` units of a Goods stack's itemNo from the itemstore
        // (warehouse) and returns the matching NEGATIVE-delta Item list — the itemstore (warehouse)
        // half of a warehouse→선창 (item/loadCargo) move. It is the ONE inherently warehouse-only-Goods
        // need (you cannot load cargo FROM cargo); routing loadCargo's warehouse debit through this
        // named door means no bare itemstore-consume is invoked directly at that site.
        //
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): go's MoveWarehouseToCargo FUSES the warehouse-dec AND
        // the cargo-inc (MergeCargo) into one call returning newCargo. The localbackend cannot fuse them:
        // the destination cargo JSON must be built PRE-tx (it is written in the loadCargo tx), while the
        // itemstore SpendStack must run POST-commit (mutate-after-commit — model == DB). So the cargo-inc
        // stays on LocalFleetModel.MergeCargoSlot (pre-tx, per this codebase's item-world/fleet-model
        // split — a cargo slot is a fleet-manifest op, not an item-world op); THIS method owns only the
        // post-commit warehouse-dec half. Behaviour is byte-identical to the fused go op.
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish.
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#MoveWarehouseToCargo — change both sides
        public List<Item> MoveWarehouseToCargo(int itemNo, long count)
        {
            return ConsumeStackItemToDiff(new Dictionary<int, long> { { itemNo, count } });
        }

        // SpendCurrency debits `amount` units of a Money currency itemNo from the itemstore and builds
        // the matching NEGATIVE-delta Item list — the single named op for currency (gold) spends, the
        // deliberately Money-GUARDED sibling of ConsumeWithCargoFallback. Currency lives only in the
        // vault and is NEVER held in the FirstFleet's 선창 (cargo holds Goods only), so there is
        // intentionally NO cargo fallback here.
        //
        // The Money guard is what makes the single-door structure airtight: a Goods material can NEVER
        // be warehouse-only-consumed through this door, because a non-Money itemNo throws (a routing bug
        // — the material belongs on ConsumeWithCargoFallback — caught LOUDLY rather than silently
        // skipping cargo). This is the C# mirror of the go panic; it can only fire on a programmer error.
        //   - amount <= 0 is a no-op (a free cost — the caller's row carries no charge).
        //   - Affordability is the caller's PRE-tx concern (CheckCost); this is the post-commit spend
        //     (like ConsumeStackItemToDiff). A missing stack yields an empty list (ConsumeStackItemToDiff
        //     skips a null spent entry), exactly as the caller's CheckCost would already have rejected.
        // MUST be called post-commit by the route (mutate-after-commit); the route owns publish.
        // SERVER-PARITY: go/lobbyd/world/witem/cargo_fallback.go#SpendCurrency — change both sides
        public List<Item> SpendCurrency(int itemNo, long amount)
        {
            CmsItemRow row = cms.GetItem(itemNo);
            if (row == null || row.ItemType != EItemType.Money)
            {
                // Money-guard: the currency door only spends Money. A Goods material reaching here is a
                // routing bug (it belongs on ConsumeWithCargoFallback) — throw so it can never silently
                // become a warehouse-only Goods consume.
                throw new InvalidOperationException(
                    $"SpendCurrency called with non-Money itemNo {itemNo} (currency door only)");
            }
            if (amount <= 0)
            {
                return new List<Item>();
            }
            return ConsumeStackItemToDiff(new Dictionary<int, long> { { itemNo, amount } });
        }

        // HasCurrency answers "does the itemstore hold ANY stack row of this currency itemNo" — the
        // existence probe (NOT a consume), routed through the world so no backend touches LocalItemModel
        // directly (the source-guard invariant, RunCargoFallbackGuardTests). Mirrors the go trade/sell
        // goldStack != nil gate: HasStack(itemNo, 0) is true iff a row exists (any amount >= 0). No
        // Money-guard — a read never mutates, so it cannot open a warehouse-only-Goods consume hole.
        public bool HasCurrency(int itemNo)
        {
            return itemModel.HasStack(itemNo, 0);
        }
    }
}
#endif
