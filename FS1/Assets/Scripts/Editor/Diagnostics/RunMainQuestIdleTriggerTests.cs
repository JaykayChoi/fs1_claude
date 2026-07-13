using System;
using System.Collections.Generic;
using System.Reflection;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Popup;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Deterministic state-machine tests for MainQuestIdleGuideDriver. The driver is pure C# with
    // an injectable time source (its public test ctor), so it is exercised here with a controllable
    // clock and lightweight stubs — no scene, no real CMS. ICmsProvider / ITrackStore etc. are
    // large interfaces stubbed via DispatchProxy (returning configured values, default otherwise);
    // the ReactiveProperty-backed reads use real ReactiveProperty instances the test mutates.
    public static class RunMainQuestIdleTriggerTests
    {
        [MenuItem("FS1/Test/Run MainQuest Idle Trigger Tests")]
        public static void Run()
        {
            int passed = 0;
            int failed = 0;

            void Check(string name, bool ok)
            {
                if (ok)
                {
                    passed++;
                    Debug.Log($"  PASS: {name}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"  FAIL: {name}");
                }
            }

            // A: ineligible (GuideTriggerIdleSec == 0) never fires.
            {
                var h = new Harness(idleSec: 0, guideType: EMainQuestGuideType.PlaceFacility);
                h.SetClock(0f); h.Tick();
                h.SetClock(100f); h.Tick();
                Check("ineligible IdleSec=0 -> no fire", h.FireCount == 0);
            }

            // B: ineligible (GuideType None) never fires.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.None);
                h.SetClock(0f); h.Tick();
                h.SetClock(100f); h.Tick();
                Check("ineligible GuideType None -> no fire", h.FireCount == 0);
            }

            // C: eligible fires exactly at the threshold, not before.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.SetClock(0f); h.Tick();
                h.SetClock(2f); h.Tick();
                bool noEarly = h.FireCount == 0;
                h.SetClock(3f); h.Tick();
                Check("fires at threshold, not before", noEarly && h.FireCount == 1);
            }

            // D: a highlight already showing suppresses the trigger.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.SetClock(0f); h.Tick();
                h.Stage.Value = MainQuestGuideStage.ConstructButton;
                h.SetClock(100f); h.Tick();
                Check("Stage showing -> no fire", h.FireCount == 0);
            }

            // E/F/G/H: each suppression gate blocks firing.
            Check("IsShortcutBlocked -> no fire", Suppressed(h => h.Block.Value = true));
            Check("quest chrome hidden -> no fire", Suppressed(h => h.Chrome.Value = HudChromeSet.None));
            Check("popup open -> no fire", Suppressed(h => h.Popups.HasOpenPopups = true));
            Check("resume pending -> no fire", Suppressed(h => h.Resume.Value = true));
            Check("production already producing -> no fire",
                Suppressed(h => h.GuideService.IdleHintSuppressed = true));

            // I: dismiss of an AUTO-opened highlight doubles the wait (3 -> 6).
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.AutoOpenOnFire = true;
                h.SetClock(0f); h.Tick();
                h.SetClock(3f); h.Tick();                 // fire #1 at t=3, opens guide (auto)
                bool fired1 = h.FireCount == 1;
                h.Dismiss();                              // doubles to 6, window resets to t=3
                h.Stage.Value = MainQuestGuideStage.None; // user's dismiss cleared the highlight
                h.SetClock(8f); h.Tick();                 // idle 5 < 6 -> no fire
                bool notYet = h.FireCount == 1;
                h.SetClock(9f); h.Tick();                 // idle 6 >= 6 -> fire #2
                Check("auto dismiss doubles threshold (3->6)", fired1 && notYet && h.FireCount == 2);
            }

            // J: dismiss of a MANUALLY-opened highlight does NOT double the wait.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.AutoOpenOnFire = false;
                h.SetClock(0f); h.Tick();                 // reset, window=0, threshold=3
                h.Stage.Value = MainQuestGuideStage.ConstructButton; // MANUAL open (no fire)
                h.Dismiss();                              // currentShowWasAuto false -> no double
                h.Stage.Value = MainQuestGuideStage.None;
                h.SetClock(3f); h.Tick();                 // idle 3 >= base 3 -> fire (threshold NOT 6)
                Check("manual dismiss keeps base threshold", h.FireCount == 1);
            }

            // K: backoff caps out — once the doubled threshold reaches 3600 the quest is dormant.
            // Fires at thresholds 3,6,...,3072 (11 fires); the dismiss after #11 -> 6144 >= 3600.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.AutoOpenOnFire = true;
                float clock = 0f;
                h.SetClock(clock); h.Tick();
                int prev = 0;
                for (int i = 0; i < 20; i++)
                {
                    clock += 100000f;                     // huge idle guarantees a fire while not exhausted
                    h.SetClock(clock); h.Tick();
                    if (h.FireCount > prev)
                    {
                        prev = h.FireCount;
                        h.Dismiss();                      // doubles; clears the showing guide
                        h.Stage.Value = MainQuestGuideStage.None;
                    }
                }
                Check("backoff caps at 3600 (11 fires then dormant)", h.FireCount == 11);
            }

            // L: a quest-No change resets the threshold back to base.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                h.AutoOpenOnFire = true;
                h.SetClock(0f); h.Tick();
                h.SetClock(3f); h.Tick();                 // fire, then dismiss -> threshold 6
                h.Dismiss();
                h.Stage.Value = MainQuestGuideStage.None;
                h.SwitchQuest(no: 4, idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
                int before = h.FireCount;                 // the pre-switch quest already fired once
                h.SetClock(10f); h.Tick();                // quest change -> reset (threshold 3, window=10)
                h.SetClock(12f); h.Tick();                // idle 2 < 3 -> no fire (proves window reset to 10)
                bool noEarly = h.FireCount == before;
                h.SetClock(13f); h.Tick();                // idle 3 >= base 3 -> fire (base 3, not doubled 6)
                Check("quest change resets threshold to base", noEarly && h.FireCount == before + 1);
            }

            // M: ExpandTile idle hint is a ONE-SHOT while the next expansion is unaffordable —
            // fires once, then stays quiet while short; resumes normal backoff once affordable.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.ExpandTile);
                h.AutoOpenOnFire = true;
                h.GuideService.ExpandTileCurrencyShort = true;
                h.SetClock(0f); h.Tick();                 // reset, threshold 3, window 0
                h.SetClock(3f); h.Tick();                 // idle 3 -> fire #1 (short -> latch)
                bool fired1 = h.FireCount == 1;
                h.Dismiss();                              // auto dismiss doubles to 6
                h.Stage.Value = MainQuestGuideStage.None; // user's dismiss cleared the highlight
                h.SetClock(100000f); h.Tick();            // huge idle, but latched+short -> no fire
                bool suppressed = h.FireCount == 1;
                h.GuideService.ExpandTileCurrencyShort = false; // player earned the cost item
                h.SetClock(100006f); h.Tick();            // idle 6 >= 6 -> normal backoff resumes
                Check("expandtile short hint one-shot, resumes when affordable",
                    fired1 && suppressed && h.FireCount == 2);
            }

            // N: ExpandTile with an AFFORDABLE next expansion is not a one-shot — it re-fires on
            // the normal x2 backoff exactly like the other guide types.
            {
                var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.ExpandTile);
                h.AutoOpenOnFire = true;
                h.GuideService.ExpandTileCurrencyShort = false;
                h.SetClock(0f); h.Tick();
                h.SetClock(3f); h.Tick();                 // fire #1 (affordable -> no latch)
                h.Dismiss();                              // doubles to 6
                h.Stage.Value = MainQuestGuideStage.None;
                h.SetClock(9f); h.Tick();                 // idle 6 >= 6 -> fire #2
                Check("expandtile affordable -> normal backoff (no one-shot)", h.FireCount == 2);
            }

            Debug.Log($"=== MainQuestIdleTrigger 테스트 완료: {passed} passed, {failed} failed ===");
        }

        // Runs a default-eligible harness, applies a suppression mutation, and asserts no fire even
        // after a long idle.
        private static bool Suppressed(Action<Harness> suppress)
        {
            var h = new Harness(idleSec: 3, guideType: EMainQuestGuideType.PlaceFacility);
            h.AutoOpenOnFire = false;
            h.SetClock(0f); h.Tick();
            suppress(h);
            h.SetClock(100f); h.Tick();
            return h.FireCount == 0;
        }

        // ── Test harness ──────────────────────────────────────────────────────────────────────
        private sealed class Harness
        {
            private float clock;
            private MainQuest mq;
            private CmsMainQuestRow row;

            public readonly ReactiveProperty<MainQuestGuideStage> Stage =
                new ReactiveProperty<MainQuestGuideStage>(MainQuestGuideStage.None);
            public readonly ReactiveProperty<bool> Resume = new ReactiveProperty<bool>(false);
            public readonly ReactiveProperty<bool> Block = new ReactiveProperty<bool>(false);
            public readonly ReactiveProperty<HudChromeSet> Chrome =
                new ReactiveProperty<HudChromeSet>(HudChromeSet.Quest);
            public readonly FakePopupPresence Popups = new FakePopupPresence();
            public readonly FakeInputActivity Input = new FakeInputActivity();
            public readonly FakeGuideService GuideService = new FakeGuideService();

            public readonly MainQuestIdleGuideDriver Driver;

            public int FireCount { get; private set; }
            public bool AutoOpenOnFire;

            public Harness(int idleSec, EMainQuestGuideType guideType)
            {
                mq = new MainQuest { No = new MainQuestNo(3) };
                row = new CmsMainQuestRow { No = 3, GuideType = guideType, GuideTriggerIdleSec = idleSec };

                ICmsProvider cms = Stub<ICmsProvider>(m => m["GetMainQuest"] = (Func<object>)(() => row));
                ITrackStore track = Stub<ITrackStore>(m => m["get_MainQuest"] = (Func<object>)(() => mq));
                IReadOnlyMainQuestGuideState guide = Stub<IReadOnlyMainQuestGuideState>(m =>
                {
                    m["get_Stage"] = Stage;
                    m["get_IsResumePending"] = Resume;
                });
                IReadOnlyGameplayInputBlockState block = Stub<IReadOnlyGameplayInputBlockState>(m =>
                    m["get_IsShortcutBlocked"] = Block);
                IReadOnlyHudOverlayState overlay = Stub<IReadOnlyHudOverlayState>(m =>
                    m["get_CurrentChrome"] = Chrome);

                Driver = new MainQuestIdleGuideDriver(
                    Input, track, cms, guide, GuideService, block, overlay, Popups, () => clock);
                Driver.Initialize();
                Driver.Triggered += () =>
                {
                    FireCount++;
                    if (AutoOpenOnFire)
                    {
                        Stage.Value = MainQuestGuideStage.ConstructButton;
                    }
                };
            }

            public void SetClock(float t) => clock = t;

            public void Tick() => Driver.Tick();

            public void Dismiss() => GuideService.RaiseDismiss();

            public void SwitchQuest(int no, int idleSec, EMainQuestGuideType guideType)
            {
                mq = new MainQuest { No = new MainQuestNo(no) };
                row = new CmsMainQuestRow { No = no, GuideType = guideType, GuideTriggerIdleSec = idleSec };
            }
        }

        private sealed class FakePopupPresence : IReadOnlyPopupPresence
        {
            public bool HasOpenPopups { get; set; }
        }

        private sealed class FakeInputActivity : IInputActivityService
        {
            public float LastActivityTime { get; set; }
            public float SecondsSinceLastActivity => 0f;
        }

        private sealed class FakeGuideService : IMainQuestGuideService
        {
            public bool IdleHintSuppressed;
            public bool ExpandTileCurrencyShort;

            public event Action GuideDismissed;

            public void RaiseDismiss() => GuideDismissed?.Invoke();

            public void RequestGuide() { }

            public void RequestQuestSectionHint() { }

            public bool IsIdleHintSuppressed() => IdleHintSuppressed;

            public bool IsExpandTileCurrencyShort() => ExpandTileCurrencyShort;

            public void Dismiss() { }

            public void NotifyStepButtonTapped() { }

            public void NotifyHomesteadReady() { }
        }

        // ── DispatchProxy stub for large interfaces ─────────────────────────────────────────────
        private static T Stub<T>(Action<Dictionary<string, object>> configure) where T : class
        {
            T proxy = DispatchProxy.Create<T, StubProxy>();
            configure(((StubProxy)(object)proxy).Map);
            return proxy;
        }

        // Public and not sealed: DispatchProxy generates a runtime subclass in a separate dynamic
        // assembly that must access this type's parameterless constructor.
        public class StubProxy : DispatchProxy
        {
            public readonly Dictionary<string, object> Map = new Dictionary<string, object>();

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (Map.TryGetValue(targetMethod.Name, out object v))
                {
                    return v is Func<object> f ? f() : v;
                }
                Type rt = targetMethod.ReturnType;
                if (rt == typeof(void) || !rt.IsValueType)
                {
                    return null;
                }
                return Activator.CreateInstance(rt);
            }
        }
    }
}
