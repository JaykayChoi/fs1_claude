using System;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Models.Application;
using FS1.Views.Auction;
using FS1.Views.Guild;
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
    /// HudChromeView / BottomTrayView / scene-default + feature HUDs) is created
    /// lazily on the first gameplay-scene load (HomesteadScene / OceanScene), not
    /// at game start — this keeps BootstrapScene and LoginScene free of HUD
    /// overlay artifacts. Subsequent scene loads are ignored for CREATION; the
    /// active-scene flip drives a root-HUD swap (Home<->Ocean<->Port) via
    /// OnActiveSceneChanged. The HUD GameObjects live across scenes via
    /// .DontDestroyOnLoad() applied at registration.
    ///
    /// Every gameplay scene has a root HudViewBase: HomesteadHud on HomesteadScene,
    /// OceanHud on OceanScene, PortHudView on PortScene. Each is thin — the always-on
    /// HudChromeView draws every persistent chrome region; the scene HUD only declares
    /// its per-scene base entry (currency + chrome) in OnEnter and routes world facility
    /// taps. The coordinator is the SOLE owner of root ownership: it SetRoots the active
    /// scene's HUD and drives OnEnter/OnLeave at the defined swap points.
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

        // The current scene ROOT HUD: HomesteadHud on HomesteadScene, OceanHud on OceanScene,
        // PortHudView on PortScene. Null only until CreatePersistentHud runs. Tracked here so the
        // swap can OnLeave the outgoing root (and Close Port via its service) before installing the
        // incoming one.
        private HudViewBase currentRootHud;

        // The IFriendVisitState.IsVisiting value that was in effect when currentRootHud's base entry
        // was last installed. Needed because a friend-visit enter / go-home is a SAME-ROOT reload of
        // HomesteadScene (await LoadSceneAsync(Homestead, Single)): activeSceneChanged fires with
        // previous == next == HomesteadScene, so ResolveSceneHud returns the SAME HomesteadHud that
        // is already installed. The persistent HUD is DontDestroyOnLoad and does NOT get re-entered
        // by the reload itself, so a pure root-identity dedup (incoming == currentRootHud) would
        // return early and HomesteadHud.OnEnterHud / PushBase would never re-run — the visitor
        // chrome would never install on enter and the homestead chrome would never restore on
        // go-home. We therefore also compare this cached flag against the current IsVisiting: when it
        // differs, the same-root reload is forced through the OnLeave+OnEnter swap so OnEnterHud
        // re-runs. Home<->Ocean<->Port (different roots) never consult this — they already swap on
        // identity. A re-visit A->B keeps IsVisiting true on both sides (flag unchanged), so only the
        // world rebuilds — correct, since the visitor chrome is identical for any friend.
        private bool currentBaseVisiting;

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

            // Resolve dependencies first (PopupManager / HudManager are injected into the feature
            // HUDs), then the always-on shared chrome (HudChromeView owns currencies + profile +
            // quest + chat + top-right + ALL corner medals) and the bottom tray, then the
            // scene-default root HUDs (HomesteadHud / OceanHud) and the feature root (PortHudView)
            // + Mail overlay. PortHudView/MailHudView are resolved AFTER so their Awake/Start has
            // run before their Service.Open() invokes the resolve provider.
            resolver.Resolve<PopupManager>();
            resolver.Resolve<HudManager>();
            resolver.Resolve<HudChromeView>();
            resolver.Resolve<BottomTrayView>();
            resolver.Resolve<HomesteadHud>();
            resolver.Resolve<OceanHud>();

            // Port HUD prefab is mandatory — ValidateRequiredPrefabs LogErrors a missing
            // inspector assignment at build time, and any attempt to Resolve without
            // registration throws VContainerException here. Mail HUD is resolved after
            // PortHudView because its Service calls resolver.Resolve<MailHudView>() on Open();
            // the prefab must already be instantiated and have Awake/Start run before the user
            // clicks the building tile. The Inn 여관 and Market 교역소 are popups
            // (PopupFactory<InnPopupView> / PopupFactory<MarketPopupView>), lazily instantiated
            // by their factories on first open — so they are NOT eager-resolved here.
            resolver.Resolve<PortHudView>();
            resolver.Resolve<MailHudView>();
            // Auction HUD — same rationale as Mail: AuctionHudService calls
            // resolver.Resolve<AuctionHudView>() on Open(), so Awake/Start must already have run.
            resolver.Resolve<AuctionHudView>();
            // Guild HUD — same rationale: GuildHudService calls resolver.Resolve<GuildHudView>()
            // on Open(), so Awake/Start must already have run.
            resolver.Resolve<GuildHudView>();

            persistentHudCreated = true;

            // Install the first gameplay scene's root HUD. The first scene is always Homestead or
            // Ocean (Port is only ever reached from one of them), so SetRoot the matching thin HUD
            // and OnEnter it (which pushes its base entry + wires facility routing). The ACTIVE
            // scene name is read here (NOT the OnSceneLoaded arg — out of scope on the reveal/
            // cinematic deferral paths).
            Scene activeScene = SceneManager.GetActiveScene();
            currentRootHud = ResolveSceneHud(activeScene.name);
            resolver.Resolve<HudManager>().SetRoot(currentRootHud);
            currentRootHud?.OnEnter(null);
            // Seed the installed base's visiting-flag so the first same-root reload (if any) diffs
            // correctly. At boot the player is always in their OWN homestead (IsVisiting == false),
            // but read the state rather than hardcoding false so the seed stays correct if a visit
            // is ever reachable at first HUD creation.
            currentBaseVisiting = resolver.Resolve<IReadOnlyFriendVisitState>().IsVisiting;
        }

        // Scene swap on the active-scene flip (Home<->Ocean<->Port). Guarded to run only after the
        // persistent HUD exists. Every gameplay scene has a thin root HUD (HomesteadHud / OceanHud /
        // PortHudView); the always-on HudChromeView draws every persistent region. A Home<->Ocean
        // flip is a root swap (OnLeave outgoing → SetRoot + OnEnter incoming); Port additionally
        // installs its feature root via PortHudService.
        // Sequence: dedup by root identity -> discard any open overlay (Inn/Market/Mail) -> close the
        // shared bottom tray (its mode is scene-specific) -> if leaving Port, close it (dispose its
        // base + clear IsActive) -> OnLeave the outgoing root -> install the incoming scene's root:
        // for Port via PortHudService.Open, for Home/Ocean via SetRoot + OnEnter. Tray state is
        // intentionally dropped on a scene swap (the overlay leave/return shortcut path lives in
        // HudManager history, NOT here).
        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            if (!persistentHudCreated)
            {
                return;
            }

            // Only Home / Ocean / Port drive HUD state; ignore any other active-scene flip.
            HudViewBase incoming = ResolveSceneHud(next.name);
            if (incoming == null)
            {
                return;
            }

            // The friend-visit flag in effect for the INCOMING scene build. Resolved lazily
            // (resolver-only ctor). It is stable across this synchronous handler: GameSceneService
            // seeds/clears IFriendVisitState BEFORE its await LoadSceneAsync, so IsVisiting is
            // already final by the time this activeSceneChanged fires.
            bool incomingVisiting = resolver.Resolve<IReadOnlyFriendVisitState>().IsVisiting;

            // Visit-aware dedup: activeSceneChanged can fire redundantly, and a friend-visit
            // enter / go-home is a SAME-ROOT reload of HomesteadScene (previous == next ==
            // HomesteadScene), so ResolveSceneHud returns the SAME HomesteadHud already installed.
            // Return early ONLY when the root is unchanged AND the visiting-flag is unchanged. When
            // the flag DIFFERS on the same root, fall through to the OnLeave+OnEnter swap below so
            // HomesteadHud.OnEnterHud / PushBase re-runs and installs the visitor chrome (on enter)
            // or restores the homestead chrome (on go-home) — the persistent HUD is
            // DontDestroyOnLoad and never re-enters on its own for a same-root reload. This does not
            // touch the different-root Home<->Ocean<->Port path (incoming != currentRootHud), which
            // already swaps on identity regardless of the flag.
            if (incoming == currentRootHud && currentBaseVisiting == incomingVisiting)
            {
                return;
            }

            // Discard any open overlay before swapping scenes: the player is leaving the old scene,
            // so its overlay is dropped, not restored. RequestCloseTop routes through the active
            // overlay's own Close() (which disposes its HudOverlayState entry + resets its IsActive
            // state), so no stale entry advertises the wrong title/currency/chrome over the new
            // scene, and the overlay can be reopened later. The bounded guard protects against a
            // pathological non-converging stack. After this the nav history is empty, so the
            // ForceCloseAll below is a no-op (kept only as a defensive net).
            IHudOverlayState overlay = resolver.Resolve<IHudOverlayState>();
            int closeGuard = 0;
            while (overlay.IsActive.Value && closeGuard++ < 8)
            {
                overlay.RequestCloseTop();
            }

            HudManager hudManager = resolver.Resolve<HudManager>();
            hudManager.ForceCloseAll();
            resolver.Resolve<IBottomTrayService>().Close();

            // C4: leaving PortScene must route through PortHudService.Close() so the Port base entry
            // (installed by Open's PushBase) is disposed and PortHudState.IsActive is cleared. The
            // generic teardown above does NOT reach it — Port's base is not a closeable overlay the
            // RequestCloseTop loop pops. Close()'s hudManager.GoBack() is a harmless no-op (Port was
            // SetRoot with no history). Without this, Port's base would leak under the incoming
            // scene's base and IsActive (read by UiViewVisibilityState → TrackStore) would stay
            // stuck true.
            bool fromPort = currentRootHud != null && currentRootHud == resolver.Resolve<PortHudView>();
            bool toPort = next.name == SceneNames.Port;
            currentRootHud?.OnLeave();
            if (fromPort && !toPort)
            {
                resolver.Resolve<IPortHudService>().Close();
            }

            if (toPort)
            {
                // Install Port as the feature root via its service (PushBase + SetRoot + OnEnter +
                // IsActive), using the port GameSceneService.LoadPortAsync seeded into PortHudState.
                resolver.Resolve<IPortHudService>().Open(
                    resolver.Resolve<IReadOnlyPortHudState>().CurrentPort);
                currentRootHud = resolver.Resolve<PortHudView>();
            }
            else
            {
                // Home / Ocean: SetRoot the incoming thin HUD and OnEnter it (which pushes its base
                // entry — currency + chrome incl. its medal group — and wires facility routing).
                // For a same-root Homestead reload this re-runs HomesteadHud.OnEnterHud, which reads
                // IFriendVisitState and pushes the visitor OR homestead chrome accordingly.
                hudManager.SetRoot(incoming);
                incoming.OnEnter(null);
                currentRootHud = incoming;
            }

            // Record the visiting-flag the freshly-installed base was built against, so the next
            // same-root reload diffs against the correct value.
            currentBaseVisiting = incomingVisiting;
        }

        // Resolve the root HudViewBase for a gameplay scene name, or null for any non-gameplay
        // scene. Home/Ocean resolve their thin scene-default HUDs; Port resolves PortHudView (whose
        // base entry + IsActive are owned by PortHudService, not a bare OnEnter).
        private HudViewBase ResolveSceneHud(string sceneName)
        {
            if (sceneName == SceneNames.Homestead)
            {
                return resolver.Resolve<HomesteadHud>();
            }
            if (sceneName == SceneNames.Ocean)
            {
                return resolver.Resolve<OceanHud>();
            }
            if (sceneName == SceneNames.Port)
            {
                return resolver.Resolve<PortHudView>();
            }
            return null;
        }
    }
}
