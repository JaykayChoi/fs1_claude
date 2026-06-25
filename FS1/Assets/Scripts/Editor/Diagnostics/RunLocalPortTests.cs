#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Local;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor diagnostics for the localbackend Port inn-generation algorithm (LocalPortModel) — the
    // localbackend mirror of the go server genv/port.go createPortInn, asserted ALGORITHM-IDENTICAL to
    // the server's port_inn_gen_test.go (the server's 8 genv tests). Pure (no DB), so it runs
    // synchronously from the menu without play mode and never touches the SQLite async pool.
    //
    // The crew/hire DB path + the DI wiring are verified separately: the migration
    // (Run SaveMigration Tests), the container build (Run Boot DI Smoke — asserts the port triad
    // resolves), and the equivalent server hire tx (lobbyd crew_hire_pipeline_test.go, 3 passing
    // route tests on the real DB) which the localbackend tx reuses the same DeductStack /
    // InsertCrewForGrant primitives as.
    public static class RunLocalPortTests
    {
        private const int DirtyNone = 0;
        private const int DirtyInsert = 1;
        private const int DirtyUpdate = 2;
        private const long Reset = 2L * 3600L; // CrewPortResetCycleHours.Value (2) * 3600

        private static int passed;
        private static int failed;

        [MenuItem("FS1/Test/Run LocalPort Tests")]
        public static void Run()
        {
            passed = 0;
            failed = 0;
            Debug.Log("=== LocalPort 테스트 시작 ===");

            PicksThreeDistinct();
            RemovesOwned();
            EmptyWhenAllOwned();
            RegionFewerThanThree();
            CrossPortDedupAndSelfExclusion();
            ExpiryBoundary();
            PeekPurityAndValidity();
            ForceTutorialInnForcesAndResets();

            string summary = $"=== LocalPort 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetInt("FS1.Test.RunLocalPortTests.Passed", passed);
            PlayerPrefs.SetInt("FS1.Test.RunLocalPortTests.Failed", failed);
            PlayerPrefs.Save();
        }

        private static Func<int, bool> OwnedSet(params int[] owned)
        {
            var set = new HashSet<int>(owned);
            return no => set.Contains(no);
        }

        private static Func<int, bool> NoneOwned() => _ => false;

        // 5-candidate region, nothing owned, no other ports → exactly 3 distinct from the region.
        private static void PicksThreeDistinct()
        {
            var m = new LocalPortModel();
            IReadOnlyList<int> crews =
                m.RefreshInnCrewsForTest(1, 1000, new[] { 11, 12, 13, 14, 15 }, NoneOwned(), out int dirty);
            var allowed = new HashSet<int> { 11, 12, 13, 14, 15 };
            bool ok = dirty == DirtyInsert && crews.Count == 3 && AllDistinctIn(crews, allowed);
            Check(ok, "pick 3 distinct from region", $"got dirty={dirty} crews=[{Join(crews)}]");
        }

        private static void RemovesOwned()
        {
            var m = new LocalPortModel();
            IReadOnlyList<int> crews =
                m.RefreshInnCrewsForTest(1, 1000, new[] { 21, 22, 23 }, OwnedSet(22), out _);
            bool ok = crews.Count == 2 && !Contains(crews, 22);
            Check(ok, "owned crew filtered out", $"got [{Join(crews)}]");
        }

        private static void EmptyWhenAllOwned()
        {
            var m = new LocalPortModel();
            IReadOnlyList<int> crews =
                m.RefreshInnCrewsForTest(1, 1000, new[] { 31, 32, 33 }, OwnedSet(31, 32, 33), out _);
            Check(crews.Count == 0, "empty inn when all owned", $"got [{Join(crews)}]");
        }

        // ForceTutorialInn forces [CrewNoTutorial] with inn_updated 0, is idempotent on re-force,
        // and overwrites a previously-populated inn (the localbackend mirror of the go server tutorial path).
        private static void ForceTutorialInnForcesAndResets()
        {
            int tut = FS1.Cms.CrewNoTutorial.Value;
            var m = new LocalPortModel();

            var first = m.ForceTutorialInnForTest(1);
            bool forced = first.Crews.Count == 1 && first.Crews[0] == tut
                && first.UpdatedSec == 0 && first.Dirty == DirtyInsert;
            Check(forced, "tutorial forces [CrewNoTutorial], inn_updated 0",
                $"got dirty={first.Dirty} crews=[{Join(first.Crews)}] updated={first.UpdatedSec}");

            var second = m.ForceTutorialInnForTest(1);
            Check(second.Dirty == DirtyNone, "re-force tutorial is a no-op", $"got dirty={second.Dirty}");

            // A populated normal inn at port 2 is overwritten by the tutorial force (Update).
            m.RefreshInnCrewsForTest(2, 1000, new[] { 71, 72, 73 }, NoneOwned(), out _);
            var third = m.ForceTutorialInnForTest(2);
            bool over = third.Crews.Count == 1 && third.Crews[0] == tut
                && third.UpdatedSec == 0 && third.Dirty == DirtyUpdate;
            Check(over, "tutorial overwrites a populated inn (Update)",
                $"got dirty={third.Dirty} crews=[{Join(third.Crews)}] updated={third.UpdatedSec}");
        }

        private static void RegionFewerThanThree()
        {
            var m = new LocalPortModel();
            IReadOnlyList<int> crews =
                m.RefreshInnCrewsForTest(1, 1000, new[] { 41, 42 }, NoneOwned(), out _);
            Check(crews.Count == 2, "region < 3 yields at most that many", $"got [{Join(crews)}]");
        }

        // Port A holds a valid inn {51,52,53}; refreshing B (same region) excludes all → empty.
        // Then expire A and refresh A — self-exclusion means A regenerates the full 3.
        private static void CrossPortDedupAndSelfExclusion()
        {
            var m = new LocalPortModel();
            int[] region = { 51, 52, 53 };

            // Seed port A as a valid inn via a load row (so it is present + valid at t=1000).
            m.LoadFrom(new[]
            {
                new PortRow
                {
                    PortNo = 1, InnUpdatedUnixSec = 1000,
                    InnCrewNo1 = 51, InnCrewNo2 = 52, InnCrewNo3 = 53,
                },
            }, null);

            // Refresh port B (2) at t=1000 — all of B's picks are at the still-valid port A → empty.
            IReadOnlyList<int> b = m.RefreshInnCrewsForTest(2, 1000, region, NoneOwned(), out _);
            Check(b.Count == 0, "cross-port dedup (B empty: crews at valid port A)", $"got [{Join(b)}]");

            // Expire A (now == updated + reset) and refresh A — self-exclusion skips A's own stale
            // crews, B is empty → A regenerates all 3.
            IReadOnlyList<int> a =
                m.RefreshInnCrewsForTest(1, 1000 + Reset, region, NoneOwned(), out int dirty);
            Check(dirty == DirtyUpdate && a.Count == 3,
                "self-exclusion: expired A regenerates full inn", $"got dirty={dirty} [{Join(a)}]");
        }

        private static void ExpiryBoundary()
        {
            var m = new LocalPortModel();
            m.LoadFrom(new[]
            {
                new PortRow { PortNo = 1, InnUpdatedUnixSec = 1000, InnCrewNo1 = 61 },
            }, null);

            m.RefreshInnCrewsForTest(1, 1000 + Reset - 1, new[] { 61, 62, 63 }, NoneOwned(), out int d1);
            Check(d1 == DirtyNone, "valid just before boundary → no change", $"dirty={d1}");

            m.RefreshInnCrewsForTest(1, 1000 + Reset, new[] { 61, 62, 63 }, NoneOwned(), out int d2);
            Check(d2 == DirtyUpdate, "expired at boundary → regenerate", $"dirty={d2}");
        }

        private static void PeekPurityAndValidity()
        {
            var m = new LocalPortModel();
            m.LoadFrom(new[]
            {
                new PortRow { PortNo = 1, InnUpdatedUnixSec = 1000, InnCrewNo1 = 71, InnCrewNo2 = 72 },
            }, null);

            bool valid = m.PeekInnCrews(1, 1000 + Reset - 1, out IReadOnlyList<int> crews, out long sec);
            Check(valid && sec == 1000 && crews.Count == 2, "peek valid before boundary",
                $"valid={valid} sec={sec} [{Join(crews)}]");

            bool expired = m.PeekInnCrews(1, 1000 + Reset, out _, out _);
            Check(!expired, "peek reports expired at boundary", $"valid={expired}");

            // Peek did NOT mutate — a subsequent valid peek still sees the original 2 crews.
            bool again = m.PeekInnCrews(1, 1000, out IReadOnlyList<int> c2, out _);
            Check(again && c2.Count == 2, "peek is pure (no mutation)", $"[{Join(c2)}]");

            bool missing = m.PeekInnCrews(999, 1000, out _, out _);
            Check(!missing, "missing port peeks invalid", $"valid={missing}");
        }

        private static bool AllDistinctIn(IReadOnlyList<int> crews, HashSet<int> allowed)
        {
            var seen = new HashSet<int>();
            foreach (int c in crews)
            {
                if (!allowed.Contains(c) || !seen.Add(c))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool Contains(IReadOnlyList<int> crews, int no)
        {
            foreach (int c in crews)
            {
                if (c == no)
                {
                    return true;
                }
            }
            return false;
        }

        private static string Join(IReadOnlyList<int> crews) => string.Join(",", crews);

        private static void Check(bool ok, string name, string detail)
        {
            if (ok)
            {
                passed++;
                Debug.Log($"✓ {name}");
            }
            else
            {
                failed++;
                Debug.LogError($"✗ {name} — {detail}");
            }
        }
    }
}
#endif
