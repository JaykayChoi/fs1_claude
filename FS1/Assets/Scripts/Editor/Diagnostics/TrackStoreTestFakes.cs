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
    }
}
