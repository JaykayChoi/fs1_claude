using FS1.Views.Port;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Shared factory for the global item-quantity popup (<see cref="ItemQuantityPopupView"/>).
    /// Inject it anywhere — the market call site and the storage call site both use it — and call
    /// <see cref="Open"/> with an <see cref="ItemQuantityPopupParams"/> snapshot describing the
    /// sections, max, display data, button labels, and the <c>OnConfirm</c> callback.
    /// </summary>
    /// <remarks>
    /// Registered as a VContainer singleton (ungated, so it works in every build and scene). The
    /// single popup instance is lazily created on first open via
    /// <see cref="IObjectResolver.Instantiate"/> (so VContainer injects <c>PopupManager</c> and the
    /// icon service), marked <c>DontDestroyOnLoad</c> so it survives scene transitions, and hidden
    /// until first opened. Same proven pattern as <see cref="ConfirmPopupFactory"/> — the popup is
    /// VM-less and callback-driven, so this factory only forwards the snapshot.
    /// </remarks>
    public sealed class ItemQuantityPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ItemQuantityPopupView prefab;

        private ItemQuantityPopupView cached;

        public ItemQuantityPopupFactory(IObjectResolver resolver, ItemQuantityPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        /// <summary>
        /// Opens the item-quantity popup for the given snapshot. The popup self-computes the
        /// payment total and confirm gating from <paramref name="p"/>; <c>p.OnConfirm</c> fires
        /// with the chosen quantity on confirm (the popup closes itself first).
        /// </summary>
        public void Open(ItemQuantityPopupParams p)
        {
            EnsureInstance();
            cached.OpenPopup(p);
        }

        private void EnsureInstance()
        {
            if (cached == null)
            {
                // Instantiate via the resolver so PopupViewBase.InjectPopupManager (and the
                // [Inject] Construct icon service) run on the new instance.
                cached = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cached.gameObject);

                // The prefab's UXML root defaults to visible; hide it until the first Open so its
                // empty card never flashes on screen.
                cached.HideUntilOpened();
            }
        }
    }
}
