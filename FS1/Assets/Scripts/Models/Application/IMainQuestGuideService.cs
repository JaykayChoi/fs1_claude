namespace FS1.Models.Application
{
    // Public workflow surface of the MainQuestGuide flow, implemented by
    // MainQuestGuideController (a later story — this story registers only
    // MainQuestGuideState, see ProjectLifetimeScope). Callers:
    // HudHeaderSection.OnQuestClicked (RequestGuide), the guide-mode overlay branch
    // (Dismiss — an outgoing-only call, nothing calls INTO the overlay), and
    // HomesteadQuestEntryPoint (NotifyHomesteadReady, on Homestead's scene-ready seam).
    public interface IMainQuestGuideService
    {
        // Entry point from the quest-tap handler, called only when the current quest is
        // not reward-claimable. No-ops when there is no active quest, the quest is already
        // rewarded, or its CMS GuideType is None — the caller does not pre-filter these, so
        // the View stays a thin adapter with no business logic. Re-tapping while a guide is
        // already running restarts it cleanly from the beginning.
        void RequestGuide();

        // User-facing off-target dismiss: a pointer-down outside the highlighted target
        // ends the guide with no other side effect. This is the ONLY caller allowed to
        // clear IsResumePending — a scene-away teardown must keep it so the Ocean/Port→
        // Homestead resume survives the scene load.
        void Dismiss();

        // Cross-scene resume consume seam, called by HomesteadQuestEntryPoint right after
        // the scene-readiness gate resolves (Homestead scene-READY — not the raw
        // SceneManager.activeSceneChanged event, which fires before the HUD/tray are
        // built). No-ops when IsResumePending is false. When pending and the quest is
        // still a valid PlaceFacility target, clears IsResumePending and resumes the
        // Homestead chain at ConstructButton; when pending but the quest is genuinely
        // invalid (inactive / rewarded / no longer PlaceFacility), clears IsResumePending
        // without resuming. Never silently drops a valid pending resume.
        void NotifyHomesteadReady();
    }
}
