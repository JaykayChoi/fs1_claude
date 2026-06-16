using System;
using System.Collections.Generic;

namespace FS1.Models.Application
{
    // 팝업의 "열림" 진실. PopupViewBase 가 자기 전이점(OpenPopup/RequestClose/ForceClose/
    // OnDestroy)에서 직접 기록한다 — PopupManager.openPopups 를 읽지 않는다(그쪽은 네비게이션
    // 메커니즘이고 ForceClose/OnDestroy 경로가 2-클래스 협약에 의존해 불안정). 가시성을 소유한
    // 클래스(PopupViewBase)가 전이 시점에 기록하므로 모든 종료 경로(파괴 포함)가 정확히 잡힌다.
    //
    // 부팅 시 존재하는 순수 Application State 라 HUD/팝업의 lazy 생성과 무관하다. ViewKey 가 있는
    // (= 퀘스트 추적 대상) 팝업만 기록하고, 그 외(보상/확인 팝업 등)는 ViewKey=null 로 opt-out.
    public interface IReadOnlyPopupVisibilityState
    {
        bool IsOpen(EUiView key);

        // 추적 대상 팝업이 열리거나 닫힐 때 발화 (payload 없음 — 구독자가 IsOpen 으로 pull).
        event Action Changed;
    }

    public interface IPopupVisibilityState : IReadOnlyPopupVisibilityState
    {
        void SetOpen(EUiView key, bool open);
    }

    public sealed class PopupVisibilityState : IPopupVisibilityState
    {
        private readonly HashSet<EUiView> openKeys = new HashSet<EUiView>();

        public event Action Changed;

        public bool IsOpen(EUiView key) => openKeys.Contains(key);

        public void SetOpen(EUiView key, bool open)
        {
            // 실제 변화가 있을 때만 통보 (멱등 — 같은 상태 재기록은 no-op).
            bool changed = open ? openKeys.Add(key) : openKeys.Remove(key);
            if (changed)
            {
                Changed?.Invoke();
            }
        }
    }
}
