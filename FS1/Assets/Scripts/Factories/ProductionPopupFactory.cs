using FS1.Cms;
using FS1.Views.Main;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated ProductionPopupView prefab. Callers (e.g.
    /// MainView) request `Open(facilityId)` and never touch Container/prefab
    /// directly. The view is cached and reused across calls.
    /// </summary>
    public sealed class ProductionPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ProductionPopupView prefab;
        private ProductionPopupView cachedView;

        public ProductionPopupFactory(IObjectResolver resolver, ProductionPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open(FacilityId facilityId)
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup(facilityId);
        }
    }
}
