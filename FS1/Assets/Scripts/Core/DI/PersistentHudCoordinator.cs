using System;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Models.Application;
using FS1.Views.Common;
using FS1.Views.Mail;
using FS1.Views.Main;
using FS1.Views.Port;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    /// <summary>
    /// Owns the persistent-HUD creation state machine, extracted from
    /// <see cref="ProjectLifetimeScope"/> so the composition root holds
    /// registrations only. The persistent HUD (PopupManager / HudManager /
    /// TopBarView / MainView / feature HUDs) is created lazily on the first
    /// gameplay-scene load (HomesteadScene / OceanScene), not at game start —
    /// this keeps BootstrapScene and LoginScene free of HUD overlay artifacts.
    /// Subsequent scene loads are ignored: the HUD GameObjects live across
    /// scenes via .DontDestroyOnLoad() applied at registration.
    ///
    /// Three creation paths converge on <see cref="CreatePersistentHud"/>:
    /// 1. Sync entries (SessionRecovery / Ocean→Homestead / HUD nav) — created
    ///    inline in <see cref="OnSceneLoaded"/>.
    /// 2. Gated login→Homestead transition — deferred to
    ///    GameSceneService.HomesteadRevealed (raised after the LoginScene
    ///    unload) so the HUD never flashes over the login spinner.
    /// 3. MQ1 cinematic active at reveal — deferral extended to the
    ///    CinematicPresentationState.IsActive false-edge.
    /// All paths are made idempotent by the persistentHudCreated once-guard.
    ///
    /// Registered as a VContainer entry point: Initialize() subscribes
    /// SceneManager.sceneLoaded right after container build, Dispose()
    /// unsubscribes everything on container teardown (DI_GUIDE §7 Rule 3/4 —
    /// no ctor side effects; lifecycle starts in Initialize).
    /// </summary>
    public sealed class PersistentHudCoordinator : IInitializable, IDisposable
    {
        private readonly IObjectResolver resolver;

        private bool persistentHudCreated;

        // Subscribed-once guard for GameSceneService.HomesteadRevealed. The deferred-HUD
        // branch in OnSceneLoaded subscribes the reveal handler; a failed login that
        // retries re-enters that branch with persistentHudCreated still false, so without
        // this guard the handler would subscribe multiple times → duplicate HUD resolve.
        private bool subscribedToReveal;

        // Subscribed-once guard for the cinematic-exit edge (Option A HUD deferral). When the MQ1
        // cinematic is active at reveal, OnHomesteadRevealed defers CreatePersistentHud and
        // subscribes ONCE to the CinematicPresentationState.IsActive false-edge; the latch (mirror
        // of subscribedToReveal) prevents a duplicate subscription. The persistentHudCreated
        // once-guard in CreatePersistentHud absorbs any late/duplicate call across re-entries.
        private bool subscribedToCinematicExit;

#if UNITY_EDITOR
        // Passive no-flash diagnostic seam (editor-only, never alters behavior): the value of
        // QuestHudSectionState.IsHidden captured at the EXACT instant the persistent HUD is
        // created. During the MQ1 cinematic the gate sets IsHidden=true BEFORE the deferred HUD
        // creation, so a play-mode MQ1 run must read this true — proof the quest section is
        // already hidden when the HUD first paints (it never flashes visible then disappears).
        // HudCreateCount lets a diagnostic confirm the capture is from a real creation, not a
        // stale default.
        public static bool QuestSectionHiddenAtHudCreate;
        public static int HudCreateCount;
#endif

        // Resolver-only injection (no eager GameSceneService/state deps): the coordinator
        // resolves lazily at the exact points the pre-extraction code did, so container
        // build-time instantiation order is unchanged by this extraction.
        public PersistentHudCoordinator(IObjectResolver resolver)
        {
            this.resolver = resolver;
        }

        public void Initialize()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (subscribedToReveal)
            {
                try
                {
                    resolver.Resolve<GameSceneService>().HomesteadRevealed -= OnHomesteadRevealed;
                }
                catch (VContainerException)
                {
                    // Container may be mid-teardown; the sibling singleton dies with us anyway.
                }
                subscribedToReveal = false;
            }
            if (subscribedToCinematicExit)
            {
                try
                {
                    resolver.Resolve<IReadOnlyCinematicPresentationState>()
                        .IsActive.ValueChanged -= OnCinematicActiveChanged;
                }
                catch (VContainerException)
                {
                }
                subscribedToCinematicExit = false;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (persistentHudCreated)
            {
                return;
            }
            if (scene.name != SceneNames.Ocean
                && scene.name != SceneNames.Homestead)
            {
                return;
            }

            // Discriminate the gated login→Homestead additive transition from the sync /
            // Ocean entries. The login coordinator (GameSceneService.LoadHomesteadAsync)
            // additively loads HomesteadScene BEFORE reveal, so OnSceneLoaded fires while
            // LoginScene is still the visible cover — creating the HUD here would flash it
            // over the spinner. GameSceneService sets DeferHudToReveal true before that
            // additive load; when set, defer HUD creation to the coordinator's
            // HomesteadRevealed signal (raised after the LoginScene unload). The
            // sync/Ocean entries (SessionRecovery / Ocean→Homestead / HUD nav) have no
            // coordinator transition in flight (flag false) and must create the HUD inline
            // exactly as before, or those entries would never get a HUD.
            GameSceneService coordinator = resolver.Resolve<GameSceneService>();
            if (coordinator.DeferHudToReveal)
            {
                // Subscribe the reveal handler exactly once. A failed-login retry re-enters
                // this branch with persistentHudCreated still false; the guard prevents a
                // duplicate subscription (which would double-resolve the HUD on success).
                if (!subscribedToReveal)
                {
                    coordinator.HomesteadRevealed += OnHomesteadRevealed;
                    subscribedToReveal = true;
                }
                return;
            }

            CreatePersistentHud();
        }

        // Runs the once-only persistent-HUD resolve sequence at reveal — invoked by
        // GameSceneService.HomesteadRevealed AFTER the LoginScene unload, so the HUD
        // appears with the revealed HomesteadScene rather than over the LoginScene spinner.
        //
        // Cinematic HUD deferral (Option A): if a cinematic presentation is active at reveal
        // (the MQ1 fleet-arrival case), do NOT create the HUD yet — there is no hide-all toggle
        // and the HUD does not exist pre-reveal, so suppression = extend the deferral. Subscribe
        // once to the IsActive false-edge and create the HUD when the cinematic exits. Reading the
        // LEVEL (IsActive.Value), not an edge, makes both orderings correct: cinematic-still-active
        // at reveal → defer; cinematic-already-finished → create inline. CreatePersistentHud's
        // persistentHudCreated once-guard keeps the late call idempotent.
        private void OnHomesteadRevealed()
        {
            var cinematicState = resolver.Resolve<IReadOnlyCinematicPresentationState>();
            if (cinematicState.IsActive.Value)
            {
                if (!subscribedToCinematicExit)
                {
                    subscribedToCinematicExit = true;
                    cinematicState.IsActive.ValueChanged += OnCinematicActiveChanged;
                }
                return;
            }
            CreatePersistentHud();
        }

        // The deferred-HUD trigger: create the persistent HUD on the cinematic's false-edge (mode
        // exited). The once-guard in CreatePersistentHud makes a duplicate edge harmless.
        private void OnCinematicActiveChanged(bool active)
        {
            if (!active)
            {
                CreatePersistentHud();
            }
        }

        // The single persistent-HUD resolve site, honoring the persistentHudCreated
        // once-guard. Called from OnSceneLoaded (sync / Ocean path) and from
        // OnHomesteadRevealed (deferred login path).
        private void CreatePersistentHud()
        {
            if (persistentHudCreated)
            {
                return;
            }

#if UNITY_EDITOR
            // Capture the no-flash invariant BEFORE MainView is resolved (see field comment).
            QuestSectionHiddenAtHudCreate =
                resolver.Resolve<IReadOnlyQuestHudSectionState>().IsHidden.Value;
            HudCreateCount++;
#endif

            // Resolve dependencies first (PopupManager / HudManager are injected
            // into MainView), then the views that depend on them.
            // PortHudView is eagerly resolved AFTER MainView so its Awake/Start
            // has run before PortHudService.Open() invokes the Func<PortHudView>
            // provider — guarantees `root` and element queries are cached when
            // HudManager.NavigateTo calls OnEnter on it.
            resolver.Resolve<PopupManager>();
            resolver.Resolve<HudManager>();
            resolver.Resolve<TopBarView>();
            resolver.Resolve<MainView>();
            // Port and Inn HUD prefabs are mandatory — ValidateRequiredPrefabs
            // LogErrors a missing inspector assignment at build time, and any
            // attempt to Resolve without registration throws VContainerException
            // here. No need for per-call null guards: the boot smoke (DI_GUIDE
            // §7 Rule 5) already covers the "did the container build?" case.
            //
            // Inn / Trade HUDs are resolved after PortHudView because their
            // Services call resolver.Resolve<XxxHudView>() on Open(); the
            // prefabs must already be instantiated and have their Awake/Start
            // run (root + element queries cached) before the user clicks the
            // 여관 / 교역소 building tiles.
            resolver.Resolve<PortHudView>();
            resolver.Resolve<InnHudView>();
            resolver.Resolve<MarketHudView>();
            resolver.Resolve<MailHudView>();
            persistentHudCreated = true;
        }
    }
}
