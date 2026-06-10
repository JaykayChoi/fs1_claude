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
    }

    public interface ITutorialGuideState : IReadOnlyTutorialGuideState
    {
        void SetStage(TutorialGuideStage stage);
        void SetTargetFacilityNo(int facilityNo);
    }

    public sealed class TutorialGuideState : ITutorialGuideState
    {
        private readonly ReactiveProperty<TutorialGuideStage> stage =
            new ReactiveProperty<TutorialGuideStage>(TutorialGuideStage.None);
        private readonly ReactiveProperty<int> targetFacilityNo = new ReactiveProperty<int>(0);

        public IReadOnlyReactiveProperty<TutorialGuideStage> Stage => stage;
        public IReadOnlyReactiveProperty<int> TargetFacilityNo => targetFacilityNo;

        public void SetStage(TutorialGuideStage value)
        {
            stage.Value = value;
        }

        public void SetTargetFacilityNo(int facilityNo)
        {
            targetFacilityNo.Value = facilityNo;
        }
    }
}
