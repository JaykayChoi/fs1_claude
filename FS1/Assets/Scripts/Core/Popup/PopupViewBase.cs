using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.UI;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Core.Popup
{
    [RequireComponent(typeof(UIDocument))]
    public abstract class PopupViewBase : MonoBehaviour, IPopupView
    {
        // Fraction of the backdrop excluded on EACH edge (top/bottom/left/right) from the
        // tap-to-close area, as a share of the backdrop's actual rendered size per axis (so it
        // scales with resolution). Palm-rejection: a hand/finger resting near a screen edge would
        // otherwise close the popup; only a tap within the central region — what remains after
        // removing this margin on all four sides — closes it.
        private const float BackdropCloseEdgeMargin = 0.02f;

        public UIDocument UIDocument { get; private set; }

        protected PopupManager popupManager;
        private IPopupVisibilityState popupVisibility;
        protected VisualElement root;
        protected VisualElement backdrop;
        protected VisualElement panel;

        private UniTaskCompletionSource<bool> resultSource;
        private bool callbacksRegistered;
        private bool firstOpened;
        private bool isOpen;
        private int openedOnFrame = -1;

        [Inject]
        public void InjectPopupManager(PopupManager popupManager, IPopupVisibilityState popupVisibility)
        {
            this.popupManager = popupManager;
            this.popupVisibility = popupVisibility;
        }

        // 퀘스트 추적이 참조하는 이 팝업의 식별자. 기본 null = 추적 대상 아님(보상/확인 팝업 등은
        // 그대로 opt-out). 추적이 필요한 팝업만 override 한다 (예: 여관 팝업 → EUiView.Inn).
        protected virtual EUiView? ViewKey => null;

        // ViewKey 가 있는 팝업의 열림/닫힘을 PopupVisibilityState 에 기록한다(가시성 전이의
        // 단일 보고 지점). popupVisibility nil 가드: 미주입(HideUntilOpened 만 호출된 캐시 인스턴스
        // 의 OnDestroy 등) 방어.
        private void ReportVisibility(bool open)
        {
            if (ViewKey.HasValue && popupVisibility != null)
            {
                popupVisibility.SetOpen(ViewKey.Value, open);
            }
        }

        protected virtual void Awake()
        {
            UIDocument = GetComponent<UIDocument>();

            // Register this popup's UIDocument so world-input handlers (OceanCamera,
            // CameraFollow, FacilityClickHandler) treat a press over the popup as "over UI" and
            // do NOT pan/zoom/click the world behind it — UI Toolkit lives on its own panel, not
            // the UGUI raycast graph, so those handlers can't see it otherwise. Done here on the
            // base so EVERY modal popup is covered uniformly (each has a full-screen
            // popup__backdrop); a popup that forgot to register was the PortPopup-over-Ocean /
            // Storage-over-Homestead input-leak bug. Closed popups are display:none, so
            // UIToolkitHitTest.Pick returns nothing for them — registered-while-closed is harmless.
            UIToolkitHitTest.RegisterUIDocument(UIDocument);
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
            UIToolkitHitTest.UnregisterUIDocument(UIDocument);

            // 추적 대상 팝업이 RequestClose/ForceClose 없이 파괴되는 경우에도 가시성을 내린다
            // (PopupManager.openPopups 는 이 경로를 견고히 못 잡지만 여기 단일 보고 지점이 잡는다).
            ReportVisibility(false);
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
            ReportVisibility(true);

            // One-time per-instance wiring (element queries + element-bound handler
            // subscriptions) runs exactly once, AFTER root/backdrop/panel are resolved
            // above and BEFORE the first content rebuild. The popup instance is cached
            // (DontDestroyOnLoad) and its elements are never recreated, so `Button.clicked`
            // wiring done here cannot stack when an already-open popup is re-opened (e.g.
            // tapping a different facility/port). Per-open work — content rebuild and the
            // per-open ViewModel-event subscriptions, whose VM is swapped every open — stays
            // in OnPopupOpened. Put NOTHING that reads the per-open ViewModel here: it runs
            // only on the first open, so it would bind to the first VM forever.
            if (!firstOpened)
            {
                firstOpened = true;
                OnFirstOpen();
            }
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
            ReportVisibility(false);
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
            ReportVisibility(false);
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

        /// <summary>
        /// Called exactly once per instance, on the first <see cref="OpenPopup()"/>, after the
        /// root/backdrop/panel are resolved. Override to query elements and wire element-bound
        /// (instance-lifetime) handlers — `Button` clicks, drag-scroll enable. Do NOT subscribe
        /// to the per-open ViewModel here (it is swapped every open); do that in
        /// <see cref="OnPopupOpened"/> with a balanced unsubscribe in <see cref="OnPopupClosed"/>.
        /// Fires on the <see cref="OpenPopupAsync"/> path too (it routes through OpenPopup).
        /// <see cref="OnPopupClosed"/> needs no first-open guard — it is reachable only after an open.
        /// </summary>
        protected virtual void OnFirstOpen()
        {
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

            // Palm-rejection: ignore taps in the outer edge band (BackdropCloseEdgeMargin per side)
            // so a hand resting near a screen edge cannot close the popup — only a tap within the
            // central region (what remains after removing the margin on all sides) closes it.
            // Measured against the backdrop's actual rect in panel space (scales with resolution).
            // The check is symmetric per axis, so panel Y-orientation is moot.
            Rect bounds = backdrop.worldBound;
            if (bounds.width > 0f && bounds.height > 0f)
            {
                float relX = e.position.x - bounds.xMin;
                float relY = e.position.y - bounds.yMin;
                if (relX < bounds.width * BackdropCloseEdgeMargin
                    || relX > bounds.width * (1f - BackdropCloseEdgeMargin)
                    || relY < bounds.height * BackdropCloseEdgeMargin
                    || relY > bounds.height * (1f - BackdropCloseEdgeMargin))
                {
                    return;
                }
            }

            RequestClose();
        }

        private void OnPanelClicked(ClickEvent e)
        {
            e.StopPropagation();
        }
    }
}
