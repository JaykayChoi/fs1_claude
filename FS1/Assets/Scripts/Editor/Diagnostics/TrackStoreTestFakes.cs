using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.L2C;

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
        public FacilityId? PlacedStorageFacilityId => null;
        public int CountByNo(FacilityNo no)
        {
            int count = 0;
            foreach (Facility f in facilities)
            {
                if (f.No.Value == no.Value)
                {
                    count++;
                }
            }
            return count;
        }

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

    // Settable fleet list. Tests can populate Fleets and set FirstFleet directly before firing
    // FleetCargoChanged to exercise Production/ArrivePort/HasCargo current-state branches.
    internal sealed class FakeFleetStore : IFleetStore
    {
        private readonly List<Fleet> fleets = new List<Fleet>();

        public IReadOnlyList<Fleet> Fleets => fleets;

        // Settable primary fleet for ArrivePort tests (TrackStore reads fleetStore.FirstFleet).
        public Fleet FirstFleet { get; set; }

        public IReadOnlyList<Ship> Ships { get; } = new List<Ship>();
        public FS1.Network.Shipyard Shipyard => null;

        public event Action Loaded { add { } remove { } }
        public event Action FleetTargetUpdated { add { } remove { } }
        public event Action<FleetWaypoints> FleetPathReceived { add { } remove { } }
        public event Action ShipUpdated { add { } remove { } }
        public event Action ShipyardChanged { add { } remove { } }
        public event Action FleetCargoChanged;

        public void SetFleets(IEnumerable<Fleet> items)
        {
            fleets.Clear();
            fleets.AddRange(items);
        }

        public void RaiseFleetCargoChanged()
        {
            FleetCargoChanged?.Invoke();
        }

        public void Clear()
        {
            fleets.Clear();
            FirstFleet = null;
        }
    }

    // Settable crew list. Tests can populate Crews to exercise the HasItem/crew-type branch in
    // GetNonAccumulatingValue (TrackStore reads crewStore.Crews on demand — no subscription).
    internal sealed class FakeCrewStore : ICrewStore
    {
        private readonly List<Crew> crews = new List<Crew>();

        public IReadOnlyList<Crew> Crews => crews;

        public event Action Loaded { add { } remove { } }
        public event Action PortInnUpdated { add { } remove { } }

        public void SetCrews(IEnumerable<Crew> items)
        {
            crews.Clear();
            crews.AddRange(items);
        }

        // TrackStore (the only consumer here) never reads the per-port inn cache, so the fake
        // holds none.
        public bool TryGetPortInn(FS1.Cms.PortNo port, out FS1.Models.PortInn inn)
        {
            inn = null;
            return false;
        }

        public void Clear() => crews.Clear();
    }

    // Settable homestead expansion count. RaiseHomesteadExpansionCountChanged simulates the
    // IAccountStore.HomesteadExpansionCountChanged tick the real AccountStore fires when the
    // L2C.ExpandTile response advances the count, which TrackStore listens to for ExpandTile
    // current-state recompute. Only the count + its event matter to TrackStore; the other
    // IAccountStore members are unused here and return defaults.
    internal sealed class FakeAccountStore : IAccountStore
    {
        public Login LoginData => null;
        public bool IsLoggedIn => false;
        public AccountId AccountId => default;
        public UserId UserId => default;
        public string Nickname => "";
        public int HomesteadExpansionCount { get; private set; }
        public bool IsPrologueSeen => false;

        public event Action HomesteadExpansionCountChanged;

        public void SetHomesteadExpansionCount(int count)
        {
            HomesteadExpansionCount = count;
        }

        public void RaiseHomesteadExpansionCountChanged()
        {
            HomesteadExpansionCountChanged?.Invoke();
        }

        public void ClearLoginData()
        {
            HomesteadExpansionCount = 0;
        }
    }

    // Minimal ICmsProvider that only serves MainQuest rows the test registers. It subclasses the
    // generated CmsProviderStub, whose every accessor throws by default, and overrides ONLY
    // GetMainQuest (the sole member the TrackStore aggregator calls). SetMainQuest lets a test
    // install a row of a chosen TrackingType / condition so current-state derivation is
    // deterministic without depending on the shipped MainQuest.csv contents. Because the stub base
    // is regenerated with ICmsProvider, adding a CMS table never forces an edit here.
    internal sealed class FakeCmsProvider : CmsProviderStub
    {
        private readonly Dictionary<int, CmsMainQuestRow> mainQuests =
            new Dictionary<int, CmsMainQuestRow>();
        private readonly Dictionary<int, CmsItemRow> items =
            new Dictionary<int, CmsItemRow>();
        private readonly Dictionary<int, CmsPortRow> ports =
            new Dictionary<int, CmsPortRow>();

        public void SetMainQuest(CmsMainQuestRow row)
        {
            mainQuests[row.No] = row;
        }

        public override CmsMainQuestRow GetMainQuest(MainQuestNo id)
        {
            return mainQuests.TryGetValue(id.Value, out CmsMainQuestRow row) ? row : null;
        }

        public override CmsMainQuestRow GetMainQuest(int id)
        {
            return mainQuests.TryGetValue(id, out CmsMainQuestRow row) ? row : null;
        }

        // The enhanced HasItem case calls cms.GetItem(cond1) to classify the item's ItemType
        // (Facility/Crew route out of inventory; everything else falls through to the inventory
        // amount). The base CmsProviderStub throws for every accessor, so without these overrides a
        // HasItem-quest aggregator dispatch would NotImplementedException. Default = null (no row),
        // which makes HasItem take the inventory path — matching the original test behavior. A test
        // can SetItem a row to exercise the facility/crew branches deterministically.
        public void SetItem(CmsItemRow row)
        {
            items[row.No] = row;
        }

        public override CmsItemRow GetItem(ItemNo id)
        {
            return items.TryGetValue(id.Value, out CmsItemRow row) ? row : null;
        }

        public override CmsItemRow GetItem(int id)
        {
            return items.TryGetValue(id, out CmsItemRow row) ? row : null;
        }

        // ArrivePort current-state calls cms.GetPort(cond1) to resolve the port's tile coords.
        // Default = null (no row) makes ArrivePort return 0. A test can SetPort to provide a
        // real (No, PosX, PosY) triple so FleetDockStatus.IsDockedAtPort gets the right coords.
        public void SetPort(CmsPortRow row)
        {
            ports[row.No] = row;
        }

        public override CmsPortRow GetPort(PortNo id)
        {
            return ports.TryGetValue(id.Value, out CmsPortRow row) ? row : null;
        }

        public override CmsPortRow GetPort(int id)
        {
            return ports.TryGetValue(id, out CmsPortRow row) ? row : null;
        }
    }
}
