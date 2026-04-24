using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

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

        private TaskCompletionSource<bool> resultSource;
        private bool callbacksRegistered;

        protected virtual void Awake()
        {
            UIDocument = GetComponent<UIDocument>();
            popupManager = Object.FindAnyObjectByType<PopupManager>();
        }

        public void OpenPopup()
        {
            if (backdrop == null)
            {
                root = UIDocument.rootVisualElement;
                backdrop = root.ElementAt(0);
                panel = backdrop.ElementAt(0);
            }

            root.style.display = DisplayStyle.Flex;
            popupManager.RegisterPopup(this);

            if (!callbacksRegistered)
            {
                backdrop.RegisterCallback<ClickEvent>(OnBackdropClicked);
                panel.RegisterCallback<ClickEvent>(OnPanelClicked);
                callbacksRegistered = true;
            }

            OnPopupOpened();
        }

        public Task<bool> OpenPopupAsync()
        {
            resultSource = new TaskCompletionSource<bool>();
            OpenPopup();
            return resultSource.Task;
        }

        public void RequestClose()
        {
            SetResult(false);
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

        private void OnBackdropClicked(ClickEvent e)
        {
            RequestClose();
        }

        private void OnPanelClicked(ClickEvent e)
        {
            e.StopPropagation();
        }
    }
}
