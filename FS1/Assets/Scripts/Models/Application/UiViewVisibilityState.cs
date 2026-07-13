using System;
using System.Collections.Generic;
using FS1.Core.Base;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // 퀘스트 추적이 참조하는 단일 "UI 뷰가 열렸나" 파사드 (읽기 전용). 새 진실을 만들지 않고
    // 기존 진실들을 집계만 한다 — HudManager/PopupManager(네비게이션 메커니즘)를 읽지 않는다:
    //   - HUD 백엔드 키(PortHud): *HudState.IsActive (*HudService.Open/Close 가 기록하는 권위 플래그)
    //   - 팝업 키(ProductionPopup): PopupVisibilityState (PopupViewBase 가 기록)
    // 각 소스의 변경을 단일 Changed 로 포워드한다 — TrackStore 가 ItemsChanged/FacilityUpdated 와
    // 동급의 current-state 소스로 구독해 진행도를 재계산한다.
    //
    // 키→소스 매핑(hudSources)만 바꾸면 뷰가 HUD↔팝업으로 이전돼도 소비자 코드(IsOpen(EUiView))는
    // 불변이다 (소스-agnostic seam). 새 HUD 백엔드 키는 그 IReadOnly*HudState 를 주입해 hudSources
    // 에 한 줄 추가, 새 팝업 키는 PopupViewBase.ViewKey override 만 하면 된다.
    //
    // 구독은 ctor 가 아니라 Initialize 에서 한다(DI_GUIDE Rule 3/4: DI 생성자에 부작용 금지) —
    // RegisterEntryPoint 로 등록한다.
    public interface IReadOnlyUiViewState
    {
        bool IsOpen(EUiView key);
        event Action Changed;
    }

    public sealed class UiViewVisibilityState : IReadOnlyUiViewState, IInitializable, IDisposable
    {
        private readonly IReadOnlyPortHudState portHud;
        private readonly IReadOnlyAuctionHudState auctionHud;
        private readonly IReadOnlyPopupVisibilityState popup;

        // HUD 백엔드 키 → 해당 *HudState.IsActive. 여기 없는 키는 IsOpen 에서 팝업 소스로 떨어진다.
        private readonly Dictionary<EUiView, IReadOnlyReactiveProperty<bool>> hudSources;

        public event Action Changed;

        public UiViewVisibilityState(
            IReadOnlyPortHudState portHud,
            IReadOnlyAuctionHudState auctionHud,
            IReadOnlyPopupVisibilityState popup)
        {
            this.portHud = portHud;
            this.auctionHud = auctionHud;
            this.popup = popup;

            hudSources = new Dictionary<EUiView, IReadOnlyReactiveProperty<bool>>
            {
                { EUiView.PortHud, portHud.IsActive },
                { EUiView.Auction, auctionHud.IsActive },
            };
        }

        public void Initialize()
        {
            portHud.IsActive.ValueChanged += OnHudChanged;
            auctionHud.IsActive.ValueChanged += OnHudChanged;
            popup.Changed += OnPopupChanged;
        }

        public void Dispose()
        {
            portHud.IsActive.ValueChanged -= OnHudChanged;
            auctionHud.IsActive.ValueChanged -= OnHudChanged;
            popup.Changed -= OnPopupChanged;
        }

        // key 가 HUD 소스에 매핑돼 있으면 그 IsActive, 아니면 팝업 소스에서 읽는다.
        public bool IsOpen(EUiView key)
        {
            if (hudSources.TryGetValue(key, out IReadOnlyReactiveProperty<bool> hud))
            {
                return hud.Value;
            }
            return popup.IsOpen(key);
        }

        private void OnHudChanged(bool _) => Changed?.Invoke();

        private void OnPopupChanged() => Changed?.Invoke();
    }
}
