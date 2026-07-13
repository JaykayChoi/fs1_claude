using System.Collections.Generic;
using System.Linq;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Core.Popup
{
    public sealed class PopupManager : MonoBehaviour, IReadOnlyPopupPresence
    {
        private const int BaseZOrder = 100;

        private readonly Stack<PopupViewBase> openPopups = new();

        // The cross-pipeline input boundary (see IInputBoundaryService). PopupManager hosts the
        // single defensive panel-root guard because it is the persistent (DontDestroyOnLoad) popup
        // authority and is handed each popup's shared-panel UIDocument on RegisterPopup.
        private IInputBoundaryService inputBoundary;
        private bool boundaryGuardInstalled;

        public bool HasOpenPopups => openPopups.Count > 0;

        [Inject]
        public void Construct(IInputBoundaryService inputBoundary)
        {
            this.inputBoundary = inputBoundary;
        }

        public void RegisterPopup(PopupViewBase popup)
        {
            if (popup == null)
            {
                return;
            }
            TryInstallBoundaryGuard(popup);
            if (openPopups.Contains(popup))
            {
                return;
            }
            popup.UIDocument.sortingOrder = BaseZOrder + openPopups.Count;
            openPopups.Push(popup);
        }

        public void UnregisterPopup(PopupViewBase popup)
        {
            if (popup == null)
            {
                return;
            }

            // Stack enumeration is top→bottom. Reverse for bottom→top, drop the
            // popup, then re-push so the highest stack position keeps the largest
            // sortingOrder (top of stack == frontmost popup).
            List<PopupViewBase> ordered = openPopups
                .Reverse()
                .Where(p => p != null && p != popup)
                .ToList();

            openPopups.Clear();

            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].UIDocument.sortingOrder = BaseZOrder + i;
                openPopups.Push(ordered[i]);
            }
        }

        public bool HandleBackButton()
        {
            if (openPopups.Count == 0)
            {
                return false;
            }

            openPopups.Peek().RequestClose();
            return true;
        }

        // 현재 호출처 없음(미사용 API). 가시성 추적 관점에서는 이미 안전하다: 각 popup.ForceClose()
        // 가 PopupViewBase 에서 ViewKey 가 있는 팝업의 PopupVisibilityState 를 false 로 보고하므로,
        // UiViewVisibilityState(퀘스트 자동완료 게이팅)와 desync 되지 않는다. 새 가시성 sink 를
        // 추가할 때도 이 ForceClose 경로가 보고하도록 유지할 것. (HUD 측 HudManager.ForceCloseAll 은
        // 아직 *HudState 를 안 내리는 미해결 항목 — 그쪽 주석 참조.)
        public void ForceCloseAll()
        {
            List<PopupViewBase> list = new List<PopupViewBase>(openPopups);
            openPopups.Clear();
            foreach (PopupViewBase popup in list)
            {
                popup.ForceClose();
            }
        }

        // ── Cross-pipeline opening-gesture backstop ──────────────────────────────────
        // Installs ONCE, on the shared panel's visualTree (all UIDocuments share one panel — see
        // HUD_COMPOSITION), a capture-phase guard that swallows the residual pointer-up/click of a
        // world/UGUI gesture which opened UI SYNCHRONOUSLY the same frame. The PRIMARY fix is
        // IInputBoundaryService.OpenUiAfterInputFlush (which defers the open one frame, so no routed
        // opener ever triggers this); this guard is the defensive backstop for any path that still
        // opens a popup synchronously in the claim frame. It lives at the panel root so it pre-empts
        // every document/element with no per-popup code, NEVER swallows PointerDown (a fresh gesture
        // / ScrollView drag-grab), and acts only during the one-frame claim window
        // (ShouldSuppressOpeningGestureTail). Installed lazily on the first popup register because
        // that is the first time a live shared-panel VisualElement is available; the panel is
        // persistent, so one registration lasts the session.
        private void TryInstallBoundaryGuard(PopupViewBase popup)
        {
            if (boundaryGuardInstalled || inputBoundary == null || popup.UIDocument == null)
            {
                return;
            }
            VisualElement root = popup.UIDocument.rootVisualElement;
            VisualElement panelRoot = root != null && root.panel != null
                ? root.panel.visualTree
                : null;
            if (panelRoot == null)
            {
                return;
            }
            panelRoot.RegisterCallback<PointerUpEvent>(OnPanelPointerUp, TrickleDown.TrickleDown);
            panelRoot.RegisterCallback<ClickEvent>(OnPanelClick, TrickleDown.TrickleDown);
            boundaryGuardInstalled = true;
        }

        private void OnPanelPointerUp(PointerUpEvent evt)
        {
            if (inputBoundary != null && inputBoundary.ShouldSuppressOpeningGestureTail())
            {
                evt.StopImmediatePropagation();
            }
        }

        private void OnPanelClick(ClickEvent evt)
        {
            if (inputBoundary != null && inputBoundary.ShouldSuppressOpeningGestureTail())
            {
                evt.StopImmediatePropagation();
            }
        }
    }
}
