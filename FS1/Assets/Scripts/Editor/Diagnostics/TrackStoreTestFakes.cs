using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Models;
using FS1.Network;

namespace FS1.Editor.Diagnostics
{
    // Controllable test doubles for the TrackStore aggregator tests (RunTrackStoreTests). The
    // real TrackStore now injects IItemStore + IFacilityStore + ICmsProvider to derive
    // current-state quest progress, so its tests need fakes whose values the test can SET and a
    // way to fire the source-store change events (ItemsChanged / FacilityUpdated) the aggregator
    // subscribes to. These never touch the network or real CMS — they are pure in-memory drivers.

    // Settable inventory: GetItemAmount returns the amount mapped for an ItemNo (0 if unset).
    // RaiseItemsChanged simulates the IItemStore.ItemsChanged tick the real ItemStore fires on a
    // mutation batch, which TrackStore listens to for HasItem current-state recompute.
    internal sealed class FakeItemStore : IItemStore
    {
        private readonly Dictionary<int, long> amounts = new Dictionary<int, long>();

        public IReadOnlyList<Item> Items { get; } = new List<Item>();
        public IReadOnlyList<ItemNo> DpTransformedItems { get; } = new List<ItemNo>();
        public long GoodsAmountSum => 0;

        public event Action ItemsChanged;

        public void SetItemAmount(int itemNo, long amount)
        {
            amounts[itemNo] = amount;
        }

        public void RaiseItemsChanged()
        {
            ItemsChanged?.Invoke();
        }

        public long GetItemAmount(ItemNo no)
        {
            return amounts.TryGetValue(no.Value, out long amount) ? amount : 0;
        }

        public bool HasEnoughMaterials(CmsFacilityRow facility) => false;
        public bool HasEnoughMaterials(CmsProductionRow production) => false;
        public void Clear() => amounts.Clear();
    }

    // Settable placed-facility list. RaiseFacilityUpdated simulates the IFacilityStore.
    // FacilityUpdated tick the real FacilityStore fires on a mutation, which TrackStore listens
    // to for PlaceFacility current-state recompute.
    internal sealed class FakeFacilityStore : IFacilityStore
    {
        private readonly List<Facility> facilities = new List<Facility>();

        public IReadOnlyList<Facility> Facilities => facilities;
        public bool IsLoaded => true;
        public int? PlacedStorageLevel => null;

        public event Action Loaded { add { } remove { } }
        public event Action FacilityUpdated;

        public void SetFacilities(IEnumerable<Facility> items)
        {
            facilities.Clear();
            facilities.AddRange(items);
        }

        public void RaiseFacilityUpdated()
        {
            FacilityUpdated?.Invoke();
        }

        public bool IsProducing(Facility facility) => false;
        public void Clear() => facilities.Clear();
    }

    // Minimal ICmsProvider that only serves MainQuest rows the test registers; every other
    // generated accessor throws (the aggregator only calls GetMainQuest). SetMainQuest lets a
    // test install a row of a chosen TrackingType / condition so current-state derivation is
    // deterministic without depending on the shipped MainQuest.csv contents.
    internal sealed class FakeCmsProvider : ICmsProvider
    {
        private readonly Dictionary<int, CmsMainQuestRow> mainQuests =
            new Dictionary<int, CmsMainQuestRow>();

        public void SetMainQuest(CmsMainQuestRow row)
        {
            mainQuests[row.No] = row;
        }

        public CmsMainQuestRow GetMainQuest(MainQuestNo id)
        {
            return mainQuests.TryGetValue(id.Value, out CmsMainQuestRow row) ? row : null;
        }

        public CmsMainQuestRow GetMainQuest(int id)
        {
            return mainQuests.TryGetValue(id, out CmsMainQuestRow row) ? row : null;
        }

        public IEnumerable<CmsMainQuestRow> GetAllMainQuestRows() => mainQuests.Values;
        public bool ContainsMainQuest(MainQuestNo id) => mainQuests.ContainsKey(id.Value);
        public bool ContainsMainQuest(int id) => mainQuests.ContainsKey(id);

            public CmsChatCategoryRow GetChatCategory(ChatCategoryNo id) => throw new System.NotImplementedException();
            public CmsChatCategoryRow GetChatCategory(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsChatCategoryRow> GetAllChatCategoryRows() => throw new System.NotImplementedException();
            public bool ContainsChatCategory(ChatCategoryNo id) => throw new System.NotImplementedException();
            public bool ContainsChatCategory(int id) => throw new System.NotImplementedException();
            public CmsCrewRow GetCrew(CrewNo id) => throw new System.NotImplementedException();
            public CmsCrewRow GetCrew(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsCrewRow> GetAllCrewRows() => throw new System.NotImplementedException();
            public bool ContainsCrew(CrewNo id) => throw new System.NotImplementedException();
            public bool ContainsCrew(int id) => throw new System.NotImplementedException();
            public CmsDefaultFacilityRow GetDefaultFacility(DefaultFacilityNo id) => throw new System.NotImplementedException();
            public CmsDefaultFacilityRow GetDefaultFacility(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDefaultFacilityRow> GetAllDefaultFacilityRows() => throw new System.NotImplementedException();
            public bool ContainsDefaultFacility(DefaultFacilityNo id) => throw new System.NotImplementedException();
            public bool ContainsDefaultFacility(int id) => throw new System.NotImplementedException();
            public CmsDefaultFleetRow GetDefaultFleet(DefaultFleetNo id) => throw new System.NotImplementedException();
            public CmsDefaultFleetRow GetDefaultFleet(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDefaultFleetRow> GetAllDefaultFleetRows() => throw new System.NotImplementedException();
            public bool ContainsDefaultFleet(DefaultFleetNo id) => throw new System.NotImplementedException();
            public bool ContainsDefaultFleet(int id) => throw new System.NotImplementedException();
            public CmsDefaultItemRow GetDefaultItem(DefaultItemNo id) => throw new System.NotImplementedException();
            public CmsDefaultItemRow GetDefaultItem(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDefaultItemRow> GetAllDefaultItemRows() => throw new System.NotImplementedException();
            public bool ContainsDefaultItem(DefaultItemNo id) => throw new System.NotImplementedException();
            public bool ContainsDefaultItem(int id) => throw new System.NotImplementedException();
            public CmsDefaultMailRow GetDefaultMail(DefaultMailNo id) => throw new System.NotImplementedException();
            public CmsDefaultMailRow GetDefaultMail(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDefaultMailRow> GetAllDefaultMailRows() => throw new System.NotImplementedException();
            public bool ContainsDefaultMail(DefaultMailNo id) => throw new System.NotImplementedException();
            public bool ContainsDefaultMail(int id) => throw new System.NotImplementedException();
            public CmsDefaultShipRow GetDefaultShip(DefaultShipNo id) => throw new System.NotImplementedException();
            public CmsDefaultShipRow GetDefaultShip(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDefaultShipRow> GetAllDefaultShipRows() => throw new System.NotImplementedException();
            public bool ContainsDefaultShip(DefaultShipNo id) => throw new System.NotImplementedException();
            public bool ContainsDefaultShip(int id) => throw new System.NotImplementedException();
            public CmsDialogueRow GetDialogue(DialogueNo id) => throw new System.NotImplementedException();
            public CmsDialogueRow GetDialogue(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsDialogueRow> GetAllDialogueRows() => throw new System.NotImplementedException();
            public bool ContainsDialogue(DialogueNo id) => throw new System.NotImplementedException();
            public bool ContainsDialogue(int id) => throw new System.NotImplementedException();
            public CmsEnumTextRow GetEnumText(EnumTextNo id) => throw new System.NotImplementedException();
            public CmsEnumTextRow GetEnumText(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsEnumTextRow> GetAllEnumTextRows() => throw new System.NotImplementedException();
            public bool ContainsEnumText(EnumTextNo id) => throw new System.NotImplementedException();
            public bool ContainsEnumText(int id) => throw new System.NotImplementedException();
            public CmsFacilityRow GetFacility(FacilityNo id) => throw new System.NotImplementedException();
            public CmsFacilityRow GetFacility(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsFacilityRow> GetAllFacilityRows() => throw new System.NotImplementedException();
            public bool ContainsFacility(FacilityNo id) => throw new System.NotImplementedException();
            public bool ContainsFacility(int id) => throw new System.NotImplementedException();
            public CmsGoodsRow GetGoods(GoodsNo id) => throw new System.NotImplementedException();
            public CmsGoodsRow GetGoods(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsGoodsRow> GetAllGoodsRows() => throw new System.NotImplementedException();
            public bool ContainsGoods(GoodsNo id) => throw new System.NotImplementedException();
            public bool ContainsGoods(int id) => throw new System.NotImplementedException();
            public CmsItemRow GetItem(ItemNo id) => throw new System.NotImplementedException();
            public CmsItemRow GetItem(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsItemRow> GetAllItemRows() => throw new System.NotImplementedException();
            public bool ContainsItem(ItemNo id) => throw new System.NotImplementedException();
            public bool ContainsItem(int id) => throw new System.NotImplementedException();
            public CmsItemBoxRow GetItemBox(ItemBoxNo id) => throw new System.NotImplementedException();
            public CmsItemBoxRow GetItemBox(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsItemBoxRow> GetAllItemBoxRows() => throw new System.NotImplementedException();
            public bool ContainsItemBox(ItemBoxNo id) => throw new System.NotImplementedException();
            public bool ContainsItemBox(int id) => throw new System.NotImplementedException();
            public CmsMailRow GetMail(MailNo id) => throw new System.NotImplementedException();
            public CmsMailRow GetMail(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsMailRow> GetAllMailRows() => throw new System.NotImplementedException();
            public bool ContainsMail(MailNo id) => throw new System.NotImplementedException();
            public bool ContainsMail(int id) => throw new System.NotImplementedException();
            public CmsPortRow GetPort(PortNo id) => throw new System.NotImplementedException();
            public CmsPortRow GetPort(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsPortRow> GetAllPortRows() => throw new System.NotImplementedException();
            public bool ContainsPort(PortNo id) => throw new System.NotImplementedException();
            public bool ContainsPort(int id) => throw new System.NotImplementedException();
            public CmsProductionRow GetProduction(ProductionNo id) => throw new System.NotImplementedException();
            public CmsProductionRow GetProduction(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsProductionRow> GetAllProductionRows() => throw new System.NotImplementedException();
            public bool ContainsProduction(ProductionNo id) => throw new System.NotImplementedException();
            public bool ContainsProduction(int id) => throw new System.NotImplementedException();
            public CmsRegionRow GetRegion(RegionNo id) => throw new System.NotImplementedException();
            public CmsRegionRow GetRegion(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsRegionRow> GetAllRegionRows() => throw new System.NotImplementedException();
            public bool ContainsRegion(RegionNo id) => throw new System.NotImplementedException();
            public bool ContainsRegion(int id) => throw new System.NotImplementedException();
            public CmsShipRow GetShip(ShipNo id) => throw new System.NotImplementedException();
            public CmsShipRow GetShip(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsShipRow> GetAllShipRows() => throw new System.NotImplementedException();
            public bool ContainsShip(ShipNo id) => throw new System.NotImplementedException();
            public bool ContainsShip(int id) => throw new System.NotImplementedException();
            public CmsStorageLevelRow GetStorageLevel(StorageLevelNo id) => throw new System.NotImplementedException();
            public CmsStorageLevelRow GetStorageLevel(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsStorageLevelRow> GetAllStorageLevelRows() => throw new System.NotImplementedException();
            public bool ContainsStorageLevel(StorageLevelNo id) => throw new System.NotImplementedException();
            public bool ContainsStorageLevel(int id) => throw new System.NotImplementedException();
            public CmsUserLevelRow GetUserLevel(UserLevelNo id) => throw new System.NotImplementedException();
            public CmsUserLevelRow GetUserLevel(int id) => throw new System.NotImplementedException();
            public IEnumerable<CmsUserLevelRow> GetAllUserLevelRows() => throw new System.NotImplementedException();
            public bool ContainsUserLevel(UserLevelNo id) => throw new System.NotImplementedException();
            public bool ContainsUserLevel(int id) => throw new System.NotImplementedException();
    }
}
