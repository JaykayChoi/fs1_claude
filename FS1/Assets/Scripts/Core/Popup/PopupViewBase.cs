using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Core.Popup
{
    [RequireComponent(typeof(UIDocument))]
    public abstract class PopupViewBase : MonoBehaviour, IPopupView
    {
        public UIDocument UIDocument { get; private set; }

        protected PopupManager popupManager;
        protected VisualElement root;
        protected VisualElement backdrop;
        protected VisualElement panel;

        private UniTaskCompletionSource<bool> resultSource;
        private bool callbacksRegistered;
        private bool isOpen;
        private int openedOnFrame = -1;

        [Inject]
        public void InjectPopupManager(PopupManager popupManager)
        {
            this.popupManager = popupManager;
        }

        protected virtual void Awake()
        {
            UIDocument = GetComponent<UIDocument>();
        }

        protected virtual void OnEnable()
        {
            CmsLocalization.LocaleChanged += OnLocaleChangedInternal;
        }

        protected virtual void OnDisable()
        {
            CmsLocalization.LocaleChanged -= OnLocaleChangedInternal;
        }

        // A popup destroyed without RequestClose/ForceClose (e.g. its GameObject torn
        // down outside PopupManager) would leave an OpenPopupAsync awaiter pending
        // forever — the completion source only resolves through SetResult. Cancel it
        // here so such callers observe OperationCanceledException instead of hanging.
        // Subclasses that declare OnDestroy MUST override and call base.OnDestroy()
        // (Unity invokes only the most-derived magic method).
        protected virtual void OnDestroy()
        {
            resultSource?.TrySetCanceled();
            resultSource = null;
        }

        /// <summary>
        /// Hides a freshly-instantiated popup that has not been opened yet.
        /// A popup prefab's UXML root defaults to <c>DisplayStyle.Flex</c>, so a
        /// popup that is instantiated (e.g. eagerly cached by a factory) but never
        /// opened would render its empty panel on top of the screen and appear
        /// when another popup above it closes. Call this once right after
        /// <c>IObjectResolver.Instantiate</c> so the instance starts hidden until
        /// its first <see cref="OpenPopup"/>.
        /// </summary>
        /// <remarks>
        /// Safe to call before any <see cref="OpenPopup"/>: it locates the same
        /// lazy <c>root</c>/<c>backdrop</c>/<c>panel</c> fields used by
        /// <see cref="OpenPopup"/> (whose <c>if (backdrop == null)</c> guard then
        /// no-ops on the already-located fields) but does NOT register backdrop
        /// callbacks, touch <c>PopupManager</c>, or set <c>isOpen</c>. The caller
        /// invokes this synchronously after <c>Instantiate</c> returns, at which
        /// point <c>UIDocument.rootVisualElement</c> is guaranteed available
        /// (the same point at which <see cref="OpenPopup"/> already locates it).
        /// </remarks>
        public void HideUntilOpened()
        {
            if (backdrop == null)
            {
                root = UIDocument.rootVisualElement;
                backdrop = root.ElementAt(0);
                panel = backdrop.ElementAt(0);
            }

            root.style.display = DisplayStyle.None;
        }

        public void OpenPopup()
        {
            if (popupManager == null)
            {
                Debug.LogError($"[{GetType().Name}] PopupManager was not injected. Popup must be created by VContainer (e.g. via a Factory using IObjectResolver.Instantiate).");
                return;
            }

            if (backdrop == null)
            {
                root = UIDocument.rootVisualElement;
                backdrop = root.ElementAt(0);
                panel = backdrop.ElementAt(0);
            }

            openedOnFrame = Time.frameCount;
            root.style.display = DisplayStyle.Flex;
            popupManager.RegisterPopup(this);

            if (!callbacksRegistered)
            {
                backdrop.RegisterCallback<ClickEvent>(OnBackdropClicked);
                panel.RegisterCallback<ClickEvent>(OnPanelClicked);
                callbacksRegistered = true;
            }

            isOpen = true;
            OnPopupOpened();
        }

        public UniTask<bool> OpenPopupAsync()
        {
            // Re-opening while a previous awaiter is still pending would silently
            // orphan it (the overwritten source never completes). Cancel the stale
            // awaiter first so every OpenPopupAsync caller eventually observes a
            // result, a cancellation, or the close-driven false.
            resultSource?.TrySetCanceled();
            resultSource = new UniTaskCompletionSource<bool>();
            OpenPopup();
            return resultSource.Task;
        }

        public void RequestClose()
        {
            SetResult(false);
            isOpen = false;
            OnPopupClosed();
            popupManager.UnregisterPopup(this);
            root.style.display = DisplayStyle.None;

            if (callbacksRegistered)
            {
                backdrop.UnregisterCallback<ClickEvent>(OnBackdropClicked);
                panel.UnregisterCallback<ClickEvent>(OnPanelClicked);
                callbacksRegistered = false;
            }
        }

        internal void ForceClose()
        {
            SetResult(false);
            isOpen = false;
            OnPopupClosed();
            root.style.display = DisplayStyle.None;

            if (callbacksRegistered)
            {
                backdrop.UnregisterCallback<ClickEvent>(OnBackdropClicked);
                panel.UnregisterCallback<ClickEvent>(OnPanelClicked);
                callbacksRegistered = false;
            }
        }

        protected void SetResult(bool result)
        {
            resultSource?.TrySetResult(result);
            resultSource = null;
        }

        protected virtual void OnPopupOpened()
        {
        }

        protected virtual void OnPopupClosed()
        {
        }

        /// <summary>
        /// Called when the active locale changes, but only while the popup is open
        /// (closed popups rebuild their text on the next open instead — see
        /// <see cref="OnLocaleChangedInternal"/>). Override to refresh
        /// CMS-text-derived UI. Popups that take a context id should store it when
        /// opened and re-initialize/bind their factory-created ViewModel here.
        /// </summary>
        protected virtual void OnLocaleChanged()
        {
        }

        private void OnLocaleChangedInternal()
        {
            if (isOpen)
            {
                OnLocaleChanged();
            }
        }

        private void OnBackdropClicked(ClickEvent e)
        {
            if (Time.frameCount == openedOnFrame)
            {
                return;
            }
            RequestClose();
        }

        private void OnPanelClicked(ClickEvent e)
        {
            e.StopPropagation();
        }
    }
}
