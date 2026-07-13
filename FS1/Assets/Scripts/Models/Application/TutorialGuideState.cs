using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Which guided-tutorial highlight is currently active. None = no guide running (the
    // overlay hides). The stage names are SEMANTIC (what the player must click next), not
    // UI element names — the Stage → element-name mapping lives in TutorialGuideOverlayView
    // so this App State stays UI-agnostic.
    public enum TutorialGuideStage
    {
        None = 0,
        ConstructButton,
        BuildCategoryTab,
        FacilityCard,
        EditConfirm,
        CloseTray,
        ClaimReward,
        // MQ2 guided-produce stages (Mq2GuidedProducePresentationStep). Semantic, like the
        // MQ1 stages above — the Stage → element-name / world-rect mapping lives in the
        // overlay, not here.
        //   ProduceFacility:     highlight the placed target facility in the WORLD (no UXML
        //                        element — the overlay projects its world sprite bounds to
        //                        panel space via ResolveWorldFacilityLocalRect).
        //   ProduceButton:       the popup is open and the target recipe has NOT started —
        //                        highlight the target recipe's 생산 button
        //                        (dynamic element name produce-btn-{TargetProductionNo}).
        //   CompanionAssign:     production is running but no crew assigned yet — highlight
        //                        the 동료 배치 tab first, then auto-advance to the first
        //                        VISIBLE crew 배치 button once the companions panel is open.
        //                        Sequencing is overlay-driven (see TutorialGuideOverlayView):
        //                        one semantic stage, two visual sub-states.
        //   ProductionPopupClose: crew assigned — highlight the popup's close button so the
        //                        player dismisses the popup before the guide moves to ClaimReward.
        //                        ClaimReward reuses the MQ1 stage (already maps to main-hud__quest).
        ProduceFacility,
        ProduceButton,
        CompanionAssign,
        ProductionPopupClose,
        // MQ5 guided-sail stages (Mq5SailPresentationStep + Mq5PortSelectPresentationStep).
        // Semantic, like every stage above — the Stage → element-name mapping lives in the
        // overlay (TutorialGuideOverlayView.TargetNameFor), not here. All four are plain HUD/UI
        // element highlights (no world projection):
        //   SailButton:     Homestead — the sail/ocean button (main-hud__ocean-button). Clicking
        //                   it sails the player to the Ocean scene, ending the Homestead half.
        //   PortListButton: Ocean — the port-list button (main-hud__port-list-button) that opens
        //                   the bottom tray in PortList mode.
        //   PortCard:       Ocean — the bottom-tray PortList card for the TARGET port
        //                   (dynamic element name bottom-tray-port-card-{TargetPortNo}).
        //   MoveButton:     Ocean — the open port popup's 이동 button (port-popup__action-button)
        //                   in Move mode, highlighted only when the open popup is the target port.
        //   FleetTraveling: Ocean — POST-departure travel phase. Once the player clicks 이동 and
        //                   the fleet sets sail toward the target port, the guide stops pointing at
        //                   any UI element and instead BLOCKS ALL input while showing a centered
        //                   "fast travel" message (튜토리얼 중에는 함대가 빠르게 이동합니다.). It is
        //                   NOT an element highlight — the overlay renders a full-screen dim/block
        //                   plus a StrokeFillLabel at ~2/3 panel height (TutorialGuideOverlayView).
        //                   The phase ends when the Ocean scene unloads on arrival (the step's ct
        //                   cancels) or MQ5 leaves the guidable window.
        SailButton,
        PortListButton,
        PortCard,
        MoveButton,
        FleetTraveling,

        // MQ6 guided-enter-inn stage (Mq6EnterInnPresentationStep, Port). Plain HUD/UI element
        // highlight like the others:
        //   InnButton: Port — the 여관(inn) building button (port-hud__building--inn) on the Port
        //              HUD. Clicking it opens the Inn view, satisfying the EnterInn tracking so
        //              MQ6 auto-finishes. Single-stage = HOLE mode, so the sibling Port HUD buttons
        //              (출항소→Ocean, 교역소, 총독부) fall outside the hole and are swallowed by the
        //              dim strips — the player cannot leak back to Ocean during the inn highlight.
        InnButton,

        // MQ5-final PORT reward-claim stage (Mq5PortClaimPresentationStep). Highlights the SAME
        // quest section element as ClaimReward (main-hud__quest), but is a DISTINCT stage value on
        // purpose: ClaimReward is owned by the MQ1/MQ2 Homestead steps, whose Dispose-on-scene-unload
        // backstop clears the stage when it equals one of THEIR stages. During the Homestead→Port
        // transition the Port step sets its claim stage WHILE Homestead is unloading, so reusing
        // ClaimReward would let the MQ1/MQ2 Dispose stomp it to None (blockers stay held, highlight
        // vanishes). A disjoint value keeps the per-step stage-ownership clean across the scene
        // boundary — the same reason SailButton (Homestead) and PortListButton (Ocean) are distinct.
        PortClaimReward,

        // MQ7 (동료 고용하기) inn-hire stages (Mq7HireCrewPresentationStep, Port):
        //   HireButton:    Port — the tutorial crew's 고용하기 button inside the inn popup. It has no
        //                  unique element name (class inn-popup__btn-hire per card), so the overlay
        //                  resolves the FIRST VISIBLE one via a special path (ResolveHireButtonLocalRect),
        //                  mirroring the MQ2 CompanionAssign 배치-button resolution. The tutorial inn
        //                  holds exactly one crew (left card), so the first visible hire button is it.
        //   InnPopupClose: Port — the inn popup's 닫기 button (inn-popup__close), highlighted after the
        //                  crew is hired so the player closes the popup before claiming.
        HireButton,
        InnPopupClose,

        // MQ8 (목재 구매) 교역소 stages (Mq8BuyCargoPresentationStep, Port). Semantic, like every stage
        // above — the Stage → element-name mapping lives in the overlay (TargetNameFor), not here:
        //   MarketButton:    Port — the 교역소(market) building button (port-hud__building--trade). Opens
        //                    the Market popup.
        //   MarketBuyItem:   the Market popup is open — highlight the TARGET item's 구매 button. It has no
        //                    static name (each row's button is built in code), so MarketPopupView names it
        //                    market-buy-btn-{itemNo}; the overlay maps this stage to that dynamic name via
        //                    TargetItemNo (the step publishes TargetItemNo = MQ8 ConditionValue1 first).
        //   MarketQtyConfirm: the shared quantity popup is open — overlay-driven two-state (like
        //                    CompanionAssign): the ×10 preset chip until it is active (qty==10), then the
        //                    구매(confirm) button. Resolved by the overlay (ResolveMarketQtyConfirmLocalRect),
        //                    so TargetNameFor returns null.
        //   MarketPopupClose: the buy is done (cargo satisfied) but the Market popup is still open —
        //                    highlight its 닫기(✕) button (market-popup__close) before the claim.
        // The claim itself reuses PortClaimReward (main-hud__quest) — MQ8 claims at the quest section in
        // Port, the same disjoint-from-ClaimReward value MQ5-final uses.
        MarketButton,
        MarketBuyItem,
        MarketQtyConfirm,
        MarketPopupClose,

        // MQ9 (정착지로 이동) 귀항 stages. Semantic; overlay maps the names:
        //   HarborButton:     Port — the 출항소(harbor) button (port-hud__building--harbor). Clicking it
        //                     sails the player to the Ocean scene (Mq9HarborPresentationStep, Port).
        //   ReturnHomeButton: Ocean — the 귀항(return-home) button (main-hud__return-home-button). Opens
        //                     the return-home confirm popup (Mq9ReturnHomePresentationStep, Ocean).
        //   ReturnHomeConfirm: Ocean — the confirm popup's 확인 button (confirm-popup__confirm). On click
        //                     the fleet sails home at fast-travel speed; the guide then reuses
        //                     FleetTraveling (the SAME block + Loc_TutorialFastTravel overlay as MQ5) until
        //                     the fleet arrives at port 1 and the Ocean scene unloads → Homestead, where
        //                     the claim reuses ClaimReward (main-hud__quest). The Homestead recovery /
        //                     not-yet-arrived case reuses SailButton (the ocean button).
        HarborButton,
        ReturnHomeButton,
        ReturnHomeConfirm,
    }

    // App State for the MQ1 guided-build tutorial (CLIENT_RULE §13). This is a
    // GAMEPLAY-affecting display lock (the overlay masks/blocks all input outside the
    // highlighted target), so per CLIENT_RULE it lives in Application State: written by the
    // scene-scoped MqPlaceFacilityPresentationStep through the writable interface (the
    // cinematic-runner precedent — a scene-scoped orchestrator mutating Singleton state),
    // consumed read-only by the persistent TutorialGuideOverlayView (binder-style).
    //
    // TargetFacilityNo is the CMS-resolved facility the FacilityCard stage highlights
    // (MQ1's PlaceFacility condition value — the 밭). Kept here, not hardcoded in the View,
    // so a CMS retune of the quest target never desyncs the highlight. 0 when idle.
    //
    // Slim single-value state → read-only interface, writable interface, and the sealed
    // class in one file (CLIENT_RULE "State convention slimming").
    public interface IReadOnlyTutorialGuideState
    {
        IReadOnlyReactiveProperty<TutorialGuideStage> Stage { get; }
        IReadOnlyReactiveProperty<int> TargetFacilityNo { get; }
        // Which BottomTray category tab the BuildCategoryTab stage highlights. Set before
        // SetStage so the overlay reads the correct value on the first OnStageChanged callback.
        // None has two meanings depending on context:
        //   • Guide not running (Stage == None): no tab targeted.
        //   • Reconnect path (Stage == BuildCategoryTab): the Storage sentinel tab (보관),
        //     which publishes EConstructCategory.None from SelectCategory(0). The overlay
        //     maps None → "bottom-tray-tab-storage" for the element-name lookup.
        IReadOnlyReactiveProperty<EConstructCategory> TargetBuildCategory { get; }

        // The CMS ProductionNo the ProduceButton stage highlights (MQ2's ConditionValue1 —
        // the recipe the player must start). A CMS No, NOT a UI element name: the overlay maps
        // it to the dynamic produce-btn-{No} element name, keeping this App State UI-agnostic.
        // 0 when idle / not in a guided-produce flow.
        IReadOnlyReactiveProperty<int> TargetProductionNo { get; }

        // The CMS port No the PortCard stage highlights (MQ5's ConditionValue1 — the port the
        // player must sail to). A CMS No, NOT a UI element name: the overlay maps it to the
        // dynamic bottom-tray-port-card-{No} element name, keeping this App State UI-agnostic.
        // 0 when idle / not in a guided-sail flow.
        IReadOnlyReactiveProperty<int> TargetPortNo { get; }

        // The CMS item No the MarketBuyItem stage highlights (MQ8's ConditionValue1 — the item the
        // player must buy into cargo). A CMS No, NOT a UI element name: the overlay maps it to the
        // dynamic market-buy-btn-{No} element name, keeping this App State UI-agnostic. 0 when idle /
        // not in a guided-buy flow.
        IReadOnlyReactiveProperty<int> TargetItemNo { get; }
    }

    public interface ITutorialGuideState : IReadOnlyTutorialGuideState
    {
        void SetStage(TutorialGuideStage stage);
        void SetTargetFacilityNo(int facilityNo);
        void SetTargetBuildCategory(EConstructCategory category);
        void SetTargetProductionNo(int productionNo);
        void SetTargetPortNo(int portNo);
        void SetTargetItemNo(int itemNo);
    }

    public sealed class TutorialGuideState : ITutorialGuideState
    {
        private readonly ReactiveProperty<TutorialGuideStage> stage =
            new ReactiveProperty<TutorialGuideStage>(TutorialGuideStage.None);
        private readonly ReactiveProperty<int> targetFacilityNo = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<EConstructCategory> targetBuildCategory =
            new ReactiveProperty<EConstructCategory>(EConstructCategory.None);
        private readonly ReactiveProperty<int> targetProductionNo = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<int> targetPortNo = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<int> targetItemNo = new ReactiveProperty<int>(0);

        public IReadOnlyReactiveProperty<TutorialGuideStage> Stage => stage;
        public IReadOnlyReactiveProperty<int> TargetFacilityNo => targetFacilityNo;
        public IReadOnlyReactiveProperty<EConstructCategory> TargetBuildCategory => targetBuildCategory;
        public IReadOnlyReactiveProperty<int> TargetProductionNo => targetProductionNo;
        public IReadOnlyReactiveProperty<int> TargetPortNo => targetPortNo;
        public IReadOnlyReactiveProperty<int> TargetItemNo => targetItemNo;

        public void SetStage(TutorialGuideStage value)
        {
            stage.Value = value;
        }

        public void SetTargetFacilityNo(int facilityNo)
        {
            targetFacilityNo.Value = facilityNo;
        }

        public void SetTargetBuildCategory(EConstructCategory category)
        {
            targetBuildCategory.Value = category;
        }

        public void SetTargetProductionNo(int productionNo)
        {
            targetProductionNo.Value = productionNo;
        }

        public void SetTargetPortNo(int portNo)
        {
            targetPortNo.Value = portNo;
        }

        public void SetTargetItemNo(int itemNo)
        {
            targetItemNo.Value = itemNo;
        }
    }
}
