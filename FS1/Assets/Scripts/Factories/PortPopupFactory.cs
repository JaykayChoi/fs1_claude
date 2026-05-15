using FS1.Cms;
using FS1.ViewModels.Ocean;
using FS1.Views.Ocean;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated PortPopupView prefab. OceanSceneManager
    /// requests Open(port, eta, mode, fleetPos) and never touches Container/prefab
    /// directly. The view is cached and reused across calls.
    /// </summary>
    public sealed class PortPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly PortPopupView prefab;
        private PortPopupView cachedView;

        public PortPopupFactory(IObjectResolver resolver, PortPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode, Vector2 fleetPos)
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup(port, etaSeconds, mode, fleetPos);
        }
    }
}
