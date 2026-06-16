using System;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Models.Application;
using FS1.Views.Common;
using FS1.Views.Homestead;
using FS1.Views.Mail;
using FS1.Views.Main;
using FS1.Views.Ocean;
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
    /// TopBarView / HudChromeView / BottomTrayView / HomesteadHud / OceanHud /
    /// feature HUDs) is created lazily on the first gameplay-scene load
    /// (HomesteadScene / OceanScene), not at game start — this keeps
    /// BootstrapScene and LoginScene free of HUD overlay artifacts. Subsequent
    /// scene loads are ignored for CREATION; the active-scene flip drives a
    /// root-HUD swap (Home<->Ocean) via OnActiveSceneChanged. The HUD GameObjects
    /// live across scenes via .DontDestroyOnLoad() applied at registration.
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

        // The current root HUD (HomesteadHud / OceanHud). Set when the persistent HUD is created
        // and re-pointed on every activeSceneChanged swap. Tracked here because HudManager has no
        // public "current root" accessor and the swap sequence must call OnLeave on the outgoing
        // HUD before SetRoot(incoming). Null until CreatePersistentHud runs.
        private HudViewBase currentRootHud;

        // Subscribed-once guard mirror for SceneManager.activeSceneChanged. The swap handler is
        // subscribed in Initialize and only ACTS after persistentHudCreated; the latch lets
        // Dispose unsubscribe symmetrically.
        private bool subscribedToActiveSceneChanged;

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
            // Separate subscription for the root-HUD swap. activeSceneChanged (NOT sceneLoaded)
            // is used because in-game Home<->Ocean transitions load additively and defer
            // SetActiveScene to the reveal tail — sceneLoaded fires while the OLD scene is still
            // active. The handler no-ops until persistentHudCreated, so a pre-HUD scene change
            // does nothing.
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            subscribedToActiveSceneChanged = true;
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (subscribedToActiveSceneChanged)
            {
                SceneManager.activeSceneChanged -= OnActiveSceneChanged;
                subscribedToActiveSceneChanged = false;
            }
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
            // Capture the no-flash invariant BEFORE HudChromeView is resolved — the quest
            // section's new owner (see field comment). During the MQ1 cinematic the gate sets
            // IsHidden=true before this deferred creation, so a play-mode MQ1 run reads true.
            QuestSectionHiddenAtHudCreate =
                resolver.Resolve<IReadOnlyQuestHudSectionState>().IsHidden.Value;
            HudCreateCount++;
#endif

            // Resolve dependencies first (PopupManager / HudManager are injected into the HUDs),
            // then TopBar, then the shared chrome adjacent to TopBar, then the bottom tray, then
            // the two scene-default HUDs. PortHudView etc. are resolved AFTER so their Awake/Start
            // has run before their Service.Open() invokes the resolve provider.
            resolver.Resolve<PopupManager>();
            resolver.Resolve<HudManager>();
            resolver.Resolve<TopBarView>();
            resolver.Resolve<HudChromeView>();
            resolver.Resolve<BottomTrayView>();
            HomesteadHud homestead = resolver.Resolve<HomesteadHud>();
            OceanHud ocean = resolver.Resolve<OceanHud>();

            // Port and Inn HUD prefabs are mandatory — ValidateRequiredPrefabs LogErrors a
            // missing inspector assignment at build time, and any attempt to Resolve without
            // registration throws VContainerException here. Inn / Mail HUDs are resolved
            // after PortHudView because their Services call resolver.Resolve<XxxHudView>() on
            // Open(); the prefabs must already be instantiated and have Awake/Start run before the
            // user clicks the building tiles. The Market 교역소 is a popup (PopupFactory<MarketPopupView>),
            // lazily instantiated by the factory on first open — so it is NOT eager-resolved here.
            resolver.Resolve<PortHudView>();
            resolver.Resolve<InnHudView>();
            resolver.Resolve<MailHudView>();

            // Select the first root HUD by the ACTIVE scene name (NOT the OnSceneLoaded scene arg
            // — out of scope on the reveal/cinematic deferral paths). SetRoot + OnEnter on ONLY
            // that one (which installs its PushBase base entry); the other stays hidden because
            // both HUDs start display:None in Awake and only OnEnter shows them (HudViewBase).
            HudViewBase firstRoot =
                SceneManager.GetActiveScene().name == SceneNames.Homestead
                    ? homestead
                    : (HudViewBase)ocean;
            persistentHudCreated = true;
            currentRootHud = firstRoot;
            resolver.Resolve<HudManager>().SetRoot(firstRoot);
            firstRoot.OnEnter(null);
        }

        // Root-HUD swap on the active-scene flip (Home<->Ocean). Guarded to run only after the
        // persistent HUD exists. Sequence: discard any open overlay HUD (Inn/Port/Market/Mail) so
        // the old scene's HUD is dropped, not carried over -> close the shared bottom tray (its
        // mode is scene-specific) -> OnLeave the outgoing root (hides it, pops its base entry) ->
        // SetRoot(incoming) -> OnEnter(null) on the incoming root (shows it, installs its base
        // entry). The incoming HUD gets a null shortcut: the tray-shortcut save/restore exists for
        // the overlay leave/return path (HudManager history), NOT for a cross-scene swap where the
        // outgoing scene's tray state is meaningless. Uses SetRoot, NOT NavigateTo, so no history
        // is pushed (GoBack must never resurrect the wrong-scene HUD).
        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            if (!persistentHudCreated)
            {
                return;
            }

            // PortScene is UI-only: its root HUD is the existing Port HUD, shown via
            // PortHudService.Open (a SetRoot-based root that installs a base entry — NOT a focused
            // overlay and NOT a separate scene-default prefab). It shares the SAME outgoing-scene
            // teardown as a Home<->Ocean swap; only the "install destination root" step differs.
            // PortHudView's OnEnterHud/OnLeaveHud stay empty, so the Inn/Market overlay round-trip
            // and PortHudState.IsActive are unaffected. PortScene is never the FIRST gameplay scene
            // (always reached from Homestead/Ocean, which already created the HUD), so no
            // creation-path handling is needed.
            // NOTE (deferred C4): leaving PortScene must route through PortHudService.Close() to
            // clear IsActive + dispose the Port base entry; the teardown below does not (Port's base
            // is not an "active overlay" the RequestCloseTop loop closes).
            bool toPort = next.name == SceneNames.Port;
            HudViewBase incoming = toPort
                ? resolver.Resolve<PortHudView>()
                : (next.name == SceneNames.Homestead
                    ? resolver.Resolve<HomesteadHud>()
                    : (next.name == SceneNames.Ocean ? resolver.Resolve<OceanHud>() : null));
            if (incoming == null || incoming == currentRootHud)
            {
                return;
            }

            // Discard any open overlay HUD before swapping scenes: the player is leaving the old
            // scene, so its overlay is dropped, not restored. RequestCloseTop routes through the
            // active overlay's own Close() (which disposes its HudOverlayState entry + resets its
            // IsActive state), so no stale entry advertises the wrong title/currency/chrome over
            // the new scene, and the overlay can be reopened later. The bounded guard protects
            // against a pathological non-converging stack. After this the nav history is empty, so
            // the ForceCloseAll below is a no-op (kept only as a defensive net).
            IHudOverlayState overlay = resolver.Resolve<IHudOverlayState>();
            int closeGuard = 0;
            while (overlay.IsActive.Value && closeGuard++ < 8)
            {
                overlay.RequestCloseTop();
            }

            HudManager hudManager = resolver.Resolve<HudManager>();
            hudManager.ForceCloseAll();
            resolver.Resolve<IBottomTrayService>().Close();

            // C4: leaving PortScene must route through PortHudService.Close() so the Port base
            // entry (installed by Open's PushBase) is disposed and PortHudState.IsActive is cleared.
            // The generic teardown above does NOT reach it — Port's base is not a closeable overlay
            // the RequestCloseTop loop pops. Detect the outgoing Port root by identity before OnLeave
            // hides it; Close()'s hudManager.GoBack() is a harmless no-op (Port was SetRoot with no
            // history). Without this, Port's base would leak under the incoming scene's base and
            // IsActive (read by UiViewVisibilityState → TrackStore) would stay stuck true.
            bool fromPort = currentRootHud == resolver.Resolve<PortHudView>();
            currentRootHud?.OnLeave();
            if (fromPort && !toPort)
            {
                resolver.Resolve<IPortHudService>().Close();
            }

            if (toPort)
            {
                // Install Port as the root via its service (PushBase + SetRoot + OnEnter + IsActive),
                // using the port GameSceneService.LoadPortAsync seeded into PortHudState.
                resolver.Resolve<IPortHudService>().Open(
                    resolver.Resolve<IReadOnlyPortHudState>().CurrentPort);
            }
            else
            {
                hudManager.SetRoot(incoming);
                incoming.OnEnter(null);
            }
            currentRootHud = incoming;
        }
    }
}
