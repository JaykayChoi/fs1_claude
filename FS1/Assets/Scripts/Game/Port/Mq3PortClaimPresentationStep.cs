using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using VContainer.Unity;

namespace FS1.Game.Port
{
    // MQ3-final guided step — PORT HALF (CLIENT_RULE §13). Structural twin of the single-stage
    // Mq3SailPresentationStep; copy that file's contract. This is the LAST leg of MQ3: after the
    // fleet arrives at the foreign port (마데이라) the Ocean scene unloads → PortScene loads, and
    // MQ3's ArrivePort condition is met (reward-claimable, still Rewarded=false, State InProgress).
    //
    // Single stage: PortClaimReward. The step highlights the HUD quest section (main-hud__quest) and
    // blocks every other input so the player can only claim the MQ3 arrival reward there. It targets
    // the SAME element as MQ1/MQ2's ClaimReward but is a DISTINCT stage value on purpose: the MQ1/MQ2
    // Homestead steps clear the stage on their Dispose-on-unload backstop when it equals one of THEIR
    // stages, and the Port claim is set WHILE Homestead is unloading on the Homestead→Port handoff —
    // so reusing ClaimReward would let that Dispose stomp this stage to None. See TutorialGuideStage.
    //
    // TERMINAL: the loop exits on !IsQuestActive (MQ3 became Rewarded after the claim — the normal
    // success path) OR ct (the Port scene unloads, OnSceneExited(Port) cancels the cts). The finally
    // releases the blocker key and clears the guide on EVERY path; Dispose repeats the same
    // idempotent cleanup as the scene-teardown backstop.
    //
    // BLOCKER PROFILE: the quest section is a HUD element; the overlay mask gates the click. Block
    // all 6 input types under one key (like MQ1's ClaimReward stage). The sibling Port HUD buttons
    // (출항소→Ocean, 교역소, 총독부) fall outside the ClaimReward hole and are swallowed by the dim
    // strips, so the player cannot leave the port mid-claim.
    //
    // Progress is quest state itself (MQ3 Ready/InProgress, not Rewarded) — no tutorial-seen flag,
    // per §13. CMS-free in its loop (the target port is the Ocean half's concern, already arrived).
    public sealed class Mq3PortClaimPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        // One key for all blocker types — multi-key pattern; coexists with the keys the underlying
        // flows set on their own.
        private const string BlockerKey = "MainQuest3PortClaim";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        public Mq3PortClaimPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            ITrackStore trackStore)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.trackStore = trackStore;
        }

        public int Priority => 100;

        public void Initialize()
        {
            pipeline.Register(this);
        }

        public void Dispose()
        {
            pipeline.Unregister(this);
            // Scene-teardown backstop: the in-flight loop is cancelled by the service cts whose OCE
            // runs the loop's own finally — but teardown order is not guaranteed, so repeat the
            // idempotent cleanup here too.
            ReleaseGuide();
        }

        // Quest-state-only gate (CMS-free): AfterStartDialogue, Port, MQ3, not already running, and
        // MQ3 in its guidable (reward-claimable) window.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Port
                && request.QuestNo.Value == MainQuestNos.SailToPort
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            await RunGuideLoopAsync(ct);
        }

        // Public seam for an editor diagnostic: this loop touches no CMS and only the track store, so
        // a test can drive it with a fake store.
        public async UniTask RunGuideLoopAsync(CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // End when MQ3 leaves the guidable window — the normal exit is the claim flipping
                    // Rewarded=true (handled here), with the ct as the scene-unload backstop.
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    // Single stage. Blockers BEFORE the stage publish, synchronously before the first
                    // await — the caller fires this on the Port-ready / dialogue-close callstack, so
                    // there is no input-leak frame.
                    ApplyBlockers();
                    guideState.SetStage(TutorialGuideStage.PortClaimReward);

                    // Wait until MQ3 leaves its window (claim → Rewarded) OR the scene exits (ct).
                    await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: ct);
                }
            }
            finally
            {
                isRunning = false;
                ReleaseGuide();
            }
        }

        // MQ3 in a guidable state: Ready (accept in flight) or InProgress, never Rewarded. After
        // ArrivePort completes, MQ3 stays InProgress (the server never writes Complete for a tracked
        // quest) and reward-claimable until the claim flips Rewarded=true.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.SailToPort
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Stage blocker profile. The quest section is a HUD element gated by the overlay mask; block
        // all 6 input types under one key (MQ1's ClaimReward-stage profile).
        private void ApplyBlockers()
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(BlockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Releases this step's
        // input blockers (per-key, always safe) and clears the SHARED guide stage ONLY while this
        // step still owns it (ClaimReward) — so a scene-teardown Dispose never stomps the MQ4 inn
        // step's stage on the in-Port handoff.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            if (guideState.Stage.Value == TutorialGuideStage.PortClaimReward)
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }
    }
}
