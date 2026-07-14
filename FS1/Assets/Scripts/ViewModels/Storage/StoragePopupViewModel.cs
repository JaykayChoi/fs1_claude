using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.ViewModels.Storage
{
    /// <summary>
    /// Read-only presentation model for the warehouse (창고) popup. Merges the
    /// player's owned items (<see cref="IItemStore.Items"/>) and facilities
    /// (<see cref="IFacilityStore.Facilities"/>) into a single
    /// <see cref="StorageEntryVm"/> list the grid + <c>ItemIconView</c> consume
    /// uniformly. Display-only: it never mutates a store and issues no network/CMS
    /// writes (the warehouse interaction backend — equip / sell — does not exist yet,
    /// so the tooltip's action buttons stay hidden).
    ///
    /// Registered as a DI singleton; the View re-reads live state on every open
    /// (stores are always current), so no per-open ViewModel factory is needed.
    /// </summary>
    public sealed class StoragePopupViewModel
    {
        // The primary fleet's total cargo (선창) capacity = Σ member ships' CargoCapacity, computed
        // live from the fleet roster + CMS (FleetCargoCapacity.FirstFleetCapacity). Mirrors the
        // authoritative go server / localbackend capacity gate (same Σ), so the load/unload math
        // below clamps against the real per-fleet cap and never sends an over-capacity request. 0
        // for an empty fleet; the backend stays the authority and re-validates.
        private long ShipHoldCapacityMax => FleetCargoCapacity.FirstFleetCapacity(fleetStore, cms);

        // ConstraintMessage key toasted by the 창고 레벨업 client guard when the user level gate blocks
        // the upgrade (LOCALIZATION §B2). The material-short case reuses CommonUI's shared "재료 부족"
        // (Loc_NotEnoughItem) and is toasted BY THE VIEW from that table (mirroring
        // ProductionPopupView.OnProduceClicked), so only the level-lock key lives here.
        private const string StorageLevelLockedBlockKey = "Loc_StorageLevelLocked";

        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly IFleetStore fleetStore;
        private readonly ICmsProvider cms;
        private readonly ICargoBackend cargoBackend;
        private readonly IFacilityBackend facilityBackend;

        // The category tabs after the 전체(All) sentinel: every EInventoryCategory
        // except None(0) and Max — i.e. Facility, Goods, Item — in declaration order.
        // Built once; the enum is CMS-generated and immutable at runtime.
        private readonly List<EInventoryCategory> tabCategories;

        public StoragePopupViewModel(
            IItemStore itemStore, IFacilityStore facilityStore, IFleetStore fleetStore,
            ICmsProvider cms, ICargoBackend cargoBackend, IFacilityBackend facilityBackend)
        {
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.fleetStore = fleetStore;
            this.cms = cms;
            this.cargoBackend = cargoBackend;
            this.facilityBackend = facilityBackend;

            tabCategories = new List<EInventoryCategory>();
            foreach (EInventoryCategory cat in
                System.Enum.GetValues(typeof(EInventoryCategory)))
            {
                if (cat == EInventoryCategory.None || cat == EInventoryCategory.Max)
                {
                    continue;
                }
                tabCategories.Add(cat);
            }
        }

        // ── Store change observation (drives the popup's live grid refresh) ──────────────
        //
        // The View subscribes to these two events instead of reaching into the stores directly
        // (CLIENT_RULE §10.2: a View never sees a Store). BeginObserving / StopObserving wire this
        // VM to the underlying store events and are driven by the View's popup open / close, so —
        // exactly like the former in-View subscription — nothing is subscribed to the stores while
        // the cached popup is hidden. Subscription lives in a method, never the ctor (DI_GUIDE
        // Rule 3: no side effects in a DI-resolved constructor).

        /// <summary>Raised when the warehouse inventory changed (an item mutation / a load-unload ItemDiff).</summary>
        public event Action WarehouseChanged;

        /// <summary>Raised when the first fleet's cargo changed (a load / unload / unload-all).</summary>
        public event Action CargoChanged;

        /// <summary>
        /// Raised when the placed storage facility changed (a level-up applied the
        /// FacilityLevelUpStorage L2C event → FacilityStore.FacilityUpdated). The View rebuilds
        /// the 창고 레벨업 button (new next-level cost/lock) and refreshes the capacity text.
        /// </summary>
        public event Action StorageLevelChanged;

        private bool observing;

        /// <summary>
        /// Start mirroring the item + fleet-cargo store events onto <see cref="WarehouseChanged"/> /
        /// <see cref="CargoChanged"/>. Idempotent. Called by the View on popup open; paired with
        /// <see cref="StopObserving"/> on close/destroy so a hidden cached popup holds no live
        /// store subscription.
        /// </summary>
        public void BeginObserving()
        {
            if (observing)
            {
                return;
            }
            itemStore.ItemsChanged += OnStoreItemsChanged;
            fleetStore.FleetCargoChanged += OnStoreCargoChanged;
            facilityStore.FacilityUpdated += OnStoreFacilityUpdated;
            observing = true;
        }

        /// <summary>Stop mirroring the store events (see <see cref="BeginObserving"/>). Idempotent.</summary>
        public void StopObserving()
        {
            if (!observing)
            {
                return;
            }
            itemStore.ItemsChanged -= OnStoreItemsChanged;
            fleetStore.FleetCargoChanged -= OnStoreCargoChanged;
            facilityStore.FacilityUpdated -= OnStoreFacilityUpdated;
            observing = false;
        }

        private void OnStoreItemsChanged()
        {
            WarehouseChanged?.Invoke();
        }

        private void OnStoreCargoChanged()
        {
            CargoChanged?.Invoke();
        }

        private void OnStoreFacilityUpdated()
        {
            StorageLevelChanged?.Invoke();
        }

        // Tabs shown after the 전체(All) sentinel, in order: [Facility, Goods, Item].
        public IReadOnlyList<EInventoryCategory> TabCategories => tabCategories;

        // Localized tab label for a category (Facility / Goods / Item) via the enum-text
        // table — the same "enemtext" mechanism the bottom tray uses for its categories.
        public string CategoryLabel(EInventoryCategory cat)
        {
            string label = CmsEx.GetLocalizedEnumText(nameof(EInventoryCategory), (int)cat);
            return string.IsNullOrEmpty(label) ? cat.ToString() : label;
        }

        /// <summary>
        /// Warehouse capacity as "used / max" (plain integers, e.g. "28 / 60"). Same
        /// semantics as the top bar: used = the sum of all Goods amounts
        /// (<see cref="IItemStore.GoodsAmountSum"/>); max = the placed storage facility's
        /// <c>CmsStorageLevelRow.Capacity</c>, or 0 when no storage is placed.
        /// </summary>
        public string WarehouseCapacityText()
        {
            return $"{itemStore.GoodsAmountSum} / {WarehouseCapacityMax()}";
        }

        // The placed storage facility's CmsStorageLevelRow.Capacity (the warehouse 용량 max),
        // or 0 when no storage is placed. Shared by WarehouseCapacityText (display) and
        // MaxUnload (the unload clamp — unload must not overflow the warehouse).
        private long WarehouseCapacityMax()
        {
            int? level = facilityStore.PlacedStorageLevel;
            if (level.HasValue)
            {
                CmsStorageLevelRow row = cms?.GetStorageLevel(level.Value);
                if (row != null)
                {
                    return row.Capacity;
                }
            }
            return 0;
        }

        // Total goods currently carried in the first fleet's hold (sum of cargo amounts).
        // Shared by ShipHoldCapacityText (display) and MaxLoad (the load clamp against the
        // per-fleet cargo capacity). A missing fleet / empty cargo reads as 0.
        private long CargoUsed()
        {
            long used = 0;
            FS1.Network.Fleet first = fleetStore.FirstFleet;
            if (first?.Cargos != null)
            {
                foreach (FleetCargo cargo in first.Cargos)
                {
                    used += cargo.Amount;
                }
            }
            return used;
        }

        /// <summary>
        /// Ship hold (선창) capacity as "used / max": used = the sum of the first fleet's
        /// cargo amounts (<see cref="FleetCargo.Amount"/>), max = the per-fleet capacity
        /// (<see cref="ShipHoldCapacityMax"/> = Σ member ships' CargoCapacity). No fleet / empty
        /// cargo reads as "0 / max"; an empty fleet reads "0 / 0".
        /// </summary>
        public string ShipHoldCapacityText()
        {
            return $"{CargoUsed()} / {ShipHoldCapacityMax}";
        }

        /// <summary>
        /// Ship hold (선창) capacity as numeric (used, max): used = the sum of the first fleet's
        /// cargo amounts, max = the per-fleet <see cref="ShipHoldCapacityMax"/> cap. The numeric
        /// twin of <see cref="ShipHoldCapacityText"/> — reuses the same <see cref="CargoUsed"/> +
        /// cap so the load-target capacity snapshot for <c>ItemQuantityPopupParams</c> derives the
        /// cap one way. <c>used</c> is bounded by the cap, so the casts to int are safe.
        /// </summary>
        public (int used, int max) ShipHoldCapacity()
        {
            return ((int)CargoUsed(), (int)ShipHoldCapacityMax);
        }

        /// <summary>
        /// Warehouse capacity as numeric (used, max): used = the sum of all Goods amounts
        /// (<see cref="IItemStore.GoodsAmountSum"/>), max = the placed storage facility's
        /// capacity (<see cref="WarehouseCapacityMax"/>), or 0 when no storage is placed. The
        /// numeric twin of <see cref="WarehouseCapacityText"/> — reuses the same internals so the
        /// unload-target capacity snapshot never re-parses the text. <c>max</c> CAN be 0 (no
        /// storage placed); the popup's capacity formulas guard <c>CapMax &lt;= 0</c>, so passing
        /// the 0 through is safe.
        /// </summary>
        public (int used, int max) WarehouseCapacity()
        {
            return ((int)itemStore.GoodsAmountSum, (int)WarehouseCapacityMax());
        }

        // ── 창고 레벨업 (storage level-up) ────────────────────────────────────────────
        //
        // The warehouse panel's full-width 창고 레벨업 button upgrades the single placed storage
        // facility to its next CmsStorageLevelRow via IFacilityBackend.LevelUpStorageAsync. All the
        // presentation predicates the View renders (next-level cost, red-when-short materials, the
        // user-level lock, the max-level disable) are pure reads over CMS + the two live stores —
        // the client-side twin of the go server/localbackend levelUpStorage validation, so a doomed
        // press is blocked with a ConstraintMessage toast instead of round-tripping (LOCALIZATION §B2).

        /// <summary>
        /// True when a storage facility is placed (so the level-up button has a target). False =
        /// no storage on the map; the View hides the button entirely (nothing to upgrade).
        /// </summary>
        public bool HasPlacedStorage => facilityStore.PlacedStorageFacilityId.HasValue;

        /// <summary>
        /// The NEXT storage level's CMS row (current PlacedStorageLevel + 1), or null when the
        /// placed storage is already at the max defined level (no such row). A missing storage
        /// reads level 0 → the level-1 row, but the View gates on <see cref="HasPlacedStorage"/>.
        /// </summary>
        public CmsStorageLevelRow NextStorageLevelRow
        {
            get
            {
                int currentLevel = facilityStore.PlacedStorageLevel ?? 0;
                return cms?.GetStorageLevel(currentLevel + 1);
            }
        }

        /// <summary>
        /// Storage is placed AND there is no next-level row — the facility is at max level (the
        /// button shows "최대 레벨" and is disabled). False when no storage is placed (the button is
        /// hidden, not "max") or a next level exists.
        /// </summary>
        public bool IsMaxLevel => HasPlacedStorage && NextStorageLevelRow == null;

        /// <summary>
        /// The current user level is below the next level's <c>UnlockLevel</c> — the level gate
        /// blocks the upgrade (the button shows a lock + "Lv.N 필요" but stays pressable → toasts
        /// <c>Loc_StorageLevelLocked</c>). Mirrors GoverPopupViewModel's user-level source
        /// (total-Exp → CmsEx.UserLevelFromExp). False at max level (no next row).
        /// </summary>
        public bool IsLevelLocked
        {
            get
            {
                CmsStorageLevelRow row = NextStorageLevelRow;
                if (row == null)
                {
                    return false;
                }
                return CurrentUserLevel < row.UnlockLevel;
            }
        }

        /// <summary>The next level's required user level (<c>UnlockLevel</c>); 0 at max level.</summary>
        public int RequiredUnlockLevel => NextStorageLevelRow?.UnlockLevel ?? 0;

        /// <summary>
        /// Fold the next level's materials into distinct (itemNo, amount) needs — the client mirror of
        /// the authority's <c>LocalItemWorld.FoldMaterialNeeds</c> (SERVER-PARITY with go
        /// <c>witem.FoldMaterialNeeds</c>): a MISSING amount index defaults to 1, a PRESENT amount
        /// &lt;= 0 is dropped, and duplicate item_no entries are SUMMED into one need. First-seen order
        /// is preserved so the cost row renders stably. Empty at max level or when the row carries no
        /// materials. Shared by <see cref="BuildLevelUpMaterials"/> (display) and
        /// <see cref="IsAnyMaterialShort"/> (guard) so both judge affordability against the SAME folded
        /// needs the backend actually consumes.
        /// </summary>
        private List<(int itemNo, int amount)> FoldLevelUpNeeds()
        {
            var order = new List<int>();
            var needByNo = new Dictionary<int, int>();
            CmsStorageLevelRow row = NextStorageLevelRow;
            if (row?.MaterialItemNos == null)
            {
                return new List<(int, int)>();
            }
            for (int i = 0; i < row.MaterialItemNos.Count; i++)
            {
                int itemNo = row.MaterialItemNos[i];
                // Missing amount index → 1 (FoldMaterialNeeds default); a PRESENT amount <= 0 is dropped.
                bool hasAmount = row.MaterialItemAmounts != null && i < row.MaterialItemAmounts.Count;
                int amount = hasAmount ? row.MaterialItemAmounts[i] : 1;
                if (hasAmount && amount <= 0)
                {
                    continue;
                }
                if (needByNo.TryGetValue(itemNo, out int prev))
                {
                    needByNo[itemNo] = prev + amount;
                }
                else
                {
                    needByNo[itemNo] = amount;
                    order.Add(itemNo);
                }
            }
            var needs = new List<(int, int)>(order.Count);
            foreach (int itemNo in order)
            {
                needs.Add((itemNo, needByNo[itemNo]));
            }
            return needs;
        }

        /// <summary>
        /// Build the next level's material cost as a display list (item no + amount + icon) for the
        /// button's cost row, from the folded needs (<see cref="FoldLevelUpNeeds"/> — duplicates summed,
        /// a missing amount = 1). Empty at max level or when the row carries no materials. The View
        /// renders each as a plain icon + count and calls <see cref="IsMaterialShort"/> per item for
        /// the red-when-short cue.
        /// </summary>
        public List<StorageMaterialVm> BuildLevelUpMaterials()
        {
            var list = new List<StorageMaterialVm>();
            foreach ((int itemNo, int amount) in FoldLevelUpNeeds())
            {
                CmsItemRow itemRow = cms?.GetItem(new ItemNo(itemNo));
                list.Add(new StorageMaterialVm(itemNo, amount, itemRow?.Image));
            }
            return list;
        }

        /// <summary>
        /// True when the player cannot cover <paramref name="amount"/> of item
        /// <paramref name="itemNo"/> from the COMBINED homestead pool — warehouse stock PLUS the
        /// docked first fleet's 선창 cargo — the display-only affordability cue for one cost slot.
        /// This mirrors the authority: the go server / LocalFacilityBackend level-up draws materials
        /// itemstore-first then falls back to the fleet hold when docked at home
        /// (ConsumeWithCargoFallback), so the client must count the same pool via
        /// <see cref="HomesteadCargoAvailability.CombinedOwned"/> (the shared judgment the production
        /// popup / build catalog also use). A 0 item/amount is never "short".
        /// </summary>
        public bool IsMaterialShort(int itemNo, int amount)
        {
            if (itemNo == 0 || amount <= 0)
            {
                return false;
            }
            return HomesteadCargoAvailability.CombinedOwned(
                itemStore, fleetStore, cms, new ItemNo(itemNo)) < amount;
        }

        /// <summary>
        /// True when ANY of the next level's folded material needs is short (drives the press-time
        /// guard). Uses <see cref="FoldLevelUpNeeds"/> so a duplicate item_no is judged against its
        /// SUMMED requirement — matching the backend, not each raw slot independently.
        /// </summary>
        public bool IsAnyMaterialShort
        {
            get
            {
                foreach ((int itemNo, int amount) in FoldLevelUpNeeds())
                {
                    if (IsMaterialShort(itemNo, amount))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>
        /// Client-guard pre-flight for the 창고 레벨업 button: the ConstraintMessage key to toast when
        /// the user-level gate blocks the upgrade, or null when the level is met. Mirrors
        /// ProductionPopupViewModel.GetChangeProductionBlockKey (which likewise returns only its
        /// ConstraintMessage-backed cases). The material-short case is NOT here — it maps to
        /// CommonUI's Loc_NotEnoughItem, which the View toasts separately via
        /// <see cref="IsAnyMaterialShort"/> (exactly as ProductionPopupView does). Max level never
        /// reaches here (the button is disabled).
        /// </summary>
        public string GetLevelUpBlockKey()
        {
            return IsLevelLocked ? StorageLevelLockedBlockKey : null;
        }

        /// <summary>
        /// Upgrade the placed storage facility to its next level via the facility port. A no-op when
        /// no storage is placed. On success the FacilityLevelUpStorage L2C event advances
        /// FacilityStore.PlacedStorageLevel → FacilityUpdated → <see cref="StorageLevelChanged"/>, so
        /// the View refreshes the capacity + rebuilds the button for the new next level. Errors are
        /// toasted by the framework error path; the View applies no optimistic UI.
        /// </summary>
        public async UniTask LevelUpStorageAsync()
        {
            FacilityId? id = facilityStore.PlacedStorageFacilityId;
            if (!id.HasValue)
            {
                return;
            }
            await facilityBackend.LevelUpStorageAsync(id.Value);
        }

        // The player's current level, mirroring GoverPopupViewModel: derived from the cumulative
        // total Exp held (the Exp item's amount) via the CMS UserLevel thresholds.
        private int CurrentUserLevel => CmsEx.UserLevelFromExp(ExpItemAmount());

        // The player's cumulative total Exp = the amount of the Exp item held (0 when no Exp item
        // is defined). Client mirror of the go server's total-Exp read (CmsEx.ExpItemNo guard).
        private long ExpItemAmount()
        {
            int expNo = CmsEx.ExpItemNo;
            if (expNo == 0)
            {
                return 0;
            }
            return itemStore.GetItemAmount(new ItemNo(expNo));
        }

        /// <summary>
        /// One next-level material cost slot for the 창고 레벨업 button: the item's CMS no + required
        /// amount + icon address. Built by <see cref="BuildLevelUpMaterials"/>; the View renders each
        /// as a plain icon + count (count = <see cref="Amount"/>) and reddens the count via
        /// <see cref="IsMaterialShort"/>.
        /// </summary>
        public readonly struct StorageMaterialVm
        {
            public int ItemNo { get; }
            public int Amount { get; }
            public string IconAddress { get; }

            public StorageMaterialVm(int itemNo, int amount, string iconAddress)
            {
                ItemNo = itemNo;
                Amount = amount;
                IconAddress = iconAddress;
            }
        }

        // ── Cargo move (창고 ↔ 선창) ──────────────────────────────────────────────────

        /// <summary>
        /// Largest count of <paramref name="itemNo"/> that can be LOADED (창고 → 선창) right
        /// now: limited by how much of that goods the warehouse holds AND the remaining hold
        /// room before the per-fleet cargo capacity. Clamped at 0 so a full hold / empty stock
        /// reads as "nothing to move". The server re-validates, so this is only a UX clamp
        /// (it keeps the quantity prompt's range valid and avoids a doomed request).
        /// </summary>
        public int MaxLoad(ItemNo itemNo)
        {
            long inStore = itemStore.GetItemAmount(itemNo);
            long roomLeft = ShipHoldCapacityMax - CargoUsed();
            // Both operands are bounded (roomLeft <= the fleet's capacity; inStore is a stack
            // amount), so the min fits an int — clamp only the negative (full-hold) case to 0.
            long max = Math.Min(inStore, roomLeft);
            return max < 0 ? 0 : (int)max;
        }

        /// <summary>
        /// Largest count of <paramref name="itemNo"/> that can be UNLOADED (선창 → 창고) right
        /// now: limited by the amount carried in that cargo slot AND the warehouse's remaining
        /// capacity (so an unload cannot overflow settlement storage). Clamped at 0. When no
        /// storage is placed (capacity max == 0) the remaining room is treated as the carried
        /// amount, leaving the server as the authority for that edge (matches the display which
        /// shows "/ 0").
        /// </summary>
        public int MaxUnload(ItemNo itemNo)
        {
            long inCargo = CargoSlotAmount(itemNo);
            long capMax = WarehouseCapacityMax();
            // With a storage facility placed, the warehouse free room caps the unload; with no
            // storage (capMax == 0) we don't pre-clamp on a meaningless 0 — let the cargo slot
            // amount drive the prompt and the server reject any true overflow.
            if (capMax > 0)
            {
                long roomLeft = capMax - itemStore.GoodsAmountSum;
                long clamped = Math.Min(inCargo, roomLeft);
                return clamped < 0 ? 0 : (int)clamped;
            }
            // inCargo is bounded by the fleet's cargo capacity (the hold can hold at most that), fits an int.
            return inCargo < 0 ? 0 : (int)inCargo;
        }

        // Amount of `itemNo` carried in the first fleet's hold (0 when absent). Used by
        // MaxUnload and to validate an unload target.
        private long CargoSlotAmount(ItemNo itemNo)
        {
            FS1.Network.Fleet first = fleetStore.FirstFleet;
            if (first?.Cargos == null)
            {
                return 0;
            }
            foreach (FleetCargo cargo in first.Cargos)
            {
                if (cargo.ItemNo.Equals(itemNo))
                {
                    return cargo.Amount;
                }
            }
            return 0;
        }

        /// <summary>
        /// Load (창고 → 선창) <paramref name="count"/> of <paramref name="itemNo"/> into the
        /// first fleet's hold. Resolves the fleet idx from <see cref="FleetStore.FirstFleetIdx"/>
        /// (the canonical single-fleet index) and calls the backend; <paramref name="onSuccess"/>
        /// fires AFTER the store caches have ingested the response (ItemDiff → ItemStore,
        /// updated Fleet → FleetStore), so the View can rebuild both grids from current state.
        /// Errors are toasted by the framework error path — the View applies no optimistic UI.
        /// </summary>
        public UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            ItemNo itemNo, int count, Action<ItemLoadCargo> onSuccess = null)
        {
            return cargoBackend.LoadCargoAsync(
                new DefaultFleetNo(FleetStore.FirstFleetIdx), itemNo, count, onSuccess);
        }

        /// <summary>
        /// Unload (선창 → 창고) <paramref name="count"/> of <paramref name="itemNo"/> from the
        /// first fleet's hold back into the warehouse. Same fleet-idx resolution + onSuccess
        /// ordering contract as <see cref="LoadCargoAsync"/>.
        /// </summary>
        public UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            ItemNo itemNo, int count, Action<ItemUnloadCargo> onSuccess = null)
        {
            return cargoBackend.UnloadCargoAsync(
                new DefaultFleetNo(FleetStore.FirstFleetIdx), itemNo, count, onSuccess);
        }

        /// <summary>
        /// Unload the ENTIRE hold (모두 하역) back into the warehouse in one atomic batch.
        /// An already-empty hold is a no-op success. Mirrors the single-call precedent of
        /// ProductionPopupView's collect-all wiring.
        /// </summary>
        public UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            Action<ItemUnloadAllCargo> onSuccess = null)
        {
            return cargoBackend.UnloadAllCargoAsync(
                new DefaultFleetNo(FleetStore.FirstFleetIdx), onSuccess);
        }

        /// <summary>
        /// True ONLY when the first fleet is moored at the homestead port (정착지, port 1) — i.e.
        /// stationary AND within the port's dock radius. This is the sole condition under which
        /// the popup shows the ship hold (선창) panel: transferring cargo requires the fleet to be
        /// physically docked at home, so the panel stays hidden while the fleet is sailing
        /// (including sailing home) and during the brief arrive-ACK window — by design. Uses the
        /// shared <see cref="FleetDockStatus.IsDockedAtPort"/> judgment, shared with the homestead
        /// dock-ship visual and the Ocean 귀항 gate. With no fleet or homestead port row loaded
        /// this reads as "not home" (warehouse-only), the correct default before fleet/CMS data
        /// is present.
        /// </summary>
        public bool IsFirstFleetAtHomestead()
        {
            // Delegate to the shared homestead-docking judgment so there is ONE definition of
            // "first fleet moored at home" across the warehouse popup and the material/cost red
            // checks (production popup, build catalog) — see HomesteadCargoAvailability.
            return HomesteadCargoAvailability.IsFirstFleetAtHomestead(fleetStore, cms);
        }

        /// <summary>
        /// Build the full merged entry list (items + facilities). 전체 shows all of
        /// these; a category tab filters by <see cref="StorageEntryVm.Category"/>. Items
        /// whose CMS row is missing are skipped defensively.
        /// </summary>
        public List<StorageEntryVm> BuildEntries()
        {
            var entries = new List<StorageEntryVm>();

            foreach (Item item in itemStore.Items)
            {
                CmsItemRow row = cms.GetItem(item.No);
                if (row == null)
                {
                    continue;
                }
                // A 0-amount stack must not show in 창고. The server leaves a 0-amount items row
                // after its whole stock is loaded into cargo (parity with saveItemsBatch DecStack —
                // see the cargo review), so the store can hold an amount-0 entry; hide it.
                if (item.Amount.Value <= 0)
                {
                    continue;
                }
                entries.Add(new StorageEntryVm(
                    category: row.InventoryCategory,
                    itemNo: item.No,
                    iconAddress: row.Image,
                    name: row.Name,
                    grade: row.ItemGrade,
                    quantity: item.Amount.Value,
                    enhanceLevel: item.Lv,
                    isFacility: false,
                    typeText: CategoryLabel(row.InventoryCategory),
                    description: ResolveItemDescription(row)));
            }

            // Group owned facilities by FacilityNo so each kind is one tile with a count
            // (like the build-catalog storage tab), rather than many "1" tiles. ONLY unplaced
            // (Inventory-state) facilities are warehouse stock — a Placed facility lives on the
            // homestead map, not in 창고, so it must not appear here. Mirrors the on-map test in
            // FacilityStore.PlacedStorageLevel (State >= Placed = on-map).
            var facilityCounts = new Dictionary<int, int>();
            foreach (Facility facility in facilityStore.Facilities)
            {
                if (facility.State >= EFacilityState.Placed)
                {
                    continue;
                }
                int no = (int)facility.No.Value;
                facilityCounts[no] = facilityCounts.TryGetValue(no, out int c) ? c + 1 : 1;
            }
            foreach (KeyValuePair<int, int> kv in facilityCounts)
            {
                if (!CmsEx.FacilityByNo.TryGetValue(kv.Key, out CmsFacilityRow row))
                {
                    continue;
                }
                CmsItemRow itemRow = row.ItemNoRow;
                entries.Add(new StorageEntryVm(
                    category: EInventoryCategory.Facility,
                    itemNo: ItemNo.Invalid,             // facilities are grouped by FacilityNo, not movable cargo
                    iconAddress: itemRow?.Image,
                    name: itemRow?.Name ?? string.Empty,
                    grade: EItemGrade.Common,           // facilities have no grade — neutral border
                    quantity: kv.Value,                  // how many of this facility are owned
                    enhanceLevel: 0,
                    isFacility: true,
                    typeText: CategoryLabel(EInventoryCategory.Facility),
                    description: itemRow != null ? ResolveItemDescription(itemRow) : string.Empty));
            }

            return entries;
        }

        /// <summary>
        /// Build the ship-hold (선창) entry list from the first fleet's cargo manifest
        /// (<see cref="FleetCargo"/> → <see cref="StorageEntryVm"/>). The primary fleet is
        /// read via <see cref="IFleetStore.FirstFleet"/>; a missing fleet or empty cargo
        /// yields an empty grid. Cargo is goods only and carries no enhancement, so
        /// EnhanceLevel is 0 and the quantity is the carried amount. Rows whose CMS item is
        /// missing are skipped defensively (same as <see cref="BuildEntries"/>).
        /// </summary>
        public List<StorageEntryVm> BuildShipHoldEntries()
        {
            var entries = new List<StorageEntryVm>();
            FS1.Network.Fleet first = fleetStore.FirstFleet;
            if (first?.Cargos == null)
            {
                return entries;
            }
            foreach (FleetCargo cargo in first.Cargos)
            {
                CmsItemRow row = cms.GetItem(cargo.ItemNo);
                if (row == null)
                {
                    continue;
                }
                // Defensive: a 0-amount cargo slot must not show in 선창. The go server/localbackend drop
                // a slot at 0 (decrementCargoSlot), so this is belt-and-suspenders against a stray 0.
                if (cargo.Amount <= 0)
                {
                    continue;
                }
                entries.Add(new StorageEntryVm(
                    category: row.InventoryCategory,
                    itemNo: cargo.ItemNo,
                    iconAddress: row.Image,
                    name: row.Name,
                    grade: row.ItemGrade,
                    quantity: cargo.Amount,
                    enhanceLevel: 0,
                    isFacility: false,
                    typeText: CategoryLabel(row.InventoryCategory),
                    description: ResolveItemDescription(row)));
            }
            return entries;
        }

        // Prefer the dedicated tooltip description, falling back to the plain item
        // description, then empty. Both are localized CMS-text accessors.
        private static string ResolveItemDescription(CmsItemRow row)
        {
            if (!string.IsNullOrEmpty(row.TooltipDescriptionTextSource))
            {
                return row.TooltipDescriptionText;
            }
            if (!string.IsNullOrEmpty(row.DescriptionTextSource))
            {
                return row.DescriptionText;
            }
            return string.Empty;
        }
    }

    /// <summary>
    /// One row in the warehouse grid — an owned item or facility, flattened so the grid
    /// and the shared <c>ItemIconView</c> consume a single type. Facility rows carry
    /// <see cref="IsFacility"/> = true, <see cref="Grade"/> = Common, quantity 1, and no
    /// enhancement. Tooltip text fields are pre-localized by the ViewModel so the View
    /// holds no CMS dependency.
    /// </summary>
    public sealed class StorageEntryVm
    {
        public EInventoryCategory Category { get; }
        // The item's CMS No — the load/unload target identifier. ItemNo.Invalid (0) for
        // facility rows (which are grouped by FacilityNo, not a single item) and any row
        // that is not a movable item; the View only drags rows where IsGoods is true.
        public ItemNo ItemNo { get; }
        public string IconAddress { get; }
        public string Name { get; }
        public EItemGrade Grade { get; }
        public long Quantity { get; }
        public int EnhanceLevel { get; }
        public bool IsFacility { get; }
        // True only for goods-category items (Category == Goods, not a facility). The View
        // gates drag-to-move on this flag so only goods cross the warehouse↔ship-hold
        // boundary — facilities and other item categories are not movable cargo.
        public bool IsGoods { get; }
        public string TypeText { get; }
        public string Description { get; }

        public StorageEntryVm(
            EInventoryCategory category, ItemNo itemNo, string iconAddress, string name,
            EItemGrade grade, long quantity, int enhanceLevel, bool isFacility,
            string typeText, string description)
        {
            Category = category;
            ItemNo = itemNo;
            IconAddress = iconAddress;
            Name = name;
            Grade = grade;
            Quantity = quantity;
            EnhanceLevel = enhanceLevel;
            IsFacility = isFacility;
            IsGoods = !isFacility && category == EInventoryCategory.Goods;
            TypeText = typeText;
            Description = description;
        }
    }
}
