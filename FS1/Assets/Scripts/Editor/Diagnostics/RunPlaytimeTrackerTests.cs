#if FS1_INCLUDE_LOCALBACKEND
using System;
using FS1.Backend.Local;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Pure-logic verification of PlaytimeAccumulator — the active-seconds accounting behind
    // PlaytimeTracker. Driven with synthetic realtime/active inputs (no Unity callbacks), so
    // it deterministically covers the segment math the save-DB runner cannot reach: inactive
    // gaps excluded, fractional carry across flushes, the pause/stall clamp, no-op Consume,
    // and reset-on-save-switch.
    //
    // Synchronous (the accumulator is pure C#, no async / SQLite), so unlike the
    // RunLocal*Tests it touches no shared async pool and needs no DrainAndResetPool.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Playtime Tracker Tests".
    public static class RunPlaytimeTrackerTests
    {
        private const string ResultKey = "FS1.Test.RunPlaytimeTrackerTests.Result";
        private const double Eps = 1e-6;

        [MenuItem("FS1/Test/Run Playtime Tracker Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== PlaytimeTracker 테스트 시작 ===");
            int passed = 0;
            int failed = 0;
            PlayerPrefs.DeleteKey(ResultKey);

            Run("활성 구간 누적 + whole-second flush + 소수 carry",
                TestAccumulateAndFractionalCarry, ref passed, ref failed);
            Run("비활성 구간(포커스/씬) 시간 미집계",
                TestInactiveGapsExcluded, ref passed, ref failed);
            Run("일시정지/스톨 갭은 clamp 되어 과집계 방지",
                TestPauseGapClamped, ref passed, ref failed);
            Run("Consume: 잔여 소수 유지 + 음수/0 no-op",
                TestConsumeAndNoop, ref passed, ref failed);
            Run("Reset: 잔여 + 세그먼트 제거 후 새 세그먼트",
                TestReset, ref passed, ref failed);

            string summary = $"=== PlaytimeTracker 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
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
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static void TestAccumulateAndFractionalCarry()
        {
            var acc = new PlaytimeAccumulator(maxSampleDeltaSeconds: 2.0);

            // First active sample only seeds the segment (no time yet).
            acc.Sample(true, 100.0);
            // 1.5s of active play across small steps.
            acc.Sample(true, 100.5);
            acc.Sample(true, 101.5);
            ExpectApprox(acc.UnflushedSeconds, 1.5, "unflushed after 1.5s active");

            long whole = acc.PeekWholeSeconds();
            if (whole != 1L)
            {
                throw new Exception($"PeekWholeSeconds={whole}, want 1");
            }
            acc.Consume(whole);
            ExpectApprox(acc.UnflushedSeconds, 0.5, "fractional carry after Consume(1)");

            // 0.5 carry + another 0.5s active reaches a whole second again.
            acc.Sample(true, 102.0);
            ExpectApprox(acc.UnflushedSeconds, 1.0, "carry 0.5 + 0.5 = 1.0");
            if (acc.PeekWholeSeconds() != 1L)
            {
                throw new Exception("expected 1 whole second after carry");
            }
        }

        private static void TestInactiveGapsExcluded()
        {
            // Disable the clamp for this test so the only exclusion under test is the
            // inactive-segment logic, not the pause clamp.
            var acc = new PlaytimeAccumulator(maxSampleDeltaSeconds: 1000.0);

            acc.Sample(true, 10.0);
            acc.Sample(true, 11.0);     // +1s active
            acc.Sample(false, 11.5);    // go inactive — closes the segment
            acc.Sample(false, 50.0);    // long inactive gap — NOT counted
            acc.Sample(true, 50.0);     // re-activate — fresh segment, no bridge over the gap
            acc.Sample(true, 51.0);     // +1s active
            ExpectApprox(acc.UnflushedSeconds, 2.0, "only the two 1s active spans counted");
        }

        private static void TestPauseGapClamped()
        {
            var acc = new PlaytimeAccumulator(maxSampleDeltaSeconds: 2.0);

            acc.Sample(true, 0.0);
            // A 30s gap between two ACTIVE samples (missed focus callback / hard stall).
            acc.Sample(true, 30.0);
            ExpectApprox(acc.UnflushedSeconds, 2.0, "30s active gap clamped to 2s");
        }

        private static void TestConsumeAndNoop()
        {
            var acc = new PlaytimeAccumulator(maxSampleDeltaSeconds: 1000.0);

            acc.Sample(true, 0.0);
            acc.Sample(true, 2.5);
            acc.Consume(0L);    // no-op
            acc.Consume(-3L);   // no-op
            ExpectApprox(acc.UnflushedSeconds, 2.5, "non-positive Consume is a no-op");
            acc.Consume(2L);
            ExpectApprox(acc.UnflushedSeconds, 0.5, "Consume(2) leaves 0.5");
        }

        private static void TestReset()
        {
            var acc = new PlaytimeAccumulator(maxSampleDeltaSeconds: 1000.0);

            acc.Sample(true, 0.0);
            acc.Sample(true, 5.0);
            acc.Reset();
            ExpectApprox(acc.UnflushedSeconds, 0.0, "Reset clears unflushed");

            // After Reset the next active sample seeds a fresh segment (no bridge from before).
            acc.Sample(true, 100.0);
            acc.Sample(true, 101.0);
            ExpectApprox(acc.UnflushedSeconds, 1.0, "fresh segment after Reset");
        }

        private static void ExpectApprox(double actual, double expected, string what)
        {
            if (Math.Abs(actual - expected) > Eps)
            {
                throw new Exception($"{what}: got {actual}, want {expected}");
            }
        }
    }
}
#endif
