using System;
using FS1.Cms;
using FS1.Core.Popup;
using FS1.Models;
using FS1.Network;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // Read-only face the driver exposes so the HUD (HudHeaderSection) can react to an idle-driven
    // synthetic quest-section tap without depending on the driver's concrete type.
    public interface IQuestIdleTriggerNotifier
    {
        // Raised when the player has been idle long enough that the MainQuest guide should behave
        // as if the quest section were tapped. HudHeaderSection subscribes and runs OnQuestClicked
        // (claims a completable reward or opens the guide highlight) — reusing the one tap path,
        // including its View-only claim animation.
        event Action Triggered;
    }

    // Idle auto-trigger for the MainQuest guide. When the active quest's CMS row has
    // GuideTriggerIdleSec >= 1 and GuideType != None and the player has produced no deliberate
    // input for that many seconds, this raises Triggered so the quest-section tap runs. Re-shows
    // follow a x2 exponential backoff per user DISMISS of an auto-opened highlight, and stop for
    // the quest once the doubled threshold reaches MaxThresholdSeconds. All state is in memory and
    // resets on quest change and on program restart. The driver is suppressed (and keeps its idle
    // window fresh, so inactivity does not accrue) while the player cannot act on the quest
    // section: input blocked, quest chrome hidden by a focused overlay, or ANY popup open — so a
    // guide never paints or auto-claims behind covering UI.
    //
    // Backoff is driven ONLY by the explicit GuideDismissed event, never inferred from Stage ->
    // None (completion, scene-away, and the Homestead-guard no-op all clear Stage, so inference
    // would mis-count). This keeps the machine robust: scene navigation or a self-completing guide
    // simply clears Stage and the driver re-shows after the current threshold when the player is
    // idle again — it can never permanently disarm the quest. This ITickable is the sole per-frame
    // reader of the idle clock, keeping MainQuestGuideController input-free.
    //
    // ExpandTile one-shot exception: when the active quest is an ExpandTile guide whose next
    // expansion the player cannot afford (guideService.IsExpandTileCurrencyShort), the hint fires
    // ONCE then goes quiet while the shortfall persists — nudging an idle player toward an
    // unaffordable action is noise. The latch (expandTileShortHintShown) is per-quest / in-memory,
    // so a program restart shows it once again, and it releases automatically if the player earns
    // the cost item (the affordable case falls back to normal backoff).
    public sealed class MainQuestIdleGuideDriver
        : IQuestIdleTriggerNotifier, ITickable, IInitializable, IDisposable
    {
        // 1 hour: once the doubled backoff threshold reaches this, stop auto-showing for the quest.
        private const float MaxThresholdSeconds = 3600f;

        private readonly IInputActivityService inputActivity;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;
        private readonly IReadOnlyMainQuestGuideState guideState;
        private readonly IMainQuestGuideService guideService;
        private readonly IReadOnlyGameplayInputBlockState inputBlock;
        private readonly IReadOnlyHudOverlayState overlay;
        private readonly IReadOnlyPopupPresence popups;
        private readonly Func<float> now;

        // -1 = no quest tracked yet, so the first eligible quest forces a reset.
        private int trackedQuestNo = -1;
        private float currentThreshold;
        private bool exhausted;
        private float windowStartTime;
        // True only while the CURRENTLY-shown highlight was opened by THIS driver's own fire. Gates
        // the backoff so a manually-opened-then-dismissed highlight does not double the wait.
        private bool currentShowWasAuto;
        // ExpandTile one-shot: set the first time an auto-fire happens while the active ExpandTile
        // guide's next-step currency is insufficient. While set (and still short) the driver stops
        // re-firing — an idle player can't act on an unaffordable expansion, so we nudge once then
        // go quiet. Per-quest / in-memory, so it resets on quest change and program restart (the
        // restart-shows-once-again requirement), and it does NOT gate the affordable case: if the
        // player later earns the cost item, IsExpandTileCurrencyShort() goes false and normal
        // backoff nudging resumes.
        private bool expandTileShortHintShown;

        public event Action Triggered;

        // [Inject] disambiguates for VContainer: without it the reflection injector would pick the
        // longer test constructor (9 params) and fail to resolve Func<float>.
        [Inject]
        public MainQuestIdleGuideDriver(
            IInputActivityService inputActivity,
            ITrackStore trackStore,
            ICmsProvider cms,
            IReadOnlyMainQuestGuideState guideState,
            IMainQuestGuideService guideService,
            IReadOnlyGameplayInputBlockState inputBlock,
            IReadOnlyHudOverlayState overlay,
            IReadOnlyPopupPresence popups)
            : this(inputActivity, trackStore, cms, guideState, guideService, inputBlock, overlay,
                popups, () => Time.unscaledTime)
        {
        }

        // Test seam (DI_GUIDE Rule 2): a non-DI constructor injecting a deterministic time source
        // so the idle state machine can be exercised without real wall-clock advance. VContainer
        // never picks this one (the DI ctor above is [Inject]-marked); it exists for the diagnostic
        // runner in a separate Editor assembly, hence public rather than internal.
        public MainQuestIdleGuideDriver(
            IInputActivityService inputActivity,
            ITrackStore trackStore,
            ICmsProvider cms,
            IReadOnlyMainQuestGuideState guideState,
            IMainQuestGuideService guideService,
            IReadOnlyGameplayInputBlockState inputBlock,
            IReadOnlyHudOverlayState overlay,
            IReadOnlyPopupPresence popups,
            Func<float> nowProvider)
        {
            this.inputActivity = inputActivity;
            this.trackStore = trackStore;
            this.cms = cms;
            this.guideState = guideState;
            this.guideService = guideService;
            this.inputBlock = inputBlock;
            this.overlay = overlay;
            this.popups = popups;
            this.now = nowProvider;
        }

        public void Initialize()
        {
            guideService.GuideDismissed += OnGuideDismissed;
        }

        public void Dispose()
        {
            guideService.GuideDismissed -= OnGuideDismissed;
        }

        public void Tick()
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null)
            {
                return;
            }
            int questNo = mq.No.Value;
            float t = now();

            if (questNo != trackedQuestNo)
            {
                // Per-quest reset (also the program-restart default via field init): a new quest's
                // guide starts fresh at the base threshold with a full idle window ahead of it.
                trackedQuestNo = questNo;
                currentThreshold = row.GuideTriggerIdleSec;
                exhausted = false;
                windowStartTime = t;
                currentShowWasAuto = false;
                expandTileShortHintShown = false;
            }

            if (row.GuideTriggerIdleSec < 1 || row.GuideType == EMainQuestGuideType.None)
            {
                return;
            }
            if (exhausted)
            {
                return;
            }

            bool showing = guideState.Stage.Value != MainQuestGuideStage.None;
            if (!showing)
            {
                // Nothing on screen -> a later manual open must count as NOT auto (cleared here so
                // it holds through the suppression gates too).
                currentShowWasAuto = false;
            }

            // Suppress while the player cannot act on the quest section (input blocked, quest chrome
            // hidden, or a popup covering it), or while the guide would be noise (a Production quest
            // whose target recipe is already producing) — keeping the window fresh so inactivity does
            // not accrue during suppression and a full threshold must re-elapse once it clears.
            if (inputBlock.IsShortcutBlocked.Value
                || (overlay.CurrentChrome.Value & HudChromeSet.Quest) == 0
                || popups.HasOpenPopups
                || guideService.IsIdleHintSuppressed())
            {
                windowStartTime = t;
                return;
            }

            if (showing || guideState.IsResumePending.Value)
            {
                return;
            }

            // ExpandTile one-shot gate: after we have auto-fired once while the next expansion is
            // unaffordable, stay quiet WHILE it remains unaffordable (nudging toward an action the
            // idle player can't take is noise). Keep the window fresh — like the suppression gates
            // above — so a full threshold must re-elapse if the shortfall later clears.
            if (expandTileShortHintShown && guideService.IsExpandTileCurrencyShort())
            {
                windowStartTime = t;
                return;
            }

            float idle = t - Mathf.Max(inputActivity.LastActivityTime, windowStartTime);
            if (idle >= currentThreshold)
            {
                Triggered?.Invoke();
                // Consume the window (also the retry clock for a pending/failed claim, which leaves
                // Stage == None). currentShowWasAuto records whether the fire actually opened a
                // guide highlight (InProgress) vs claimed / no-op'd (Stage stays None).
                windowStartTime = t;
                currentShowWasAuto = guideState.Stage.Value != MainQuestGuideStage.None;
                // Latch the ExpandTile one-shot: if THIS fire happened while the expansion currency
                // is short, the gate above suppresses further hints until the shortfall clears.
                if (guideService.IsExpandTileCurrencyShort())
                {
                    expandTileShortHintShown = true;
                }
            }
        }

        private void OnGuideDismissed()
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null || mq.No.Value != trackedQuestNo)
            {
                return;
            }
            if (!currentShowWasAuto)
            {
                // A manually-opened highlight the user closed does not advance the backoff.
                return;
            }
            currentThreshold *= 2f;
            if (currentThreshold >= MaxThresholdSeconds)
            {
                exhausted = true;
            }
            windowStartTime = now();
            currentShowWasAuto = false;
        }
    }
}
