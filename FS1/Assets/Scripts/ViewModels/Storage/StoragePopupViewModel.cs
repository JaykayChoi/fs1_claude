using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Network;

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
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly IFleetStore fleetStore;
        private readonly ICmsProvider cms;

        // The category tabs after the 전체(All) sentinel: every EInventoryCategory
        // except None(0) and Max — i.e. Facility, Goods, Item — in declaration order.
        // Built once; the enum is CMS-generated and immutable at runtime.
        private readonly List<EInventoryCategory> tabCategories;

        public StoragePopupViewModel(
            IItemStore itemStore, IFacilityStore facilityStore, IFleetStore fleetStore,
            ICmsProvider cms)
        {
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.fleetStore = fleetStore;
            this.cms = cms;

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
            long used = itemStore.GoodsAmountSum;
            long max = 0;
            int? level = facilityStore.PlacedStorageLevel;
            if (level.HasValue)
            {
                CmsStorageLevelRow row = cms?.GetStorageLevel(level.Value);
                if (row != null)
                {
                    max = row.Capacity;
                }
            }
            return $"{used} / {max}";
        }

        /// <summary>
        /// Ship hold (선창) capacity as "used / max": used = the sum of the first fleet's
        /// cargo amounts (<see cref="FleetCargo.Amount"/>), max = the shared cargo cap
        /// (the FLEET_CARGO_MAX placeholder, kept in one place on
        /// <see cref="FS1.ViewModels.Port.MarketBuyPopupViewModel.CargoCap"/> until real
        /// per-ship capacity lands). No fleet / empty cargo reads as "0 / max".
        /// </summary>
        public string ShipHoldCapacityText()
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
            return $"{used} / {FS1.ViewModels.Port.MarketBuyPopupViewModel.CargoCap}";
        }

        /// <summary>
        /// True when the first fleet's RESTING position is the homestead port (정착지, port 1)
        /// — the condition under which the popup also shows the ship hold (선창) panel.
        /// Computed from the squared tile distance of the fleet's resting position
        /// (TargetPosX/Y, NOT the frozen leg-start PosX/Y) to the homestead port, matching
        /// OceanRedDotTracker's restingPos convention. The first fleet is matched by No
        /// (<see cref="IFleetStore.FirstFleet"/>); with no fleet or homestead port row
        /// loaded this reads as "not home" (warehouse-only), the correct default before
        /// fleet/CMS data is present.
        /// </summary>
        public bool IsFirstFleetAtHomestead()
        {
            Fleet first = fleetStore.FirstFleet;
            if (first == null)
            {
                return false;
            }
            CmsPortRow homePort = cms?.GetPort(OceanConstants.HomesteadPortNo);
            if (homePort == null)
            {
                return false;
            }

            // Use the RESTING position (TargetPosX/Y), NOT PosX/Y. PosX/Y is the frozen
            // leg-START — it stays at the departure point until the server's /fleet/arrive
            // ACK lands — so a fleet that has sailed/clock-arrived home still reports its
            // OLD (away) PosX/Y while TargetPosX/Y already equals the homestead. A
            // stationary fleet has Pos == Target, so this is identical at rest and also
            // correct in-transit. Mirrors OceanRedDotTracker's restingPos convention.
            int dx = first.TargetPosX - homePort.PosX;
            int dy = first.TargetPosY - homePort.PosY;
            return dx * dx + dy * dy <= OceanConstants.HomeRadiusSqTiles;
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
                entries.Add(new StorageEntryVm(
                    category: row.InventoryCategory,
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
            // (like the build-catalog storage tab), rather than many "1" tiles.
            var facilityCounts = new Dictionary<int, int>();
            foreach (Facility facility in facilityStore.Facilities)
            {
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
                entries.Add(new StorageEntryVm(
                    category: row.InventoryCategory,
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
        public string IconAddress { get; }
        public string Name { get; }
        public EItemGrade Grade { get; }
        public long Quantity { get; }
        public int EnhanceLevel { get; }
        public bool IsFacility { get; }
        public string TypeText { get; }
        public string Description { get; }

        public StorageEntryVm(
            EInventoryCategory category, string iconAddress, string name, EItemGrade grade,
            long quantity, int enhanceLevel, bool isFacility, string typeText, string description)
        {
            Category = category;
            IconAddress = iconAddress;
            Name = name;
            Grade = grade;
            Quantity = quantity;
            EnhanceLevel = enhanceLevel;
            IsFacility = isFacility;
            TypeText = typeText;
            Description = description;
        }
    }
}
