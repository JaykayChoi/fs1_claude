using FS1.Core.Base;

namespace FS1.ViewModels.Port
{
    // Trade HUD is currently a static layout reproducing market.html — no
    // dynamic data flows through the ViewModel yet. The class exists so the
    // View can be wired through the standard View → ViewModel layering
    // (CLIENT_RULE §3) without skipping a layer, even though the body is
    // empty for now.
    //
    // When real BUY/SELL data, search, and category filtering land, add
    // ReactiveProperty fields here driven by Stores (ItemStore + a future
    // TradePriceStore) and Application Services rather than re-introducing a
    // View↔Store shortcut.
    public sealed class MarketHudViewModel : ViewModelBase
    {
        public MarketHudViewModel()
        {
        }
    }
}
