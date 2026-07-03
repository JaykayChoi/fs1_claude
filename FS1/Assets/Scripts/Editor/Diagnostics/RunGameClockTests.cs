using System;
using FS1.Network.Core;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only test runner for GameClock. Run via menu
    // "FS1/Test/Run GameClock Tests" or programmatically:
    //   unity-cli exec "FS1.Editor.Diagnostics.RunGameClockTests.RunAllTests();"
    // ✗ entries are LogError so `unity-cli console --type error` reflects
    // test failures.
    public static class RunGameClockTests
    {
        [MenuItem("FS1/Test/Run GameClock Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== GameClock 테스트 시작 ===");

            int passed = 0;
            int failed = 0;

            Run("pre-init: GetUnixSec returns local time, IsInitialized false",
                TestPreInitReturnsLocal, ref passed, ref failed);
            Run("after UpdateFromServerSec: GetUnixSec follows server, IsInitialized true",
                TestUpdateAlignsToServer, ref passed, ref failed);
            Run("newest write wins (clock may move backward)",
                TestNewestWriteWins, ref passed, ref failed);
            Run("GetDateTimeOffset agrees with GetUnixSec",
                TestDateTimeOffsetRoundTrip, ref passed, ref failed);

            Debug.Log($"=== GameClock 테스트 완료: {passed} passed, {failed} failed ===");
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

        // Before any UpdateFromServerSec, the clock falls back to local
        // Unix seconds (diff defaults to 0) and IsInitialized is false.
        // The contract lets pre-Login code paths read time without crashing,
        // accepting whatever the device clock says.
        private static void TestPreInitReturnsLocal()
        {
            var clock = new GameClock();
            AssertTrue(!clock.IsInitialized, "IsInitialized must be false before any update");

            long local = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long got = clock.GetUnixSec();
            // Allow ±2s slack to absorb test-thread scheduling between the
            // two UtcNow reads.
            AssertTrue(Math.Abs(got - local) <= 2,
                $"pre-init GetUnixSec should be ~local, got={got} local={local}");
        }

        // After feeding a go server time that is 1 hour ahead of local, the
        // clock should report ~serverSec on the next read (with main-thread
        // slack tolerance). Also confirms IsInitialized flips.
        private static void TestUpdateAlignsToServer()
        {
            var clock = new GameClock();
            long local = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long fakeServer = local + 3600;

            clock.UpdateFromServerSec(fakeServer);

            AssertTrue(clock.IsInitialized, "IsInitialized must flip true after first update");

            long got = clock.GetUnixSec();
            AssertTrue(Math.Abs(got - fakeServer) <= 2,
                $"GetUnixSec should track server, got={got} fakeServer={fakeServer}");
        }

        // The spec rejected smoothing/rolling-minimum in favor of
        // newest-write-wins, even if that means the clock can step backward
        // (NTP correction, container restart, leap second). This test pins
        // that behavior so a future "let's add smoothing" refactor must
        // explicitly retire the test.
        private static void TestNewestWriteWins()
        {
            var clock = new GameClock();
            long local = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            clock.UpdateFromServerSec(local + 10_000);
            long forward = clock.GetUnixSec();

            clock.UpdateFromServerSec(local - 10_000);
            long backward = clock.GetUnixSec();

            AssertTrue(backward < forward,
                $"newest update must overwrite even when it moves clock back; forward={forward} backward={backward}");
            AssertTrue(Math.Abs(backward - (local - 10_000)) <= 2,
                $"after backward update GetUnixSec should follow newest server, got={backward}");
        }

        // GetDateTimeOffset is documented to derive from GetUnixSec via
        // DateTimeOffset.FromUnixTimeSeconds, so the two views must agree
        // up to the quantum of one second (the round-trip discards sub-
        // second precision).
        private static void TestDateTimeOffsetRoundTrip()
        {
            var clock = new GameClock();
            long local = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            clock.UpdateFromServerSec(local + 42);

            long viaSec = clock.GetUnixSec();
            long viaDto = clock.GetDateTimeOffset().ToUnixTimeSeconds();
            AssertTrue(Math.Abs(viaSec - viaDto) <= 1,
                $"GetDateTimeOffset must match GetUnixSec within 1s, viaSec={viaSec} viaDto={viaDto}");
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
