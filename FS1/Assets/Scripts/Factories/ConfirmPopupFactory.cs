using System;
using Cysharp.Threading.Tasks;
using FS1.Views.Login;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Shared factory for the general two-button confirmation popup
    /// (<see cref="ConfirmPopupView"/>). Inject it anywhere — Login, Homestead, or
    /// Ocean — and call <see cref="Open"/> to prompt the player; it takes the
    /// content text, the two button labels, and confirm / cancel callbacks.
    /// </summary>
    /// <remarks>
    /// Registered as a VContainer singleton (ungated, so it works in every build
    /// and scene). The single popup instance is lazily created on first open via
    /// <see cref="IObjectResolver.Instantiate"/> (so VContainer injects
    /// <c>PopupManager</c>), marked <c>DontDestroyOnLoad</c> so it survives scene
    /// transitions, and hidden until first opened. Cross-scene reach follows the
    /// same proven pattern as <see cref="SaveListPopupFactory"/>.
    /// </remarks>
    public sealed class ConfirmPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ConfirmPopupView prefab;

        private ConfirmPopupView cached;

        public ConfirmPopupFactory(IObjectResolver resolver, ConfirmPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        /// <summary>
        /// Opens the confirm popup. <paramref name="onConfirm"/> fires on confirm;
        /// <paramref name="onCancel"/> fires on cancel, backdrop click, or back/ESC.
        /// Both callbacks are optional.
        /// </summary>
        /// <remarks>
        /// This is the ergonomic callback surface; the view itself is await-based
        /// (<see cref="ConfirmPopupView.OpenAsync"/> → <c>UniTask&lt;bool&gt;</c>).
        /// The bridge below adapts that single result bit to the two callbacks. It is
        /// fire-and-forget (<c>UniTaskVoid</c>) because callers don't await a confirm
        /// prompt, so: (1) a re-open/destroy cancellation is swallowed (no decision →
        /// no callback), and (2) the callback invocation is wrapped in try/catch so a
        /// caller-callback exception is logged rather than lost on the UniTask pump.
        /// </remarks>
        public void Open(
            string contentText,
            Action onConfirm,
            Action onCancel = null,
            string confirmText = null,
            string cancelText = null)
        {
            EnsureInstance();
            BridgeAsync().Forget();

            async UniTaskVoid BridgeAsync()
            {
                bool confirmed;
                try
                {
                    confirmed = await cached.OpenAsync(contentText, confirmText, cancelText);
                }
                catch (OperationCanceledException)
                {
                    // Superseded by a re-open, or popup destroyed while pending — no
                    // decision was made, so fire neither callback.
                    return;
                }

                try
                {
                    if (confirmed)
                    {
                        onConfirm?.Invoke();
                    }
                    else
                    {
                        onCancel?.Invoke();
                    }
                }
                catch (Exception e)
                {
                    // No one awaits this UniTaskVoid, so an uncaught callback
                    // exception would be lost — log it instead.
                    Debug.LogException(e);
                }
            }
        }

        /// <summary>
        /// Shows a single-button acknowledge notice (cancel button hidden) and
        /// returns a task that resolves when the player dismisses it. The
        /// <paramref name="heading"/> is shown in the gold tag slot. The view's bool
        /// result (always meaningless here) is discarded.
        /// </summary>
        public async UniTask OpenAcknowledge(
            string heading, string message, string buttonText = "OK")
        {
            EnsureInstance();
            await cached.OpenAcknowledgeAsync(heading, message, buttonText);
        }

        private void EnsureInstance()
        {
            if (cached == null)
            {
                // Instantiate via the resolver so PopupViewBase.InjectPopupManager
                // (and any other [Inject] methods) run on the new instance.
                cached = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cached.gameObject);

                // The prefab's UXML root defaults to visible; hide it until the
                // first Open so its empty card never flashes on screen.
                cached.HideUntilOpened();
            }
        }
    }
}
