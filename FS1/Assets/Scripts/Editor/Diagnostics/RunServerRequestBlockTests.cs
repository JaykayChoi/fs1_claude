using System;
using System.Collections.Generic;
using FS1.Backend.Blocking;
using FS1.Models.Application;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only test runner for the PURE REGISTRY of the global server-request
    // input blocker. Run via menu "FS1/Test/Run ServerRequestBlockTests" or:
    //   unity-cli menu "FS1/Test/Run ServerRequestBlockTests" --ignore-version-mismatch
    // ✗ entries are LogError so `unity-cli console --type error` reflects failures.
    //
    // SCOPE: this runner exercises ONLY the param-pure registry math —
    // RemoveExpired cutoff, idempotent Unregister, concurrent count->0, and the
    // exemption set. It has NO live container / PlayerLoop, so it canNOT prove the
    // service's Time.unscaledTime source, the IsBlocked->overlay/keys wiring, the
    // show-delay/fade, or Stage-2 — those are play-mode only (see the plan's
    // Verification Steps).
    public static class RunServerRequestBlockTests
    {
        [MenuItem("FS1/Test/Run ServerRequestBlockTests")]
        public static void RunAllTests()
        {
            Debug.Log("=== ServerRequestBlock 테스트 시작 ===");

            int passed = 0;
            int failed = 0;

            Run("fresh registry: IsBlocked false, count 0",
                TestFreshIsUnblocked, ref passed, ref failed);
            Run("Register flips IsBlocked true and mints positive monotonic ids",
                TestRegisterFlipsBlocked, ref passed, ref failed);
            Run("5 concurrent: blocked until ALL unregister (count->0), not the first",
                TestConcurrentCountToZero, ref passed, ref failed);
            Run("Unregister is idempotent (double remove no-ops, never negative)",
                TestIdempotentUnregister, ref passed, ref failed);
            Run("late response after expiry no-ops on Unregister",
                TestLateResponseAfterExpiryNoOps, ref passed, ref failed);
            Run("RemoveExpired cutoff math: only entries at/before cutoff removed",
                TestRemoveExpiredCutoff, ref passed, ref failed);
            Run("RemoveExpired reports the expired labels",
                TestRemoveExpiredReportsLabels, ref passed, ref failed);
            Run("AnyStartedAtOrBefore drives the Stage-2 mark",
                TestAnyStartedAtOrBefore, ref passed, ref failed);
            Run("exemptions: only the six label-(b) routes are exempt",
                TestExemptions, ref passed, ref failed);

            Debug.Log($"=== ServerRequestBlock 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message);
            }
        }

        private static void TestFreshIsUnblocked()
        {
            var state = new ServerRequestBlockState();
            AssertTrue(!state.IsBlocked.Value, "fresh registry must be unblocked");
            AssertTrue(state.InFlightCount == 0, "fresh registry count must be 0");
        }

        private static void TestRegisterFlipsBlocked()
        {
            var state = new ServerRequestBlockState();
            long a = state.Register("Facility.Move", 0f);
            long b = state.Register("Facility.Buy", 0f);

            AssertTrue(a >= 1, $"first minted id must be >= 1, got {a}");
            AssertTrue(b > a, $"ids must be monotonically increasing, a={a} b={b}");
            AssertTrue(state.IsBlocked.Value, "IsBlocked must be true while registered");
            AssertTrue(state.InFlightCount == 2, $"count must be 2, got {state.InFlightCount}");
        }

        // The cardinal "block until ALL respond" rule: with 5 in flight, removing
        // 4 keeps the block up; only the 5th unregister drops it.
        private static void TestConcurrentCountToZero()
        {
            var state = new ServerRequestBlockState();
            var ids = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                ids.Add(state.Register("Route" + i, 0f));
            }

            AssertTrue(state.IsBlocked.Value, "blocked with 5 in flight");

            for (int i = 0; i < 4; i++)
            {
                state.Unregister(ids[i]);
            }

            AssertTrue(state.IsBlocked.Value, "still blocked with 1 of 5 remaining");
            AssertTrue(state.InFlightCount == 1, $"count must be 1, got {state.InFlightCount}");

            state.Unregister(ids[4]);
            AssertTrue(!state.IsBlocked.Value, "unblocked only after the last unregister");
            AssertTrue(state.InFlightCount == 0, "count must be 0 after all removed");
        }

        private static void TestIdempotentUnregister()
        {
            var state = new ServerRequestBlockState();
            long id = state.Register("Mail.Read", 0f);

            AssertTrue(state.Unregister(id), "first unregister returns true");
            AssertTrue(!state.Unregister(id), "second unregister of same id returns false");
            AssertTrue(state.InFlightCount == 0, "count stays 0, never negative");
            AssertTrue(!state.IsBlocked.Value, "still unblocked after redundant unregister");

            // Unregistering an id that was never minted is also a safe no-op.
            AssertTrue(!state.Unregister(99999L), "unknown id unregister returns false");
            AssertTrue(state.InFlightCount == 0, "unknown id unregister leaves count 0");
        }

        // A request that the 15s watchdog already expired, then whose real
        // response finally lands: the late Unregister(id) must find nothing and
        // do nothing — no re-block, no negative count.
        private static void TestLateResponseAfterExpiryNoOps()
        {
            var state = new ServerRequestBlockState();
            long hung = state.Register("Trade.BuyGoods", startSec: 0f);
            long fresh = state.Register("Trade.BuyGoods", startSec: 14f);

            // Watchdog at now=16s, timeout 15s -> cutoff=1s. Only the hung one
            // (start 0 <= 1) expires; the fresh one (start 14 > 1) survives.
            int removed = state.RemoveExpired(cutoffSec: 1f, expiredLabels: null);
            AssertTrue(removed == 1, $"exactly the hung entry expires, removed={removed}");
            AssertTrue(state.IsBlocked.Value, "still blocked by the surviving fresh request");

            // The hung request's real response arrives late -> no-op.
            AssertTrue(!state.Unregister(hung), "late response on expired id no-ops");
            AssertTrue(state.InFlightCount == 1, "still exactly the fresh request in flight");

            // The fresh one completes normally.
            AssertTrue(state.Unregister(fresh), "fresh request unregisters normally");
            AssertTrue(!state.IsBlocked.Value, "unblocked after the survivor completes");
        }

        private static void TestRemoveExpiredCutoff()
        {
            var state = new ServerRequestBlockState();
            state.Register("a", startSec: 0f);
            state.Register("b", startSec: 5f);
            state.Register("c", startSec: 10f);

            // cutoff 5 -> entries with start <= 5 expire (a and b); c survives.
            int removed = state.RemoveExpired(cutoffSec: 5f, expiredLabels: null);
            AssertTrue(removed == 2, $"a and b (start<=5) expire, removed={removed}");
            AssertTrue(state.InFlightCount == 1, $"only c survives, count={state.InFlightCount}");

            // Nothing left at/before a cutoff below c's start.
            int removed2 = state.RemoveExpired(cutoffSec: 9f, expiredLabels: null);
            AssertTrue(removed2 == 0, $"c (start 10) not yet expired at cutoff 9, removed={removed2}");

            int removed3 = state.RemoveExpired(cutoffSec: 10f, expiredLabels: null);
            AssertTrue(removed3 == 1, $"c expires exactly at cutoff==start, removed={removed3}");
            AssertTrue(state.InFlightCount == 0, "all expired");
        }

        private static void TestRemoveExpiredReportsLabels()
        {
            var state = new ServerRequestBlockState();
            state.Register("Facility.Move", startSec: 0f);
            state.Register("Mail.Receive", startSec: 0f);
            state.Register("Trade.BuyGoods", startSec: 100f);

            var labels = new List<string>();
            int removed = state.RemoveExpired(cutoffSec: 1f, expiredLabels: labels);

            AssertTrue(removed == 2, $"two stale entries expire, removed={removed}");
            AssertTrue(labels.Count == 2, $"two labels reported, got {labels.Count}");
            AssertTrue(labels.Contains("Facility.Move"), "reports Facility.Move");
            AssertTrue(labels.Contains("Mail.Receive"), "reports Mail.Receive");
            AssertTrue(!labels.Contains("Trade.BuyGoods"), "does not report the survivor");
        }

        private static void TestAnyStartedAtOrBefore()
        {
            var state = new ServerRequestBlockState();
            state.Register("x", startSec: 10f);

            AssertTrue(!state.AnyStartedAtOrBefore(9f),
                "no entry at/before 9s (start 10) -> Stage-2 not yet armed");
            AssertTrue(state.AnyStartedAtOrBefore(10f),
                "entry at exactly the cutoff counts -> Stage-2 arms");
            AssertTrue(state.AnyStartedAtOrBefore(11f),
                "entry before the cutoff counts");
        }

        private static void TestExemptions()
        {
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.TradeGetPortStatus),
                "Trade.GetPortStatus is exempt");
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.MailRefreshStatus),
                "Mail.RefreshStatus is exempt");
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.PortReqPortStatus),
                "Port.ReqPortStatus is exempt");
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.PortReqCrewPortStatus),
                "Port.ReqCrewPortStatus is exempt");
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.FleetPath),
                "Fleet.Path is exempt");
            AssertTrue(ServerRequestExemptions.IsExempt(ServerRequestExemptions.FleetArrive),
                "Fleet.Arrive is exempt");

            // Blocking routes must NOT be exempt.
            AssertTrue(!ServerRequestExemptions.IsExempt("Trade.BuyGoods"), "Trade.BuyGoods blocks");
            AssertTrue(!ServerRequestExemptions.IsExempt("Fleet.Target"), "Fleet.Target blocks");
            AssertTrue(!ServerRequestExemptions.IsExempt("Facility.Move"), "Facility.Move blocks");
            AssertTrue(!ServerRequestExemptions.IsExempt(""), "empty label is not exempt");
        }

        private static void AssertTrue(bool condition, string msg)
        {
            if (!condition)
            {
                throw new InvalidOperationException("assertion failed: " + msg);
            }
        }
    }
}
