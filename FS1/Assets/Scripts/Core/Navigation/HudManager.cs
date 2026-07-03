using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Navigation
{
    public sealed class HudManager : MonoBehaviour
    {
        private readonly Stack<(HudViewBase view, object shortcut)> history = new();
        private HudViewBase currentView;

        public bool CanGoBack => history.Count > 0;

        public void SetRoot(HudViewBase root)
        {
            currentView = root;
        }

        // Push the current view onto the history stack and switch to `target`.
        // Documented in .claude/rules/UI_RULE.md §"In-scene HUD". The null-guard
        // protects against a race where Open() runs before MainView.Start has
        // called SetRoot(this) — without the guard, currentView.OnLeave() NREs.
        public void NavigateTo(HudViewBase target)
        {
            if (target == null)
            {
                return;
            }

            if (currentView != null)
            {
                // OnLeave returns a shortcut object the view wants to restore on
                // GoBack — stash it alongside the view reference.
                history.Push((currentView, currentView.OnLeave()));
            }

            currentView = target;
            target.OnEnter(null);
        }

        public bool GoBack()
        {
            if (history.Count == 0)
            {
                return false;
            }

            currentView.OnLeave();
            (HudViewBase prev, object shortcut) = history.Pop();
            currentView = prev;
            prev.OnEnter(shortcut);
            return true;
        }

        public bool HandleBackButton()
        {
            if (currentView != null && currentView.OnBackRequested())
            {
                return true;
            }

            return GoBack();
        }

        // PersistentHudCoordinator 가 씬 스왑마다 호출(방어적 net — 보통은 no-op). 주의:
        // 이 메서드는 nav 스택만 리셋하고 각 HUD 의 *HudService.Close() 를 거치지 않으므로,
        // *HudState.IsActive(Inn/Market/Mail/Port HUD 등)가 true 로 남는다. 그 플래그를 신뢰하는
        // 두 소비자가 desync 된다:
        //   - TopBar (포트 center/close 오버레이 토글 등 IReadOnlyXxxHudState.IsActive 구독)
        //   - UiViewVisibilityState → TrackStore (퀘스트 자동완료 게이팅; PortHud 등 HUD 백엔드 키)
        // 해야 할 일: force-close 되는 HUD 의 활성 *HudState 를 내려야 한다(IsActive=false).
        // 레이어링상 HudManager(Core.Navigation)는 *HudState(Models.Application)를 직접 참조할 수
        // 없으니, 다음 중 하나로 처리한다:
        //   (a) force-close 호출부가 닫기를 각 IXxxHudService.Close() 로 라우팅(권장 — 단일 권위), 또는
        //   (b) HudViewBase 에 OnForceClosed() 훅을 추가하고 각 HUD view 가 자기 *HudState 를 내림.
        // 참고: 팝업 측 PopupManager.ForceCloseAll 은 이미 PopupViewBase.ForceClose() →
        // PopupVisibilityState 보고로 커버되므로 동일 패턴을 여기 HUD 측에도 맞추면 된다.
        public void ForceCloseAll()
        {
            if (history.Count == 0)
            {
                return;
            }

            HudViewBase root = null;
            foreach (var entry in history)
            {
                root = entry.view;
            }

            currentView.OnLeave();
            history.Clear();
            currentView = root;
            root.OnEnter(null);
        }
    }
}
