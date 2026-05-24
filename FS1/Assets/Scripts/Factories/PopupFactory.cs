using FS1.Core.Popup;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Generic popup factory for PopupViewBase subclasses that don't
    /// need per-open context arguments. Lazily instantiates the prefab,
    /// caches it with DontDestroyOnLoad, and calls OpenPopup() on
    /// subsequent opens. For popups that need Open(arg), use a
    /// dedicated factory class instead.
    /// </summary>
    public sealed class PopupFactory<TView> where TView : PopupViewBase
    {
        private readonly IObjectResolver resolver;
        private readonly TView prefab;
        private TView cachedView;

        public PopupFactory(IObjectResolver resolver, TView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open()
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup();
        }
    }
}
