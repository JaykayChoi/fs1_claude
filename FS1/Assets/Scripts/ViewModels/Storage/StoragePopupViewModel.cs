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
        // Shared cargo cap. The server's FLEET_CARGO_MAX placeholder is 100; the load/unload
        // capacity math below clamps against it so the client never sends a request the
        // server would reject for overflow. Mirrors MarketBuyPopupViewModel.CargoCap (kept
        // equal until real per-ship cargo stats land).
        private const int FleetCargoMax = 100;

        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly IFleetStore fleetStore;
        private readonly ICmsProvider cms;
        private readonly ICargoBackend cargoBackend;

        // The category tabs after the 전체(All) sentinel: every EInventoryCategory
        // except None(0) and Max — i.e. Facility, Goods, Item — in declaration order.
        // Built once; the enum is CMS-generated and immutable at runtime.
        private readonly List<EInventoryCategory> tabCategories;

        public StoragePopupViewModel(
            IItemStore itemStore, IFacilityStore facilityStore, IFleetStore fleetStore,
            ICmsProvider cms, ICargoBackend cargoBackend)
        {
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.fleetStore = fleetStore;
            this.cms = cms;
            this.cargoBackend = cargoBackend;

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
        // FLEET_CARGO_MAX cap). A missing fleet / empty cargo reads as 0.
        private long CargoUsed()
        {
            long used = 0;
            Fleet first = fleetStore.FirstFleet;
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
        /// cargo amounts (<see cref="FleetCargo.Amount"/>), max = the shared cargo cap
        /// (the local <c>FleetCargoMax</c> mirror of the go server FLEET_CARGO_MAX placeholder,
        /// until real per-ship capacity lands). No fleet / empty cargo reads as "0 / max".
        /// </summary>
        public string ShipHoldCapacityText()
        {
            return $"{CargoUsed()} / {FleetCargoMax}";
        }

        /// <summary>
        /// Ship hold (선창) capacity as numeric (used, max): used = the sum of the first fleet's
        /// cargo amounts, max = the shared <c>FleetCargoMax</c> cap. The numeric twin of
        /// <see cref="ShipHoldCapacityText"/> — reuses the same <see cref="CargoUsed"/> + cap so
        /// the load-target capacity snapshot for <c>ItemQuantityPopupParams</c> never re-derives
        /// the cap from a literal (it is the single source of the 100). <c>used</c> is bounded by
        /// the cap (≤ 100), so the cast to int is safe.
        /// </summary>
        public (int used, int max) ShipHoldCapacity()
        {
            return ((int)CargoUsed(), FleetCargoMax);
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

        // ── Cargo move (창고 ↔ 선창) ──────────────────────────────────────────────────

        /// <summary>
        /// Largest count of <paramref name="itemNo"/> that can be LOADED (창고 → 선창) right
        /// now: limited by how much of that goods the warehouse holds AND the remaining hold
        /// room before the FLEET_CARGO_MAX cap. Clamped at 0 so a full hold / empty stock
        /// reads as "nothing to move". The server re-validates, so this is only a UX clamp
        /// (it keeps the quantity prompt's range valid and avoids a doomed request).
        /// </summary>
        public int MaxLoad(ItemNo itemNo)
        {
            long inStore = itemStore.GetItemAmount(itemNo);
            long roomLeft = FleetCargoMax - CargoUsed();
            // Both operands are bounded (roomLeft <= FleetCargoMax = 100; inStore is a stack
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
            // inCargo is bounded by FleetCargoMax (the hold can hold at most 100), fits an int.
            return inCargo < 0 ? 0 : (int)inCargo;
        }

        // Amount of `itemNo` carried in the first fleet's hold (0 when absent). Used by
        // MaxUnload and to validate an unload target.
        private long CargoSlotAmount(ItemNo itemNo)
        {
            Fleet first = fleetStore.FirstFleet;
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
            Fleet first = fleetStore.FirstFleet;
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
