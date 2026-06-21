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
        // MQ3 guided-sail stages (Mq3SailPresentationStep + Mq3PortSelectPresentationStep).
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
        //                   cancels) or MQ3 leaves the guidable window.
        SailButton,
        PortListButton,
        PortCard,
        MoveButton,
        FleetTraveling,
    }

    // App State for the MQ1 guided-build tutorial (CLIENT_RULE §13). This is a
    // GAMEPLAY-affecting display lock (the overlay masks/blocks all input outside the
    // highlighted target), so per CLIENT_RULE it lives in Application State: written by the
    // scene-scoped Mq1GuidedBuildPresentationStep through the writable interface (the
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

        // The CMS port No the PortCard stage highlights (MQ3's ConditionValue1 — the port the
        // player must sail to). A CMS No, NOT a UI element name: the overlay maps it to the
        // dynamic bottom-tray-port-card-{No} element name, keeping this App State UI-agnostic.
        // 0 when idle / not in a guided-sail flow.
        IReadOnlyReactiveProperty<int> TargetPortNo { get; }
    }

    public interface ITutorialGuideState : IReadOnlyTutorialGuideState
    {
        void SetStage(TutorialGuideStage stage);
        void SetTargetFacilityNo(int facilityNo);
        void SetTargetBuildCategory(EConstructCategory category);
        void SetTargetProductionNo(int productionNo);
        void SetTargetPortNo(int portNo);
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

        public IReadOnlyReactiveProperty<TutorialGuideStage> Stage => stage;
        public IReadOnlyReactiveProperty<int> TargetFacilityNo => targetFacilityNo;
        public IReadOnlyReactiveProperty<EConstructCategory> TargetBuildCategory => targetBuildCategory;
        public IReadOnlyReactiveProperty<int> TargetProductionNo => targetProductionNo;
        public IReadOnlyReactiveProperty<int> TargetPortNo => targetPortNo;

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
    }
}
