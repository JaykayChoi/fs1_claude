using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // UnlockService + MainQuestUnlockEvaluator verification. Covers the MainQuest condition
    // (AC3, all five cases), unknown/missing-row fallbacks (AC5), the visible-when-locked fold
    // (AC6), the change signal (AC4), and the evaluate-or-toast primitive (AC8). Pure in-memory
    // fakes — no network, no real CMS. TryActivate's toast path logs a benign "no ToastMsg
    // instance" warning in EditMode; that is expected and not a failure.
    //
    // 실행: "FS1/Test/Run Unlock System Tests"
    public static class RunUnlockSystemTests
    {
        [MenuItem("FS1/Test/Run Unlock System Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== Unlock System 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("MainQuest: curNo > CV1 → unlocked", TestCurNoGreaterUnlocks, ref passed, ref failed);
            Run("MainQuest: curNo == CV1 && state >= CV2 → unlocked",
                TestEqualNoStateMeetsUnlocks, ref passed, ref failed);
            Run("MainQuest: curNo == CV1 && state < CV2 → locked",
                TestEqualNoStateBelowLocks, ref passed, ref failed);
            Run("MainQuest: curNo < CV1 → locked", TestCurNoBelowLocks, ref passed, ref failed);
            Run("MainQuest: MainQuest == null → locked", TestNullMainQuestLocks, ref passed, ref failed);
            Run("Fallback: unknown unlock type → locked, honors visible-when-locked",
                TestUnknownTypeLockedVisible, ref passed, ref failed);
            Run("Fallback: missing CMS row → locked + hidden", TestMissingRowLockedHidden,
                ref passed, ref failed);
            Run("Visibility: locked + visibleWhenLocked=false → not visible",
                TestLockedHiddenNotVisible, ref passed, ref failed);
            Run("Visibility: locked + visibleWhenLocked=true → visible",
                TestLockedVisibleIsVisible, ref passed, ref failed);
            Run("UnlockChanged fires on MainQuestChanged", TestRaisesOnMainQuestChanged,
                ref passed, ref failed);
            Run("Loaded alone does NOT raise UnlockChanged (MainQuestChanged only)",
                TestLoadedAloneDoesNotRaise, ref passed, ref failed);
            Run("UnlockChanged stops after Dispose", TestNoRaiseAfterDispose, ref passed, ref failed);
            Run("TryActivate: unlocked runs action + returns true", TestTryActivateUnlocked,
                ref passed, ref failed);
            Run("TryActivate: locked skips action + returns false", TestTryActivateLocked,
                ref passed, ref failed);

            Debug.Log($"=== Unlock System 테스트 완료: {passed} passed, {failed} failed ===");
            PlayerPrefs.SetInt("FS1.Test.RunUnlockSystemTests.Passed", passed);
            PlayerPrefs.SetInt("FS1.Test.RunUnlockSystemTests.Failed", failed);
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

        // --- helpers ---

        private const int UnlockId = 42;

        private static (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track)
            NewService()
        {
            var cms = new FakeUnlockCmsProvider();
            var track = new FakeUnlockTrackStore();
            var svc = new UnlockService(
                cms, track, new IUnlockEvaluator[] { new MainQuestUnlockEvaluator(track) });
            return (svc, cms, track);
        }

        private static UnlockNo No => new UnlockNo(UnlockId);

        // --- MainQuest condition tests (AC3) ---

        private static void TestCurNoGreaterUnlocks()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, conditionValue1: 3, conditionValue2: 0,
                visibleWhenLocked: false);
            track.SetMainQuest(5, EQuestState.Ready);

            if (!svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("curNo(5) > CV1(3) should unlock");
            }
        }

        private static void TestEqualNoStateMeetsUnlocks()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            // CV2 = 1 (InProgress). curNo == CV1 and state == InProgress → unlocked.
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 3, (int)EQuestState.InProgress, false);
            track.SetMainQuest(3, EQuestState.InProgress);

            if (!svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("curNo==CV1 and state>=CV2 should unlock");
            }

            // state strictly greater than CV2 also unlocks.
            track.SetMainQuest(3, EQuestState.Complete);
            if (!svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("curNo==CV1 and state>CV2 should unlock");
            }
        }

        private static void TestEqualNoStateBelowLocks()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            // CV2 = 2 (Complete). state == InProgress(1) < 2 → locked.
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 3, (int)EQuestState.Complete, false);
            track.SetMainQuest(3, EQuestState.InProgress);

            if (svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("curNo==CV1 but state<CV2 should stay locked");
            }
        }

        private static void TestCurNoBelowLocks()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 3, 0, false);
            track.SetMainQuest(2, EQuestState.Rewarded);

            if (svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("curNo(2) < CV1(3) should stay locked regardless of state");
            }
        }

        private static void TestNullMainQuestLocks()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 0, 0, false);
            track.SetMainQuestNull();

            if (svc.Evaluate(No).IsUnlocked)
            {
                throw new Exception("null MainQuest (pre-first-status) must be locked");
            }
        }

        // --- fallback tests (AC5) ---

        private static void TestUnknownTypeLockedVisible()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            // UserLevel has no registered evaluator → locked, but visible-when-locked honored.
            cms.SetUnlock(UnlockId, EUnlockType.UserLevel, 1, 0, visibleWhenLocked: true);
            track.SetMainQuest(99, EQuestState.Rewarded);

            UnlockState state = svc.Evaluate(No);
            if (state.IsUnlocked)
            {
                throw new Exception("unknown unlock type must not unlock");
            }
            if (!state.IsVisibleWhenLocked || !state.IsVisible)
            {
                throw new Exception("unknown type must honor the row's visible-when-locked flag");
            }
        }

        private static void TestMissingRowLockedHidden()
        {
            (UnlockService svc, FakeUnlockCmsProvider _, FakeUnlockTrackStore __) = NewService();
            // No row registered → GetUnlock returns null → locked + hidden (fail-closed).
            UnlockState state = svc.Evaluate(No);
            if (state.IsUnlocked || state.IsVisible)
            {
                throw new Exception("missing CMS row must be locked AND hidden");
            }
        }

        // --- visibility fold (AC6) ---

        private static void TestLockedHiddenNotVisible()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 5, 0, visibleWhenLocked: false);
            track.SetMainQuest(1, EQuestState.Ready);

            if (svc.Evaluate(No).IsVisible)
            {
                throw new Exception("locked + visibleWhenLocked=false must not be visible");
            }
        }

        private static void TestLockedVisibleIsVisible()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 5, 0, visibleWhenLocked: true);
            track.SetMainQuest(1, EQuestState.Ready);

            UnlockState state = svc.Evaluate(No);
            if (state.IsUnlocked)
            {
                throw new Exception("precondition: should be locked");
            }
            if (!state.IsVisible)
            {
                throw new Exception("locked + visibleWhenLocked=true must be visible");
            }
        }

        // --- change signal (AC4) ---

        private static void TestRaisesOnMainQuestChanged()
        {
            (UnlockService svc, FakeUnlockCmsProvider _, FakeUnlockTrackStore track) = NewService();
            svc.Initialize();
            int fires = 0;
            svc.UnlockChanged += () => fires++;

            track.RaiseMainQuestChanged();

            if (fires != 1)
            {
                throw new Exception($"UnlockChanged should fire once on MainQuestChanged, got {fires}");
            }
            svc.Dispose();
        }

        // UnlockService listens to MainQuestChanged ONLY. A status load fires both Loaded and
        // MainQuestChanged, so unlock still refreshes on load — via MainQuestChanged, not Loaded.
        // Loaded on its own must NOT raise UnlockChanged (it would be a redundant double otherwise).
        private static void TestLoadedAloneDoesNotRaise()
        {
            (UnlockService svc, FakeUnlockCmsProvider _, FakeUnlockTrackStore track) = NewService();
            svc.Initialize();
            int fires = 0;
            svc.UnlockChanged += () => fires++;

            track.RaiseLoaded();

            if (fires != 0)
            {
                throw new Exception(
                    $"Loaded alone must NOT raise UnlockChanged (MainQuestChanged is the trigger), got {fires}");
            }
            svc.Dispose();
        }

        private static void TestNoRaiseAfterDispose()
        {
            (UnlockService svc, FakeUnlockCmsProvider _, FakeUnlockTrackStore track) = NewService();
            svc.Initialize();
            int fires = 0;
            svc.UnlockChanged += () => fires++;
            svc.Dispose();

            track.RaiseMainQuestChanged();
            track.RaiseLoaded();

            if (fires != 0)
            {
                throw new Exception($"UnlockChanged must not fire after Dispose, got {fires}");
            }
        }

        // --- evaluate-or-toast (AC8) ---

        private static void TestTryActivateUnlocked()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 1, 0, false);
            track.SetMainQuest(5, EQuestState.Ready);

            bool ran = false;
            bool result = svc.TryActivate(No, () => ran = true);

            if (!result || !ran)
            {
                throw new Exception($"unlocked TryActivate should run the action and return true " +
                    $"(result={result}, ran={ran})");
            }
        }

        private static void TestTryActivateLocked()
        {
            (UnlockService svc, FakeUnlockCmsProvider cms, FakeUnlockTrackStore track) = NewService();
            cms.SetUnlock(UnlockId, EUnlockType.MainQuest, 9, 0, visibleWhenLocked: true);
            track.SetMainQuest(1, EQuestState.Ready);

            bool ran = false;
            // The toast path logs a benign "no ToastMsg instance" warning in EditMode — expected.
            bool result = svc.TryActivate(No, () => ran = true);

            if (result || ran)
            {
                throw new Exception($"locked TryActivate must NOT run the action and return false " +
                    $"(result={result}, ran={ran})");
            }
        }

        // --- fakes ---

        // Minimal ICmsProvider that serves only the unlock rows a test registers. Subclasses the
        // generated CmsProviderStub (every accessor throws by default) and overrides ONLY GetUnlock,
        // per CMS_RULES — so a new CMS table can never break this fake.
        private sealed class FakeUnlockCmsProvider : CmsProviderStub
        {
            private readonly Dictionary<int, CmsUnlockRow> unlocks = new Dictionary<int, CmsUnlockRow>();

            public void SetUnlock(
                int no, EUnlockType type, int conditionValue1, int conditionValue2,
                bool visibleWhenLocked)
            {
                unlocks[no] = new CmsUnlockRow
                {
                    No = no,
                    UnlockType = type,
                    ConditionValue1 = conditionValue1,
                    ConditionValue2 = conditionValue2,
                    IsVisibleWhenLocked = visibleWhenLocked,
                };
            }

            public override CmsUnlockRow GetUnlock(UnlockNo id)
            {
                return unlocks.TryGetValue(id.Value, out CmsUnlockRow row) ? row : null;
            }

            public override CmsUnlockRow GetUnlock(int id)
            {
                return unlocks.TryGetValue(id, out CmsUnlockRow row) ? row : null;
            }
        }

        // Settable ITrackStore: only MainQuest + the Loaded/MainQuestChanged signals matter to the
        // unlock system; everything else is inert.
        private sealed class FakeUnlockTrackStore : ITrackStore
        {
            private MainQuest mainQuest;

            public MainQuest MainQuest => mainQuest;
            public IReadOnlyList<PlayTrack> PlayTracks { get; } = new List<PlayTrack>();
            public int DailyResetTimer => 0;
            public int ActiveQuestProgress => 0;
            public bool IsActiveMainQuestAutoFinishCompletable => false;

            public event Action Loaded;
            public event Action MainQuestChanged;

            // ProgressChanged is part of ITrackStore but the unlock system does not subscribe to
            // it, so this fake never raises it. Suppress the "event is never used" warning rather
            // than keep a dead method that exists only to touch it.
#pragma warning disable CS0067
            public event Action ProgressChanged;
#pragma warning restore CS0067

            public int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2) => 0;

            public void SetMainQuest(int no, EQuestState state)
            {
                mainQuest = new MainQuest { No = new MainQuestNo(no), State = state };
            }

            public void SetMainQuestNull()
            {
                mainQuest = null;
            }

            public void RaiseMainQuestChanged() => MainQuestChanged?.Invoke();
            public void RaiseLoaded() => Loaded?.Invoke();
        }
    }
}
