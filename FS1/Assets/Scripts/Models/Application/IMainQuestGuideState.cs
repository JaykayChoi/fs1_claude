using FS1.Cms;

namespace FS1.Models.Application
{
    // Writable face of MainQuestGuideState (CLIENT_RULE §3). Mutated only by
    // MainQuestGuideController (the Application Service / workflow that resolves stages,
    // advances the chain, and arbitrates the cross-scene resume).
    public interface IMainQuestGuideState : IReadOnlyMainQuestGuideState
    {
        void SetStage(MainQuestGuideStage stage);
        void SetTargetFacilityNo(int facilityNo);
        void SetTargetBuildCategory(EConstructCategory category);
        void SetTargetProductionNo(int productionNo);
        void SetResumePending(bool isPending);
    }
}
