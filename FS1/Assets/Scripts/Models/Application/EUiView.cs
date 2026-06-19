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
    }
}
