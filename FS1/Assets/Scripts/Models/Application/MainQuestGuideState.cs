using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    // App State backing the non-blocking MainQuestGuide hint (the quest-tap contextual
    // highlight). Deliberately SEPARATE from TutorialGuideState (Option A of the consensus
    // plan) so the tutorial's single-writer invariant — the MQ1/MQ8 OwnsCurrentStage
    // arbitration every guided-build step relies on — gains no second writer. Written by
    // MainQuestGuideController (writable face, a later story), read by the shared overlay's
    // guide-mode branch (TutorialGuideOverlayView, read-only face). Singleton so both the
    // persistent overlay (DontDestroyOnLoad) and the cross-scene resume share one instance
    // across a Homestead scene load.
    //
    // IsResumePending is the Ocean/Port→Homestead cross-scene handoff: armed when the
    // player taps the HomesteadButton stage outside Homestead, consumed on Homestead's
    // scene-READY seam (HomesteadQuestEntryPoint → NotifyHomesteadReady). It is
    // deliberately NOT cleared by the scene-away teardown that clears Stage/targets — only
    // a user Dismiss() or a genuinely invalid quest may clear it, otherwise the resume
    // would be lost the instant the scene starts unloading.
    public sealed class MainQuestGuideState : IMainQuestGuideState
    {
        private readonly ReactiveProperty<MainQuestGuideStage> stage =
            new ReactiveProperty<MainQuestGuideStage>(MainQuestGuideStage.None);
        private readonly ReactiveProperty<int> targetFacilityNo = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<EConstructCategory> targetBuildCategory =
            new ReactiveProperty<EConstructCategory>(EConstructCategory.None);
        private readonly ReactiveProperty<int> targetProductionNo = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<bool> isResumePending = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<MainQuestGuideStage> Stage => stage;
        public IReadOnlyReactiveProperty<int> TargetFacilityNo => targetFacilityNo;
        public IReadOnlyReactiveProperty<EConstructCategory> TargetBuildCategory => targetBuildCategory;
        public IReadOnlyReactiveProperty<int> TargetProductionNo => targetProductionNo;
        public IReadOnlyReactiveProperty<bool> IsResumePending => isResumePending;

        public void SetStage(MainQuestGuideStage value)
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

        public void SetResumePending(bool isPending)
        {
            isResumePending.Value = isPending;
        }
    }
}
