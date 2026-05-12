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
