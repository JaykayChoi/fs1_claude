using FS1.Cms;
using FS1.Core;
using FS1.Core.Base;
using FS1.Models;

namespace FS1.ViewModels.Common
{
    public sealed class TopBarViewModel : ViewModelBase
    {
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;

        public ReactiveProperty<string> Gold { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> GemCount { get; } = new ReactiveProperty<string>("0");

        // Crew count pill ("owned/max"). Display value is still a static
        // placeholder — no store wiring yet; bind CrewStore data when the
        // crew-capacity design lands.
        public ReactiveProperty<string> Crew { get; } = new ReactiveProperty<string>("0/0");

        // Storage capacity "used/total" as plain integers ("30/100"), NOT N0
        // formatted — matches the spec's display examples. used = the sum of all
        // Goods amounts (IItemStore.GoodsAmountSum); total = the placed storage's
        // CmsStorageLevel[level].Capacity, or 0 when no storage is placed ("X/0").
        public ReactiveProperty<string> StorageCapacity { get; } =
            new ReactiveProperty<string>("0/0");

        // True only when used > total (over capacity), so the View can paint the
        // label red ("120/100"). At/under capacity it is false.
        public ReactiveProperty<bool> IsStorageOver { get; } = new ReactiveProperty<bool>(false);

        public TopBarViewModel(IItemStore itemStore, IFacilityStore facilityStore, ICmsProvider cms)
        {
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.cms = cms;
            itemStore.ItemsChanged += OnItemsChanged;
            facilityStore.FacilityUpdated += OnFacilityUpdated;
            facilityStore.Loaded += OnFacilityUpdated;
            RefreshGold();
            RefreshGem();
            RefreshStorageCapacity();
        }

        private void OnItemsChanged()
        {
            RefreshGold();
            RefreshGem();
            // Used capacity (Goods sum) changes whenever items change.
            RefreshStorageCapacity();
        }

        private void OnFacilityUpdated()
        {
            // Storage placement / level change moves the capacity total.
            RefreshStorageCapacity();
        }

        private void RefreshGold()
        {
            long amount = itemStore.GetItemAmount(ItemNoGold.Value);
            // Thousand-separator format ("1,234") via the shared formatter.
            Gold.Value = NumberFormatter.FormatThousands(amount);
        }

        private void RefreshGem()
        {
            // Diamond (CMS Item No 2: 다이아몬드, ItemType Money, Image
            // Item_Diamond) is the gem pill's currency.
            long amount = itemStore.GetItemAmount(ItemNoDiamond.Value);
            // Same thousand-separator format as Gold.
            GemCount.Value = NumberFormatter.FormatThousands(amount);
        }

        private void RefreshStorageCapacity()
        {
            long used = itemStore.GoodsAmountSum;
            long total = 0;
            int? level = facilityStore.PlacedStorageLevel;
            if (level.HasValue)
            {
                CmsStorageLevelRow row = cms?.GetStorageLevel(level.Value);
                if (row != null)
                {
                    total = row.Capacity;
                }
            }
            // Plain integers, no thousand separators — spec examples "30/100".
            StorageCapacity.Value = $"{used}/{total}";
            IsStorageOver.Value = used > total;
        }

        public override void Dispose()
        {
            if (itemStore != null)
            {
                itemStore.ItemsChanged -= OnItemsChanged;
            }
            if (facilityStore != null)
            {
                facilityStore.FacilityUpdated -= OnFacilityUpdated;
                facilityStore.Loaded -= OnFacilityUpdated;
            }
            Gold.Dispose();
            GemCount.Dispose();
            Crew.Dispose();
            StorageCapacity.Dispose();
            IsStorageOver.Dispose();
            base.Dispose();
        }
    }
}
