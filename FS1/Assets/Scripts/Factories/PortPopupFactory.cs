using System;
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
    /// requests Open(port, eta, mode, getCurrentFleetPos) and never touches
    /// Container/prefab directly. The view is cached and reused across calls.
    /// Close() is exposed so the owning scene can force-close the popup on
    /// teardown — without it, a cached popup whose VM closed over the dying
    /// OceanSceneManager would survive the scene transition with a stale
    /// reference.
    /// </summary>
    public sealed class PortPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly PortPopupView prefab;
        private PortPopupView cachedView;
        // Tracks whether the popup is currently open. PopupViewBase.RequestClose
        // only toggles `root.style.display`; the GameObject itself stays
        // active, so we cannot infer open-state from `activeInHierarchy`.
        private bool isOpen;

        public PortPopupFactory(IObjectResolver resolver, PortPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            Func<Vector2> getCurrentFleetPos)
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
                // Subscribe once. The view fires Closed for every close path
                // (button, backdrop, back, factory.Close) so isOpen stays in
                // sync without polling.
                cachedView.Closed += HandleClosed;
            }
            cachedView.OpenPopup(port, etaSeconds, mode, getCurrentFleetPos);
            isOpen = true;
        }

        /// <summary>
        /// Closes the popup if it is currently open. Safe to call repeatedly;
        /// subsequent calls are no-ops. Triggers PortPopupView.OnPopupClosed,
        /// which disposes the ViewModel and releases its captured closure.
        /// </summary>
        public void Close()
        {
            if (!isOpen)
            {
                return;
            }
            // isOpen is cleared by HandleClosed when RequestClose dispatches
            // OnPopupClosed → Closed event. We don't pre-clear it here, so a
            // re-entrant Close() during dispatch correctly no-ops on the
            // second pass.
            if (cachedView != null)
            {
                cachedView.RequestClose();
            }
            else
            {
                isOpen = false;
            }
        }

        private void HandleClosed()
        {
            isOpen = false;
        }
    }
}
