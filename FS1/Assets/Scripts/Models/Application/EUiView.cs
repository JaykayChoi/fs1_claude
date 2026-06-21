namespace FS1.Models.Application
{
    // 퀘스트 추적이 참조하는 UI 뷰 식별자. UiViewVisibilityState 가 각 키를 "그 시점의 진실"
    // (PopupVisibilityState 또는 *HudState)로 매핑하므로, 뷰 구현이 바뀌어도 퀘스트
    // 코드(IsOpen(key))는 불변이다. 새 추적 대상이 생기면 항목을 추가한다 (클라 전용 —
    // 서버/CMS 와 무관).
    public enum EUiView
    {
        // 시설을 선택했을 때 뜨는 생산 팝업 (ProductionPopupView) — 팝업 백엔드.
        ProductionPopup,

        // 항구 HUD (PortHudView, PortHudState.IsActive) — HUD 백엔드.
        PortHud,

        // 여관 팝업 (InnPopupView) — 팝업 백엔드. 열려 있는 동안 IsOpen(EUiView.Inn)=true
        // (퀘스트 "여관 입장" 가시성 시임). EnterInn 퀘스트 완료 활성화는 범위 밖.
        Inn,

        // 항구 팝업 (PortPopupView) — 팝업 백엔드. 바다에서 항구 마커/항구목록 카드를 눌렀을 때
        // 뜨는 이동/입장 팝업. MQ3 가이드(Mq3PortSelectPresentationStep)가 IsOpen(EUiView.PortPopup)
        // 로 "팝업이 열렸나"만 판정한다. 어느 항구인지(타깃 항구 일치)는 별도 PortPopupState.PortNo
        // 로 본다 — ProductionPopup 이 ProductionPopupState 를 따로 두는 것과 같은 분리.
        PortPopup,
    }
}
