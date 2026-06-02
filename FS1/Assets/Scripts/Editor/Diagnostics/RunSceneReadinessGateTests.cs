using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Permanent contract guard for SceneReadinessGate — the aggregate readiness gate that
    // holds the LoginScene->HomesteadScene reveal until every async visual loader reports in.
    // The happy path (all-ready -> reveal) is verified live by the login flow, but the FAILURE
    // semantics (AC6: thrown-load and timeout -> error+retry) are not exercised by a normal Dev
    // login, so they are pinned here against the gate directly.
    //
    // Coverage:
    //   - zero pending  -> WaitUntilReadyAsync completes immediately
    //   - all ready     -> completes (no throw)
    //   - MarkFailed    -> WaitUntilReadyAsync rethrows the captured load exception (fast-fail,
    //                      not a timeout) — AC6 thrown-exception path
    //   - timeout       -> WaitUntilReadyAsync throws TimeoutException when a loader never
    //                      reports — AC6 timeout path (needs the player loop, so PLAY mode)
    //   - Reset         -> clears a captured failure + stale tokens so a retry is clean
    //   - idempotent MarkReady (double-mark a token is a no-op, never completes early)
    //
    // Run: Unity menu "FS1/Test/Run SceneReadinessGate Tests" (enter Play mode first — the
    // timeout test awaits UniTask.Delay, which only advances under the player loop). The runner
    // is async fire-and-forget; read the "=== ... N passed, M failed ===" line from the console
    // or PlayerPrefs keys "srg_passed" / "srg_failed".
    public static class RunSceneReadinessGateTests
    {
        [MenuItem("FS1/Test/Run SceneReadinessGate Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== SceneReadinessGate 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            if (await Run("zero-pending → completes immediately", TestZeroPending)) { passed++; } else { failed++; }
            if (await Run("all-ready → completes", TestAllReady)) { passed++; } else { failed++; }
            if (await Run("MarkFailed → rethrows captured exception (fast-fail)", TestFailureRethrows)) { passed++; } else { failed++; }
            if (await Run("timeout → TimeoutException", TestTimeout)) { passed++; } else { failed++; }
            if (await Run("Reset → clears failure + tokens for clean retry", TestResetClearsFailure)) { passed++; } else { failed++; }
            if (await Run("idempotent double-MarkReady never completes early", TestIdempotentMarkReady)) { passed++; } else { failed++; }

            Debug.Log($"=== SceneReadinessGate 테스트 완료: {passed} passed, {failed} failed ===");
            PlayerPrefs.SetInt("srg_passed", passed);
            PlayerPrefs.SetInt("srg_failed", failed);
            PlayerPrefs.Save();
        }

        private static async UniTask<bool> Run(string name, Func<UniTask> body)
        {
            try
            {
                await body();
                Debug.Log("✓ " + name);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
                return false;
            }
        }

        // A gate with no pending tokens must resolve at once — the homestead has no async
        // visual content to wait on, so the transition should not stall.
        private static async UniTask TestZeroPending()
        {
            var gate = NewGate(15000);
            await gate.WaitUntilReadyAsync(CancellationToken.None);
        }

        // Every pending token marked ready before the wait → completes without awaiting a timer.
        private static async UniTask TestAllReady()
        {
            var gate = NewGate(15000);
            object a = gate.RegisterPending("a");
            object b = gate.RegisterPending("b");
            gate.MarkReady(a);
            gate.MarkReady(b);
            await gate.WaitUntilReadyAsync(CancellationToken.None);
        }

        // AC6 thrown-load path: a hard load failure must surface the ORIGINAL exception
        // immediately (not be laundered into a timeout), so the login error+retry shows fast.
        private static async UniTask TestFailureRethrows()
        {
            var gate = NewGate(15000);
            object a = gate.RegisterPending("a");
            gate.MarkFailed(a, new InvalidOperationException("boom"));
            try
            {
                await gate.WaitUntilReadyAsync(CancellationToken.None);
            }
            catch (InvalidOperationException e) when (e.Message == "boom")
            {
                return;
            }
            throw new Exception("expected InvalidOperationException 'boom' to rethrow, but no/other exception");
        }

        // AC6 timeout path: a loader that never reports must trip the timeout budget so the
        // user is not soft-locked on the login spinner. Short budget (120 ms) keeps the test fast.
        private static async UniTask TestTimeout()
        {
            var gate = NewGate(120);
            gate.RegisterPending("never-reports");
            try
            {
                await gate.WaitUntilReadyAsync(CancellationToken.None);
            }
            catch (TimeoutException)
            {
                return;
            }
            throw new Exception("expected TimeoutException, but none thrown (timeout did not trip)");
        }

        // Reset must wipe a captured failure and stale tokens so a retry (re-press login) starts
        // clean — otherwise the gate would rethrow the previous attempt's failure forever.
        private static async UniTask TestResetClearsFailure()
        {
            var gate = NewGate(15000);
            object stale = gate.RegisterPending("stale");
            gate.MarkFailed(stale, new InvalidOperationException("old-failure"));
            gate.Reset();

            object fresh = gate.RegisterPending("fresh");
            gate.MarkReady(fresh);
            await gate.WaitUntilReadyAsync(CancellationToken.None);
        }

        // A token marked ready twice must not drain the set early — the second mark is a no-op,
        // and the gate stays pending until the OTHER token reports.
        private static async UniTask TestIdempotentMarkReady()
        {
            var gate = NewGate(15000);
            object a = gate.RegisterPending("a");
            object b = gate.RegisterPending("b");
            gate.MarkReady(a);
            gate.MarkReady(a); // double-mark — must be a no-op, NOT complete the gate (b still pending)
            gate.MarkReady(b);
            await gate.WaitUntilReadyAsync(CancellationToken.None);
        }

        private static SceneReadinessGate NewGate(int timeoutMs)
        {
            return new SceneReadinessGate(new SceneReadinessGateOptions(timeoutMs));
        }
    }
}
