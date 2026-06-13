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
        /// Ship hold (선창) capacity. The cargo backend does not exist yet, so this is a
        /// fixed "0 / 0" placeholder until move/cargo APIs land.
        /// </summary>
        public string ShipHoldCapacityText()
        {
            return "0 / 0";
        }

        /// <summary>
        /// True when the first fleet is docked at the homestead port (정착지, port 1) — the
        /// condition under which the popup also shows the ship hold (선창) panel. Computed
        /// from the fleet's squared tile distance to the homestead port, matching
        /// HomesteadShipArrivalBinder's arrival test. The client is single-fleet
        /// (<see cref="FleetStore.FirstFleetIdx"/>), so the first listed fleet is the one
        /// tested; with no fleet or homestead port row loaded this reads as "not home"
        /// (warehouse-only), the correct default before fleet/CMS data is present.
        /// </summary>
        public bool IsFirstFleetAtHomestead()
        {
            if (fleetStore.Fleets.Count == 0)
            {
                return false;
            }
            CmsPortRow homePort = cms?.GetPort(OceanConstants.HomesteadPortNo);
            if (homePort == null)
            {
                return false;
            }

            Fleet first = fleetStore.Fleets[0];
            int dx = first.PosX - homePort.PosX;
            int dy = first.PosY - homePort.PosY;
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
