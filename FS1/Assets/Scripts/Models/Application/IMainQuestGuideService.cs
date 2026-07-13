using System;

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

        // Idle auto-trigger entry (MainQuestIdleGuideDriver): highlight the quest section itself
        // (MainQuestGuideStage.QuestSection) rather than jumping into a guide. Tapping the
        // highlighted quest section runs the normal OnQuestClicked → RequestGuide (or reward claim),
        // which supersedes this hint with the real guide. No-ops on no active quest / rewarded /
        // missing CMS row / GuideType None (same gates as RequestGuide).
        void RequestQuestSectionHint();

        // Queried each frame by the idle auto-trigger (MainQuestIdleGuideDriver): true when the
        // idle hint must NOT appear for the current live state even though the quest is otherwise
        // eligible. Today the only case is a Production GuideType whose target recipe is ALREADY
        // being produced on its facility — the player is already doing the thing, so nudging them
        // would be noise. Re-evaluated live, so the hint resumes if production later stops.
        bool IsIdleHintSuppressed();

        // True when the ACTIVE quest is an ExpandTile GuideType whose NEXT expansion step the
        // player cannot currently afford (held cost item < the step's ItemAmount). Returns false
        // for any other GuideType, when already at max expansion (no next step), or when the step
        // is free. Used by the idle auto-trigger to make the ExpandTile idle hint a ONE-SHOT while
        // the player is short on the expansion currency: nudging an idle player toward an action
        // they can't perform is pointless, so it fires once then stops re-highlighting until the
        // shortfall clears (or a program restart). The affordability read mirrors
        // GoverPopupViewModel's CurrencyShort — the 영토 확장 popup's display-side twin.
        bool IsExpandTileCurrencyShort();

        // User-facing off-target dismiss: a pointer-down outside the highlighted target
        // ends the guide with no other side effect. This is the ONLY caller allowed to
        // clear IsResumePending — a scene-away teardown must keep it so the Ocean/Port→
        // Homestead resume survives the scene load.
        void Dismiss();

        // Called by the overlay when the player taps the highlighted TERMINAL button (모두 획득 /
        // 전량 하역 / 동료 배치 탭 / 영토 확장) — the guided action was taken, so end the hint
        // IMMEDIATELY rather than waiting for the quest/state to settle (harvest/unload leave the
        // quest active for a roundtrip; the crew tab / expand button leave no state signal at all,
        // so the loop would otherwise keep re-highlighting). Not a user dismiss: does NOT raise
        // GuideDismissed and does NOT touch IsResumePending.
        void NotifyStepButtonTapped();

        // Raised by Dismiss() — the user closed the highlight by tapping off-target. The idle
        // auto-trigger (MainQuestIdleGuideDriver) subscribes to advance its x2 backoff; nothing
        // else consumes it. Fires only on a genuine user dismiss, never on completion or a
        // scene-away teardown (those clear Stage without calling Dismiss()).
        event Action GuideDismissed;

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
