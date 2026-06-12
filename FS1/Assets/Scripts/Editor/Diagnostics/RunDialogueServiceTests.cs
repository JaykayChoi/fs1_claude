using System;
using FS1.Cms;
using FS1.Models.Application;
using FS1.ViewModels.Dialogue;
using FS1.Views.Dialogue;
using UnityEditor;
using UnityEngine;
using VContainer;

namespace FS1.Editor.Diagnostics
{
    // Permanent contract guard for the DialogueService advance/close state machine — the
    // load-bearing correctness of the dialogue overlay (onClosed-exactly-once, +1 advance,
    // modal-block pairing). DialogueService is pure C# (no UnityEngine.Time), so it is driven
    // here directly against:
    //   - the REAL CmsProvider over real CMS data (the missing-next test discovers a real
    //     numbering gap dynamically → exercises the CMS-gap close exactly as PlayMode will),
    //   - the REAL GameplayInputBlockState (block toggles asserted via its ReactiveProperties),
    //   - a recording FakeDialogueView (IDialogueView render port),
    //   - a real VContainer resolver (so resolver.Resolve<IDialogueView>() runs for real).
    //
    // This is the rigorous oracle for the four close paths; PlayMode (US-8) then covers the
    // render + input wiring. Run: menu "FS1/Test/Run Dialogue Service Tests" or
    //   unity-cli menu "FS1/Test/Run Dialogue Service Tests" --ignore-version-mismatch
    // Result summary is logged and stashed in PlayerPrefs under ResultKey.
    public static class RunDialogueServiceTests
    {
        private const string ResultKey = "FS1.Test.RunDialogueServiceTests.Result";

        // Records the calls DialogueService makes through the render port. The state-machine
        // assertions live on DialogueService itself; this fake only needs to (a) not crash,
        // (b) hand back the advance delegate so the test can simulate user input, and
        // (c) capture the last rendered DTO so the test can assert +1 row progression.
        private sealed class FakeDialogueView : IDialogueView
        {
            public int ShowCount;
            public int RenderCount;
            public int HideCount;
            public Action OnAdvance;
            public Action OnSkip;
            public DialogueViewModel LastRow;

            public void Show(Action onAdvance, Action onSkip, DialogueViewModel firstRow)
            {
                ShowCount++;
                OnAdvance = onAdvance;
                OnSkip = onSkip;
                LastRow = firstRow;
            }

            public void Render(DialogueViewModel row)
            {
                RenderCount++;
                LastRow = row;
            }

            public void Hide()
            {
                HideCount++;
            }
        }

        [MenuItem("FS1/Test/Run Dialogue Service Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== DialogueService 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Editor-path CMS init (sync, AssetDatabase-backed) so GetDialogue/GetCrew resolve.
            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
            }

            Run("invalid-open: start>end → onClosed once, no display, no block",
                TestInvalidStartGreaterThanEnd, ref passed, ref failed);
            Run("invalid-open: missing start row → onClosed once, no display, no block",
                TestInvalidMissingStart, ref passed, ref failed);
            Run("close path current==end: Open(1,1) closes on first advance, onClosed once",
                TestCloseCurrentEqualsEnd, ref passed, ref failed);
            Run("close path reach-end: Open(1,2) closes after last row, onClosed once",
                TestCloseReachEnd, ref passed, ref failed);
            Run("close path missing-next: closes at the first absent No after a gap, onClosed once",
                TestCloseMissingNext, ref passed, ref failed);
            Run("advance +1: Open(1,5) renders exactly the next row per advance",
                TestAdvanceByOne, ref passed, ref failed);
            Run("block toggles: Open sets movement+shortcut true (not cameraDrag); close clears",
                TestBlockToggles, ref passed, ref failed);
            Run("once-guard: re-entrant Close/Advance during teardown still fires onClosed once",
                TestReentrantOnce, ref passed, ref failed);
            Run("re-open: a second Open while open fires the prior onClosed exactly once",
                TestReopenFiresPriorOnce, ref passed, ref failed);

            Debug.Log($"=== DialogueService 테스트 완료: {passed} passed, {failed} failed ===");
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

        // Builds a fresh DialogueService with fresh block state + fake view each call, so test
        // cases never share state. A throwaway real VContainer supplies the IObjectResolver
        // (DialogueService resolves IDialogueView through it at Open/Advance/Close time).
        private static DialogueService NewService(out GameplayInputBlockState block, out FakeDialogueView view)
        {
            block = new GameplayInputBlockState();
            view = new FakeDialogueView();

            var builder = new ContainerBuilder();
            builder.RegisterInstance<IDialogueView>(view);
            IObjectResolver resolver = builder.Build();

            return new DialogueService(new CmsProvider(), block, resolver);
        }

        private static void TestInvalidStartGreaterThanEnd()
        {
            DialogueService svc = NewService(out GameplayInputBlockState block, out FakeDialogueView view);
            int closed = 0;
            svc.Open(5, 1, () => closed++);

            AssertEqual(closed, 1, "onClosed fired once on invalid start>end");
            AssertEqual(view.ShowCount, 0, "no display on invalid open");
            AssertFalse(block.IsMovementBlocked.Value, "movement not blocked on invalid open");
            AssertFalse(block.IsShortcutBlocked.Value, "shortcut not blocked on invalid open");
        }

        private static void TestInvalidMissingStart()
        {
            DialogueService svc = NewService(out GameplayInputBlockState block, out FakeDialogueView view);
            int closed = 0;
            // 99999 is absent from Dialogue.csv → invalid open even though start==end.
            svc.Open(99999, 99999, () => closed++);

            AssertEqual(closed, 1, "onClosed fired once on missing start row");
            AssertEqual(view.ShowCount, 0, "no display when start row missing");
            AssertFalse(block.IsMovementBlocked.Value, "movement not blocked when start row missing");
        }

        private static void TestCloseCurrentEqualsEnd()
        {
            DialogueService svc = NewService(out GameplayInputBlockState block, out FakeDialogueView view);
            int closed = 0;
            svc.Open(1, 1, () => closed++);

            AssertEqual(view.ShowCount, 1, "row 1 shown once on open");
            AssertEqual(closed, 0, "not closed before advancing");
            AssertTrue(block.IsMovementBlocked.Value, "movement blocked while open");

            view.OnAdvance();
            AssertEqual(closed, 1, "current==end: onClosed once after the advance");
            AssertEqual(view.HideCount, 1, "view hidden on close");
            AssertFalse(block.IsMovementBlocked.Value, "movement released on close");

            // Extra input after close must not re-fire.
            view.OnAdvance();
            AssertEqual(closed, 1, "still once after extra advance post-close");
        }

        private static void TestCloseReachEnd()
        {
            DialogueService svc = NewService(out _, out FakeDialogueView view);
            int closed = 0;
            svc.Open(1, 2, () => closed++);

            view.OnAdvance(); // 1 → 2 (rendered)
            AssertEqual(closed, 0, "still open at row 2");
            AssertEqual(view.RenderCount, 1, "row 2 rendered");

            view.OnAdvance(); // current==end(2) → close
            AssertEqual(closed, 1, "reach-end: onClosed once after last row");
        }

        private static void TestCloseMissingNext()
        {
            DialogueService svc = NewService(out _, out FakeDialogueView view);
            var cms = new CmsProvider();

            // Discover a real numbering gap dynamically (the last row of the first contiguous
            // block) instead of hardcoding one — the designer-managed Dialogue.csv renumbers
            // over time, and a hardcoded gap (formerly absent No 13) went stale when new
            // prologue rows filled it. Row 1 exists (other tests rely on rows 1..5).
            int lastBeforeGap = 1;
            while (cms.ContainsDialogue(lastBeforeGap + 1))
            {
                lastBeforeGap++;
            }

            int closed = 0;
            // end is far past the gap so the close cannot be a current==end / next>end path —
            // this isolates the missing-next branch.
            svc.Open(lastBeforeGap, lastBeforeGap + 1000, () => closed++);
            AssertEqual(view.ShowCount, 1, "row before the gap shown");

            view.OnAdvance(); // Next No absent → close.
            AssertEqual(closed, 1, "missing-next: onClosed once at the CMS gap");
            AssertEqual(view.RenderCount, 0, "no further row rendered past the gap");
        }

        private static void TestAdvanceByOne()
        {
            DialogueService svc = NewService(out _, out FakeDialogueView view);
            var cms = new CmsProvider();
            int closed = 0;
            svc.Open(1, 5, () => closed++);

            // Open shows row 1; each advance must render exactly the next contiguous row.
            AssertRowContent(view.LastRow, cms, 1, "open shows row 1");
            for (int expected = 2; expected <= 5; expected++)
            {
                view.OnAdvance();
                AssertEqual(closed, 0, $"still open before reaching end (at row {expected})");
                AssertRowContent(view.LastRow, cms, expected, $"advance renders row {expected}");
            }

            view.OnAdvance(); // current==end(5) → close
            AssertEqual(closed, 1, "closes once after the final row 5");
        }

        private static void TestBlockToggles()
        {
            DialogueService svc = NewService(out GameplayInputBlockState block, out _);
            svc.Open(1, 5, () => { });

            AssertTrue(block.IsMovementBlocked.Value, "movement blocked on open");
            AssertTrue(block.IsShortcutBlocked.Value, "shortcut blocked on open");
            AssertFalse(block.IsCameraDragForced.Value, "camera-drag NOT forced (must be untouched)");

            svc.Close();
            AssertFalse(block.IsMovementBlocked.Value, "movement released on close");
            AssertFalse(block.IsShortcutBlocked.Value, "shortcut released on close");
            AssertFalse(block.IsCameraDragForced.Value, "camera-drag still untouched after close");
        }

        private static void TestReentrantOnce()
        {
            DialogueService svc = NewService(out _, out FakeDialogueView view);
            int closed = 0;
            // The callback itself re-enters Close() and Advance() during teardown — both must
            // be ignored (isOpen cleared first; closedFired set), so onClosed stays at one.
            svc.Open(1, 1, () =>
            {
                closed++;
                svc.Close();
                svc.Advance();
            });

            view.OnAdvance(); // triggers close → callback re-enters Close/Advance
            AssertEqual(closed, 1, "re-entrant Close/Advance during teardown: onClosed still once");
        }

        private static void TestReopenFiresPriorOnce()
        {
            DialogueService svc = NewService(out GameplayInputBlockState block, out FakeDialogueView view);
            int firstClosed = 0;
            int secondClosed = 0;
            svc.Open(1, 5, () => firstClosed++);
            AssertEqual(firstClosed, 0, "first session not closed yet");

            // Re-open while the first session is still open: the prior onClosed must fire exactly
            // once, then the new session opens cleanly (block re-engaged, fresh row shown).
            svc.Open(3, 5, () => secondClosed++);
            AssertEqual(firstClosed, 1, "re-open fires the prior onClosed exactly once");
            AssertTrue(block.IsMovementBlocked.Value, "new session re-engages the movement block");

            view.OnAdvance(); // 3 -> 4
            view.OnAdvance(); // 4 -> 5
            view.OnAdvance(); // current==end(5) -> close
            AssertEqual(secondClosed, 1, "second session closes its own onClosed once");
            AssertEqual(firstClosed, 1, "first onClosed never fires again");
        }

        private static void AssertRowContent(DialogueViewModel vm, ICmsProvider cms, int no, string label)
        {
            if (vm == null)
            {
                throw new Exception($"{label}: rendered VM is null");
            }
            string expected = cms.GetDialogue(no).Content;
            if (vm.Content != expected)
            {
                throw new Exception($"{label}: Content='{vm.Content}', want row {no} Content='{expected}'");
            }
        }

        private static void AssertEqual(int actual, int expected, string label)
        {
            if (actual != expected)
            {
                throw new Exception($"{label}: got {actual}, want {expected}");
            }
        }

        private static void AssertTrue(bool value, string label)
        {
            if (!value)
            {
                throw new Exception($"{label}: got false, want true");
            }
        }

        private static void AssertFalse(bool value, string label)
        {
            if (value)
            {
                throw new Exception($"{label}: got true, want false");
            }
        }
    }
}
