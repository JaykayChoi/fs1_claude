using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;

namespace FS1.ViewModels.Common
{
    public sealed class TopBarViewModel : ViewModelBase
    {
        private readonly IItemStore itemStore;

        public ReactiveProperty<string> Gold { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> GemCount { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> Labor { get; } = new ReactiveProperty<string>("0/0");

        public TopBarViewModel(IItemStore itemStore)
        {
            this.itemStore = itemStore;
            itemStore.ItemsChanged += OnItemsChanged;
            RefreshGold();
        }

        private void OnItemsChanged()
        {
            RefreshGold();
        }

        private void RefreshGold()
        {
            long amount = itemStore.GetItemAmount(ItemNoGold.Value);
            // ToString("N0") gives a thousand-separator format ("1,234").
            Gold.Value = amount.ToString("N0");
        }

        public override void Dispose()
        {
            if (itemStore != null)
            {
                itemStore.ItemsChanged -= OnItemsChanged;
            }
            Gold.Dispose();
            GemCount.Dispose();
            Labor.Dispose();
            base.Dispose();
        }
    }
}
