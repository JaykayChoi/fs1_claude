#if FS1_INCLUDE_LOCALBACKEND
using FS1.Backend.Local;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Parity test for LocalFacilityBackend.SettleBoosted — the C# mirror of the go settleBoosted
    // (the friend-help −10% boost primitive, ADR A′). Every case asserts the SAME (cycles,
    // newStart−start) values the go TestSettleBoosted asserts, so a mismatch is a real go↔localbackend
    // parity break (not a localbackend-only regression). Pure static integer math — no DB, no async —
    // so it runs synchronously straight off the menu. durationSec=100 ⇒ boosted 90s (reduction 100‰).
    public static class RunLocalFriendBoostTests
    {
        private const long Start = 1_000_000;
        private const int Dur = 100;

        private static long Off(long sec) => Start + sec;

        [MenuItem("FS1/Test/Run LocalFriendBoost Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== LocalFriendBoost 파리티 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            void Check(string name, (int cycles, long newStartUnixSec) got, int wantCycles, long wantNewStart)
            {
                if (got.cycles == wantCycles && got.newStartUnixSec == wantNewStart)
                {
                    passed++;
                    Debug.Log($"✓ {name}");
                }
                else
                {
                    failed++;
                    Debug.LogError(
                        $"✗ {name}: got (cycles={got.cycles}, newStart+{got.newStartUnixSec - Start}), " +
                        $"want (cycles={wantCycles}, newStart+{wantNewStart - Start})");
                }
            }

            // 1. No boost window ⇒ ComputeTimeCount + classic constant advance.
            Check("no-boost", LocalFacilityBackend.SettleBoosted(Start, Dur, 0, 0, Off(550)), 5, Off(500));
            // 2. Whole span inside the window ⇒ every cycle boosted (90s).
            Check("full-boost", LocalFacilityBackend.SettleBoosted(Start, Dur, Start, Start + 10000, Off(550)), 6, Off(540));
            // 3. Retroactive-boost prevention: boost starts 300s after producing_start.
            Check("retro-prevention", LocalFacilityBackend.SettleBoosted(Start, Dur, Start + 300, Start + 10000, Off(550)), 5, Off(480));
            // 4. Offline straddle: window ends mid-span.
            var straddle = LocalFacilityBackend.SettleBoosted(Start, Dur, Start, Start + 200, Off(550));
            Check("straddle", straddle, 5, Off(470));
            // 5. Zero drift: re-settle from the returned newStart ⇒ 0 additional cycles.
            Check("zero-drift", LocalFacilityBackend.SettleBoosted(straddle.newStartUnixSec, Dur, Start, Start + 200, Off(550)), 0, Off(470));
            // 6. Boost entirely in the future ⇒ all normal.
            Check("future-boost", LocalFacilityBackend.SettleBoosted(Start, Dur, Start + 100000, Start + 200000, Off(550)), 5, Off(500));
            // 7. Boost already expired ⇒ all normal.
            Check("expired-boost", LocalFacilityBackend.SettleBoosted(Start, Dur, Start - 1000, Start - 500, Off(550)), 5, Off(500));
            // 8. Degenerate guards.
            Check("zero-start", LocalFacilityBackend.SettleBoosted(0, Dur, 0, 0, Off(550)), 0, 0);
            Check("zero-duration", LocalFacilityBackend.SettleBoosted(Start, 0, 0, 0, Off(550)), 0, Start);
            Check("now==start", LocalFacilityBackend.SettleBoosted(Start, Dur, 0, 0, Start), 0, Start);

            string summary = $"=== {passed} passed, {failed} failed ===";
            if (failed > 0)
            {
                Debug.LogError(summary);
            }
            else
            {
                Debug.Log(summary);
            }
        }
    }
}
#endif
