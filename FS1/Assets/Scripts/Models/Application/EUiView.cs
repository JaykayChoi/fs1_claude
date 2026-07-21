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
        // 뜨는 이동/입장 팝업. MQ5 가이드(Mq5PortSelectPresentationStep)가 IsOpen(EUiView.PortPopup)
        // 로 "팝업이 열렸나"만 판정한다. 어느 항구인지(타깃 항구 일치)는 별도 PortPopupState.PortNo
        // 로 본다 — ProductionPopup 이 ProductionPopupState 를 따로 두는 것과 같은 분리.
        PortPopup,

        // 교역소 팝업 (MarketPopupView) — 팝업 백엔드. MQ8 가이드(Mq8BuyCargoPresentationStep)가
        // IsOpen(EUiView.Market) 로 "교역소가 열렸나"를 판정해 교역소 버튼 → 아이템 구매 버튼 단계를
        // 전이한다.
        Market,

        // 공용 수량 팝업 (ItemQuantityPopupView) — 팝업 백엔드. 교역소 구매/판매 + 창고 적재 흐름이
        // 공유한다. MQ8 가이드가 IsOpen(EUiView.ItemQuantity) 로 "수량 팝업이 열렸나"를 판정해
        // 아이템 구매 버튼 → ×10/구매(확정) 단계를 전이한다. MQ8 스텝은 Port + MQ8 활성일 때만 도므로
        // (창고 적재는 Homestead) 공유 팝업이어도 충돌하지 않는다.
        ItemQuantity,

        // 공용 확인 팝업 (ConfirmPopupView) — 팝업 백엔드. 여러 "정말?" 확인에 공유된다. MQ9
        // 가이드(Mq9Ocean 스텝)가 IsOpen(EUiView.ConfirmPopup) 로 "귀항 확인 팝업이 열렸나"를 판정해
        // 귀항 버튼 → 확인 버튼 단계를 전이한다. Ocean + MQ9 활성 컨텍스트에서 열리는 확인 팝업은
        // 귀항 확인뿐이라 공유 키여도 충돌하지 않는다.
        ConfirmPopup,

        // 창고 팝업 (StoragePopupView) — 팝업 백엔드. MainQuestGuide 의 UnloadAllButton 가이드가
        // IsOpen(EUiView.Storage) 로 "창고가 열렸나"를 판정해 창고 버튼 → 모두 하역 버튼 단계를
        // 전이한다.
        Storage,

        // 총독부(공관) 팝업 (GoverPopupView) — 팝업 백엔드. MainQuestGuide 의 ExpandTile 가이드가
        // IsOpen(EUiView.Gover) 로 "총독부 팝업이 열렸나"를 판정해 총독부 시설물 → 영토 확장 버튼
        // 단계를 전이한다.
        Gover,

        // 거래소 HUD (AuctionHudView, AuctionHudState.IsActive) — HUD 백엔드. 열려 있는 동안
        // IsOpen(EUiView.Auction)=true. 퀘스트 "거래소 입장"(EnterAuction) 완료 시임 —
        // TrackStore.GetNonAccumulatingValue 가 이 값을 pull 해 완료(1)로 판정한다 (EnterInn/Inn 과 동형).
        Auction,

        // 친구 팝업 (FriendPopupView) — 팝업 백엔드. 친구 목록/요청/추가/추천 4탭을 담은 중앙 모달.
        // PopupViewBase.ViewKey => EUiView.FriendPopup 이 열림/닫힘을 PopupVisibilityState 에 보고한다
        // (Inn 과 동형). 아직 이 키를 소비하는 퀘스트는 없지만, 추적 시임을 미리 확보해 둔다.
        FriendPopup,
    }
}
