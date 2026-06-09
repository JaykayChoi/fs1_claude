using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application.Presentation;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Deterministic, pure-C# diagnostics for the MQ1 fleet-arrival cinematic's cancellation
    // contract — the half of the consensus blocking fix that can be proven WITHOUT play mode.
    //
    // What this covers (mechanically, no timing windows):
    //   1. QuestPresentationPipeline.RunAsync surfaces a cancel as OperationCanceledException
    //      (the post-loop + between-steps ThrowIfCancellationRequested — "part B" of the fix).
    //      This is the guard that, combined with the binder's ForceEndCinematicToDocked
    //      TrySetCanceled, stops MainQuestFlowService.RunReadyGateAsync from opening the MQ1
    //      dialogue on the now-Ocean scene after a Home→Ocean transition mid-cinematic.
    //   2. A no-match request returns without running anything (the non-MQ1 path that keeps the
    //      existing dialogue flow byte-for-byte unchanged).
    //   3. A normal (uncancelled) matched run executes the step exactly once.
    //   4. Register/Unregister removes the step from matching (self-unregister contract).
    //
    // The OTHER halves are verified elsewhere (documented in .omc/progress.txt):
    //   - The binder TrySetCanceled-vs-TrySetResult split + the real OnDestroy/Dispose ordering
    //     race → play-mode Home→Ocean-mid-cinematic integration check (DialogueService.OpenCallCount
    //     stays flat across a real LoadOcean issued while CinematicPresentationState.IsActive).
    //   - The "cinematic actually ran" assertions (camera snapped to dock, no pop-in, HUD deferred,
    //     dialogue opened after) → play-mode counters
    //     (HomesteadMq1ArrivalCinematicRunner.CommittedCount/PlayedCount/LastDockSnapPos,
    //     HomesteadShipArrivalBinder.PopInViolationCount, DialogueService.OpenCallCount).
    //   - The pre-reveal atomic-commit rollback → code review (RollbackCommit calls the same
    //     idempotent ExitCinematicMode + DisarmCinematic primitives this run exercises end-to-end).
    //
    // Fire: Unity menu "FS1/Test/Run Mq1 Cinematic Diagnostics". Result logged as
    // "=== RunMq1CinematicDiagnostics: N passed, M failed ===" and stashed in EditorPrefs.
    public static class RunMq1CinematicDiagnostics
    {
        private const string PassedKey = "mq1cine_passed";
        private const string FailedKey = "mq1cine_failed";

        // A controllable fake step: records whether RunAsync ran, optionally matches, and can run a
        // side effect (onRun) from inside RunAsync — used to cancel the token AFTER the between-steps
        // check has already passed, isolating the pipeline's POST-loop ThrowIfCancellationRequested.
        private sealed class FakeStep : IQuestPresentationStep
        {
            private readonly bool match;
            private readonly Action onRun;

            public int RunCount;

            public FakeStep(bool match, int priority, Action onRun = null)
            {
                this.match = match;
                Priority = priority;
                this.onRun = onRun;
            }

            public int Priority { get; }

            public bool CanRun(QuestPresentationRequest request)
            {
                return match;
            }

            public UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
            {
                RunCount++;
                onRun?.Invoke();
                return UniTask.CompletedTask;
            }
        }

        [MenuItem("FS1/Test/Run Mq1 Cinematic Diagnostics")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== RunMq1CinematicDiagnostics 시작 ===");
            EditorPrefs.DeleteKey(PassedKey);
            EditorPrefs.DeleteKey(FailedKey);

            int passed = 0;
            int failed = 0;

            QuestPresentationRequest mq1Request = new QuestPresentationRequest(
                new MainQuestNo(1),
                QuestPresentationTrigger.BeforeStartDialogue,
                SceneKey.Homestead);

            // 1. Cancelled token + a matching step → OperationCanceledException.
            await Run("cancelled token surfaces OCE", async () =>
            {
                var pipeline = new QuestPresentationPipeline();
                var step = new FakeStep(match: true, priority: 100);
                pipeline.Register(step);
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                bool threw = false;
                try
                {
                    await pipeline.RunAsync(mq1Request, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    threw = true;
                }
                if (!threw)
                {
                    throw new Exception("RunAsync did not throw OperationCanceledException on a "
                        + "cancelled token — the cancel would fall through to OpenStartDialogue.");
                }
            }, () => passed++, () => failed++);

            // 2. No matching step → returns, runs nothing (non-MQ1 path unchanged).
            await Run("no-match request runs nothing", async () =>
            {
                var pipeline = new QuestPresentationPipeline();
                var step = new FakeStep(match: false, priority: 100);
                pipeline.Register(step);
                await pipeline.RunAsync(mq1Request, CancellationToken.None);
                if (step.RunCount != 0)
                {
                    throw new Exception($"a non-matching step ran ({step.RunCount}x).");
                }
            }, () => passed++, () => failed++);

            // 3. Normal matched run executes the step exactly once.
            await Run("matched run executes step once", async () =>
            {
                var pipeline = new QuestPresentationPipeline();
                var step = new FakeStep(match: true, priority: 100);
                pipeline.Register(step);
                await pipeline.RunAsync(mq1Request, CancellationToken.None);
                if (step.RunCount != 1)
                {
                    throw new Exception($"expected RunCount==1, got {step.RunCount}.");
                }
            }, () => passed++, () => failed++);

            // 4. Unregister removes the step from matching (self-unregister contract).
            await Run("unregistered step no longer runs", async () =>
            {
                var pipeline = new QuestPresentationPipeline();
                var step = new FakeStep(match: true, priority: 100);
                pipeline.Register(step);
                pipeline.Unregister(step);
                await pipeline.RunAsync(mq1Request, CancellationToken.None);
                if (step.RunCount != 0)
                {
                    throw new Exception($"an unregistered step ran ({step.RunCount}x).");
                }
            }, () => passed++, () => failed++);

            // 5. Cancel arriving AS the last step returns → isolates the POST-loop
            // ThrowIfCancellationRequested (consensus fix part B). The token is NOT pre-cancelled,
            // so the between-steps check passes; the step cancels the CTS from inside RunAsync, so
            // ONLY the post-loop check can surface the cancel. Proves a late cancel never falls
            // through to OpenStartDialogue.
            await Run("late cancel (post-loop check) surfaces OCE", async () =>
            {
                var pipeline = new QuestPresentationPipeline();
                using var cts = new CancellationTokenSource();
                var step = new FakeStep(match: true, priority: 100, onRun: () => cts.Cancel());
                pipeline.Register(step);
                bool threw = false;
                try
                {
                    await pipeline.RunAsync(mq1Request, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    threw = true;
                }
                if (step.RunCount != 1)
                {
                    throw new Exception($"step should have run once, ran {step.RunCount}x.");
                }
                if (!threw)
                {
                    throw new Exception("a cancel arriving as the last step returned did not surface "
                        + "as OCE — the post-loop ThrowIfCancellationRequested (part B) is missing.");
                }
            }, () => passed++, () => failed++);

            // 6. The homestead arrival MOTION curve (ShipApproachAnimator.CruiseDecelFraction):
            // constant-speed cruise, then a smooth deceleration to a full stop at the dock. This
            // is what makes the normal arrival and the MQ1 tutorial look identical (same cruise
            // speed + same decel zone) and the tutorial not "fast" — proved here on the pure curve,
            // independent of any play-mode timing window. r = decel/window = 0.5 is tutorial-like.
            await Run("cruise-then-decel curve: constant cruise, decel to a stop", async () =>
            {
                await UniTask.CompletedTask;
                const float r = 0.5f;
                const float dt = 0.1f;
                float f0 = FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(0f, r);
                float f1 = FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(1f, r);
                if (Mathf.Abs(f0) > 1e-4f || Mathf.Abs(f1 - 1f) > 1e-4f)
                {
                    throw new Exception($"endpoints must be 0→1, got f(0)={f0}, f(1)={f1}.");
                }
                // Cruise region t ∈ [0, 1-r]: equal time steps cover equal distance (constant speed).
                float cruiseStep = FS1.Game.World.Homestead.ShipApproachAnimator
                    .CruiseDecelFraction(dt, r) - f0;
                for (float t = dt; t <= (1f - r) - 1e-4f; t += dt)
                {
                    float step = FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(t + dt, r)
                        - FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(t, r);
                    if (Mathf.Abs(step - cruiseStep) > 1e-3f)
                    {
                        throw new Exception($"cruise not constant-speed at t={t}: {step} vs {cruiseStep}.");
                    }
                }
                // Decel region t ∈ [1-r, 1): steps strictly shrink toward 0 (decelerating to a stop).
                float prevStep = cruiseStep;
                for (float t = 1f - r; t <= 1f - dt - 1e-4f; t += dt)
                {
                    float step = FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(t + dt, r)
                        - FS1.Game.World.Homestead.ShipApproachAnimator.CruiseDecelFraction(t, r);
                    if (step > prevStep + 1e-4f)
                    {
                        throw new Exception($"not decelerating at t={t}: step {step} ≥ prev {prevStep}.");
                    }
                    prevStep = step;
                }
            }, () => passed++, () => failed++);

            string summary = $"=== RunMq1CinematicDiagnostics: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            EditorPrefs.SetInt(PassedKey, passed);
            EditorPrefs.SetInt(FailedKey, failed);
        }

        private static async UniTask Run(
            string name, Func<UniTask> body, Action onPass, Action onFail)
        {
            try
            {
                await body();
                onPass();
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail();
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }
    }
}
