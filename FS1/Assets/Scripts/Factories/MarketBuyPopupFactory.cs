using FS1.ViewModels.Port;
using FS1.Views.Port;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated MarketBuyPopupView prefab. MarketPopupView requests
    /// <see cref="Open"/> with the row the user pressed 구매 on and never touches the
    /// Container / prefab directly. The view is cached and reused across calls (marked
    /// DontDestroyOnLoad so the singleton factory's cached instance survives scene swaps).
    ///
    /// Mirrors <see cref="ProductionPopupFactory"/> / <see cref="PortPopupFactory"/>: inject
    /// <see cref="IObjectResolver"/> + the registered prefab instance, lazily
    /// <c>resolver.Instantiate</c> on first open. The per-open ViewModel is created inside the
    /// View (via the injected <see cref="MarketBuyPopupViewModelFactory"/>), so this factory
    /// only forwards the goods row.
    /// </summary>
    public sealed class MarketBuyPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly MarketBuyPopupView prefab;
        private MarketBuyPopupView cachedView;

        public MarketBuyPopupFactory(IObjectResolver resolver, MarketBuyPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open(MarketGoodsRow goods)
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup(goods);
        }
    }
}
