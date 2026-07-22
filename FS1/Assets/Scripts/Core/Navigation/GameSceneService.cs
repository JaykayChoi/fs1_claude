using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.Network.L2C;
using UnityEngine.SceneManagement;

namespace FS1.Core.Navigation
{
    /// <summary>
    /// The sole sanctioned site for SceneManager calls outside BootstrapController
    /// (CLIENT_RULE §10.9). Beyond the legacy synchronous loads it owns the gated
    /// transition coordinator, used by the login→Homestead transition (which keeps
    /// LoginScene visible until every async homestead visual is loaded), the in-game
    /// Home↔Ocean transitions (which cover the swap with a persistent loading overlay
    /// until the destination is fully visually ready), and LoadPortAsync (foreign-port entry).
    /// </summary>
    public sealed class GameSceneService : IGameSceneService
    {
        private readonly ISceneReadinessGate gate;
        private readonly IGameplayInputBlockState inputBlock;

        // Seeded with the target port at the top of LoadPortAsync so the persistent-HUD
        // coordinator can read IReadOnlyPortHudState.CurrentPort and show the Port HUD as the
        // PortScene root on reveal. This is the only feature-state dependency on this otherwise
        // navigation-narrow service — carrying the port through the shared
        // PortHudState is cheaper than threading it into every caller + the coordinator.
        private readonly IPortHudState portHudState;

        // The friend-visit navigation state (친구 마을 방문). SetVisiting before an enter/re-visit
        // reload, Clear before the go-home reload; read at scene build by the visitor-aware systems.
        private readonly IFriendVisitState friendVisitState;

        // The in-game overlay cover. Injected as the interface (DI convention).
        // Login passes overlay NO-OPs (LoginScene itself is the cover); the
        // in-game transitions use overlay.Show / overlay.Hide as the cover.
        private readonly ILoadingOverlay overlay;

        // The coordinator OWNS the transition token — it never accepts a caller's
        // CancellationToken. The Steam callers pass LoginView.GetCancellationTokenOnDestroy
        // into LoginAsync; if that token reached the reveal tail, unloading LoginScene would
        // destroy LoginView and FIRE the token, skipping the "SceneLoading" block-clear →
        // input/camera blocked forever in Homestead. A coordinator-owned CTS, fresh per
        // attempt, closes that soft-lock.
        private CancellationTokenSource transitionCts;

        // Re-entrancy guard (AC9). Set true SYNCHRONOUSLY at the top of
        // RunGatedTransitionAsync — before the first await — and cleared in the
        // always-run finally. Because Unity is single-threaded and the guard flips
        // before any suspension point, a second request arriving on a later frame
        // (double-tap, or an automatic trigger during a manual nav) sees it true and
        // no-ops: the singleton gate is never Reset() mid-flight, the overlay is
        // never double-shown / stranded, and no double additive-load can occur.
        private bool transitionInFlight;

        // Read by ProjectLifetimeScope.OnSceneLoaded to discriminate the login→Homestead
        // additive transition (defer the persistent HUD until reveal) from sync/Ocean
        // entries (create the HUD inline as before). Set true immediately BEFORE the
        // additive LoadSceneAsync so OnSceneLoaded — which fires as that await completes —
        // already observes it; cleared once the deferred HUD-resolve runs (success) or in
        // the failure path so a later entry is not poisoned.
        //
        // TOUCHED ONLY BY THE LOGIN REVEAL TAIL (LoadHomesteadAsync). The shared routine
        // and the in-game tails never reference it — the in-game Home target uses the
        // overlay cover and keeps the HUD alive throughout (AC12), so it must not defer
        // or re-resolve the HUD.
        public bool DeferHudToReveal { get; private set; }

        // Raised AFTER the LoginScene unload on the success path so ProjectLifetimeScope
        // runs its once-only persistent-HUD resolve sequence at reveal (not over the
        // covered, still-building scene). Invoked synchronously — the handler creates the
        // HUD before the invocation returns. LOGIN-ONLY, like DeferHudToReveal.
        public event Action HomesteadRevealed;

        public GameSceneService(
            ISceneReadinessGate gate,
            IGameplayInputBlockState inputBlock,
            ILoadingOverlay overlay,
            IPortHudState portHudState,
            IFriendVisitState friendVisitState)
        {
            this.gate = gate;
            this.inputBlock = inputBlock;
            this.overlay = overlay;
            this.portHudState = portHudState;
            this.friendVisitState = friendVisitState;
        }

        public void LoadLogin() => SceneManager.LoadScene(SceneNames.Login);

        public void LoadHomestead() => SceneManager.LoadScene(SceneNames.Homestead);

        public void LoadOcean() => SceneManager.LoadScene(SceneNames.Ocean);

        public async UniTask LoadHomesteadAsync()
        {
            // The login reveal tail is its OWN closure (B1′): SetActiveScene(Homestead) →
            // unload LoginScene (the cover drop) → set revealed → DeferHudToReveal=false +
            // HomesteadRevealed. Byte-for-byte the shipped sequence — AC10 is structural,
            // not documentary, because this closure is the SOLE site touching
            // DeferHudToReveal / HomesteadRevealed.
            bool revealed = false;

            async UniTask LoginRevealTailAsync()
            {
                // SUCCESS PATH — past this point a late cancel must NOT undo the reveal, so
                // the reveal tail runs WITHOUT a cancellation token (CancellationToken.None).
                Scene homestead = SceneManager.GetSceneByName(SceneNames.Homestead);
                if (homestead.IsValid())
                {
                    SceneManager.SetActiveScene(homestead);
                }

                // Reveal: drop the LoginScene cover. Runs token-free so it completes
                // atomically — never under a caller UI-destroy token (the soft-lock root).
                await SceneManager.UnloadSceneAsync(SceneNames.Login).ToUniTask();
                // Point of no return — set BEFORE the synchronous HUD resolve so a throw in
                // HomesteadRevealed routes to the post-reveal catch, not the cleanup catch.
                revealed = true;

                // Run the deferred persistent-HUD resolve AFTER the LoginScene unload so
                // the HUD never flashes over the spinner. Synchronous handler.
                DeferHudToReveal = false;
                HomesteadRevealed?.Invoke();
            }

            try
            {
                // Login's "cover" is the LoginScene itself, kept visible by NOT unloading it
                // until the tail. So showCover only sets DeferHudToReveal=true (BEFORE the
                // additive load so OnSceneLoaded sees it); there is nothing to hide (the tail
                // unloads LoginScene). DeferHudToReveal / HomesteadRevealed are touched ONLY
                // in this method — never in the shared routine or the in-game tail (AC10).
                await RunGatedTransitionAsync(
                    SceneNames.Homestead,
                    LoginRevealTailAsync,
                    () => revealed,
                    // Login's failure handling: pre-reveal failures rethrow to LoginViewModel
                    // (error + retry over the still-present LoginScene), post-reveal failures
                    // log-and-swallow. Its OWN semantics, not a new enum value (AC10).
                    TransitionFailureMode.RethrowToCaller,
                    showCover: () => DeferHudToReveal = true,
                    hideCover: null);
            }
            finally
            {
                // Clear DeferHudToReveal on any pre-reveal exit (a rethrown failure included)
                // so the next entry is not poisoned (a sync Ocean/SessionRecovery entry must
                // create its HUD inline). On success the login tail already cleared it. Login
                // is single-source so this finally never races a concurrent login transition.
                if (!revealed)
                {
                    DeferHudToReveal = false;
                }
            }
        }

        public async UniTask LoadOceanAsync()
        {
            // Home→Ocean nav (manual). The overlay covers the swap; reveal happens only
            // after OceanScene reports local-ready (tilemap + landmask + ship seeded +
            // port markers — NOT the /fleet/path round-trip).
            await RunInGameTransitionAsync(
                SceneNames.Ocean, SceneNames.Homestead, TransitionFailureMode.StayAndToast);
        }

        public async UniTask LoadHomesteadFromGameAsync(TransitionFailureMode failureMode)
        {
            // Ocean→Home. Manual callers (Homestead nav) pass StayAndToast; automatic
            // callers (port-entry / fleet-arrival) pass ProceedAfterTimeout so an arrival
            // can never strand the player. Uses the OVERLAY cover + the in-game tail — it
            // does NOT touch DeferHudToReveal / HomesteadRevealed (those are login-only);
            // the HUD stays alive throughout (AC12).
            await RunInGameTransitionAsync(
                SceneNames.Homestead, SceneNames.Ocean, failureMode);
        }

        public async UniTask LoadPortAsync(CmsPortRow port)
        {
            // Fail-safe: a null port would load PortScene with no Port HUD to root (the coordinator's
            // Open(null) early-returns) — a blank screen. No caller passes null today, but guard so a
            // future one cannot strand the player on an empty scene.
            if (port == null)
            {
                return;
            }

            // Seed the target port BEFORE the gated swap (synchronously, before the first await) so
            // it is in place when activeSceneChanged fires in the reveal tail — that is where
            // PersistentHudCoordinator reads IReadOnlyPortHudState.CurrentPort and opens the Port
            // HUD as the PortScene root. PortHudService.Open re-seeds it idempotently.
            portHudState.SetCurrentPort(port);

            // Source-to-unload = the currently active scene, so this works from BOTH OceanScene
            // (port click / popup-enter) and HomesteadScene (ocean button when a foreign port is
            // enterable). StayAndToast: user-initiated entry with a re-tappable surface behind the
            // cover — never ProceedAfterTimeout (which would LoadScene(Port) non-additively and
            // nuke the source scene on a hang).
            await RunInGameTransitionAsync(
                SceneNames.Port, SceneManager.GetActiveScene().name, TransitionFailureMode.StayAndToast);
        }

        public async UniTask LoadFriendVisitAsync(FriendVisit payload)
        {
            // Empty visit (Steam release single-player has no other players, so friend/visit returns
            // an empty payload; a real friend with zero placed facilities is likewise un-visitable):
            // block the transition and toast rather than dropping the player into a blank homestead.
            if (payload == null || payload.Facilities == null || payload.Facilities.Count == 0)
            {
                ToastMsg.Show(CmsLocalizedVisitUnavailable());
                return;
            }

            // If a gated transition is ALREADY running (any Home↔Ocean/Port/Login swap, or a friend
            // visit/return already in flight), drop this request WITHOUT mutating the visit state:
            // RunGatedReloadAsync would no-op on its re-entrancy guard, so seeding IsVisiting here would
            // strand it (flag flipped true, but no reload, so the live IsVisiting readers — owned-area /
            // cloud / map-config — desync from the still-running OWN scene). Unity is single-threaded
            // and there is no await between this read and RunGatedReloadAsync's own guard, so it is
            // consistent with it.
            if (transitionInFlight)
            {
                return;
            }

            // Seed BEFORE the reload (synchronously, before the first await) so the fresh
            // HomesteadLifetimeScope.Configure observes IsVisiting == true as it rebuilds. Re-visit
            // (A → B) reseeds here; the full reload clears A's spawned world.
            friendVisitState.SetVisiting(payload);
            await RunGatedReloadAsync(SceneNames.Homestead);
        }

        public async UniTask ReturnFromFriendVisitAsync()
        {
            // Same re-entrancy guard as LoadFriendVisitAsync: if a gated transition is already running,
            // drop this without clearing the visit state (clearing + a no-op reload would flip
            // IsVisiting false while the in-flight scene stays the friend's — a desync).
            if (transitionInFlight)
            {
                return;
            }

            // Go home: clear the visit state FIRST so the fresh scope rebuilds in OWN mode, then
            // full-reload HomesteadScene. The player's own facilities/systems come from the untouched
            // singleton Stores, so returning needs no extra state.
            friendVisitState.Clear();
            await RunGatedReloadAsync(SceneNames.Homestead);
        }

        // Shared shape for both in-game directions: overlay cover + in-game reveal tail
        // (SetActive(target) → unload the OLD scene → set revealed). Factored so the two
        // public in-game methods are one-line delegations supplying only their
        // target/source/failure-mode — the soft-lock-proof scaffolding is the single
        // RunGatedTransitionAsync below.
        private async UniTask RunInGameTransitionAsync(
            string targetScene, string sceneToUnload, TransitionFailureMode failureMode)
        {
            // Same-scene guard (defense-in-depth). A transition into the scene that is ALREADY
            // active is a no-op request, and proceeding would additively load a SECOND copy of
            // it (the reveal tail's unload targets the OTHER scene, which isn't loaded, so the
            // duplicate is never cleaned up → two OceanScenes, two AudioListeners, a wedged
            // overlay). The nav buttons are scene-gated so the UI cannot normally issue this,
            // but an automatic trigger or a stale-UI edge must never corrupt the scene list.
            if (SceneManager.GetActiveScene().name == targetScene)
            {
                return;
            }

            bool revealed = false;

            async UniTask InGameRevealTailAsync()
            {
                // SUCCESS PATH — token-free so a late cancel cannot undo the reveal.
                Scene target = SceneManager.GetSceneByName(targetScene);
                if (target.IsValid())
                {
                    SceneManager.SetActiveScene(target);
                }

                // Unload the OLD scene. The overlay (not this scene) was the cover, so the
                // overlay's hideCover in the shared finally is what un-covers the reveal.
                Scene old = SceneManager.GetSceneByName(sceneToUnload);
                if (old.IsValid() && old.isLoaded)
                {
                    await SceneManager.UnloadSceneAsync(sceneToUnload).ToUniTask();
                }
                // Point of no return.
                revealed = true;
            }

            await RunGatedTransitionAsync(
                targetScene,
                InGameRevealTailAsync,
                () => revealed,
                failureMode,
                // In-game cover = the persistent overlay. No EventSystem juggling is needed: in
                // this project only OceanScene ships an EventSystem and HomesteadScene ships none,
                // so the additive overlap is never two-active. The "2 event systems" warning seen
                // earlier came from a DUPLICATE OceanScene (a stale-nav re-entry additively loading
                // a second copy), which the same-scene guard above + the NavButtonsSection
                // activeSceneChanged visibility fix now prevent at the source. (Login passes its
                // own DeferHud showCover / null hideCover instead.)
                showCover: overlay.Show,
                hideCover: overlay.Hide);
        }

        // The single audited soft-lock-proof scaffolding shared by ALL gated transitions
        // (login + both in-game directions). It owns ONLY the invariant control flow; the
        // DIVERGENT reveal sequence is the passed-in `revealTail` delegate (B1′), never an
        // enum the routine switches on — so login's tail and the in-game tail are different
        // closures the routine cannot collapse. `isRevealed` lets the pre-reveal catch read
        // the flag the tail sets at its point of no return.
        private async UniTask RunGatedTransitionAsync(
            string targetScene,
            Func<UniTask> revealTail,
            Func<bool> isRevealed,
            TransitionFailureMode failureMode,
            Action showCover,
            Action hideCover)
        {
            // Re-entrancy check (AC9), SYNCHRONOUS and BEFORE any state mutation. Unity is
            // single-threaded and there is no await between this check and the
            // transitionInFlight = true below, so a second request arriving on a later frame
            // (double-tap, or an automatic trigger during a manual nav) sees it true and returns
            // immediately — the gate is never Reset() mid-flight, the cover never
            // double-shown/stranded, no double additive-load. This early return is the ONLY
            // statement outside the try, so it can never touch an in-flight transition's state.
            if (transitionInFlight)
            {
                return;
            }

            // EVERYTHING below runs INSIDE the try so the finally is the TRUE single guaranteed
            // clear site (this design's core invariant). If any setup statement throws — most
            // plausibly inputBlock.Set* synchronously invoking a binder that touches a
            // being-destroyed scene object during the additive overlap, or showCover — the
            // finally still clears transitionInFlight / the cover / the input block. Were the
            // setup OUTSIDE the try, such a throw would skip the finally and leave
            // transitionInFlight stuck true forever → every later transition no-ops → the whole
            // nav system dead for the session, overlay + input lock stranded, unrecoverable
            // without a relog.
            try
            {
                transitionInFlight = true;

                // Fresh coordinator-owned token per attempt. A CTS cannot be reused after
                // cancel/dispose, so dispose the prior one and new up a clean source.
                transitionCts?.Dispose();
                transitionCts = new CancellationTokenSource();

                // Clear any stale tokens/failure from a previous (failed) attempt.
                gate.Reset();

                // Sentinel token registered IMMEDIATELY after Reset() and released IMMEDIATELY
                // after LoadSceneAsync returns (after the build callback has run and all real
                // loaders have registered their own tokens). This closes a sticky-completion
                // race in SceneReadinessGate: TryComplete fires TrySetResult the FIRST time
                // pending drains to 0, and that result is sticky until the next Reset(). When a
                // loader completes synchronously inside the build callback (cached assets — e.g.
                // all three Homestead loaders finishing inline), the first one to drain pending
                // to 0 fires TrySetResult; a subsequent loader that registers AFTER that point
                // would find the source already completed, making WaitUntilReadyAsync return
                // immediately despite pending > 0 → premature reveal / pop-in. Keeping pending
                // >= 1 throughout the register+sync-ready window prevents any inline drain from
                // completing the source prematurely. All-cached: completes on the sentinel
                // release; mixed/async: completes on the last real loader; login (fresh, fully
                // async): the sentinel is a no-op overhead, not a behaviour change.
                object readinessSentinel = gate.RegisterPending("transition-sentinel");

                // Reveal the cover BEFORE the additive load so the two-scene/two-camera overlap
                // is occluded for the whole wait (AC4). Login passes null (LoginScene is the
                // cover); the in-game paths pass overlay.Show.
                showCover?.Invoke();

                // Suppress gameplay input + force camera-drag off under the cover. The
                // coordinator owns these blockers (CLIENT_RULE §3 — the ViewModel must not
                // mutate gameplay Application State); the finally below is the single,
                // unconditional clear site that closes the soft-lock.
                inputBlock.SetMovementBlocker("SceneLoading", true);
                inputBlock.SetCameraDragForce("SceneLoading", true);
                // Additive so the current scene (or LoginScene cover) stays loaded behind
                // the cover. The destination's build callback runs here, registering all
                // pending readiness tokens BEFORE the await below begins. ToUniTask bridges
                // Unity's AsyncOperation to the UniTask await (project pattern).
                await SceneManager.LoadSceneAsync(targetScene, LoadSceneMode.Additive)
                    .ToUniTask(cancellationToken: transitionCts.Token);

                // Release the sentinel now that the build callback has run and all real
                // loaders have registered. From this point WaitUntilReadyAsync will only
                // complete once every real loader also marks ready — no premature drain.
                gate.MarkReady(readinessSentinel);

                // The source scene and the just-loaded destination now coexist under the cover.
                // LoginScene and HomesteadScene each ship a camera AudioListener (OceanScene ships
                // none), so the login→Homestead additive overlap has TWO active and Unity logs
                // "There are 2 audio listeners in the scene" every frame for the whole readiness
                // wait. Unlike the (removed, inert) EventSystem juggle, this overlap is REAL.
                // Disable every AudioListener outside the destination so exactly the destination's
                // stays active for the wait and after reveal — the source's unloads with its
                // scene. Done HERE (same frame as the load, before the wait yields) so the two-
                // listener state never spans an audio update, so the warning never fires.
                DisableAudioListenersOutsideScene(targetScene);

                // Block until every async destination visual reports ready. Throws
                // TimeoutException on a hang or the captured load exception on a hard
                // failure; OperationCanceledException propagates if the coordinator cancels.
                await gate.WaitUntilReadyAsync(transitionCts.Token);

                // Hand off to the divergent reveal sequence (token-free — the success tail).
                await revealTail();
            }
            catch (Exception) when (!isRevealed())
            {
                // PRE-REVEAL FAILURE (revealed == false): a setup-time throw, timeout, thrown
                // load exception, or a pre-reveal cancel — the cover is still up. Unload the
                // PARTIAL destination (only if the additive load reached it) and reset the gate
                // so a retry is clean; gate.Reset() also clears the sentinel token.
                Scene partial = SceneManager.GetSceneByName(targetScene);
                if (partial.IsValid() && partial.isLoaded)
                {
                    // Token-free so the cleanup unload always completes even when the
                    // failure WAS a cancel of transitionCts.
                    await SceneManager.UnloadSceneAsync(targetScene).ToUniTask();
                }
                gate.Reset();

                switch (failureMode)
                {
                    case TransitionFailureMode.StayAndToast:
                        // Manual in-game nav: stay on the current scene, surface an error
                        // toast (it sorts ABOVE the overlay, which the shared finally hides),
                        // do NOT rethrow — re-tapping retries cleanly. The current scene is
                        // still loaded behind the cover, so the player keeps a usable scene.
                        ToastMsg.Show(CmsLocalizedSceneLoadError());
                        break;
                    case TransitionFailureMode.ProceedAfterTimeout:
                        // Automatic in-game trigger (port-entry / fleet-arrival): the caller
                        // cannot re-tap, so a "stay" would strand the player. Reveal the
                        // destination anyway (brief pop-in acceptable, AC8). The partial was
                        // unloaded above, so reload non-additively — single, terminal.
                        SceneManager.LoadScene(targetScene);
                        break;
                    case TransitionFailureMode.RethrowToCaller:
                    default:
                        // Login: rethrow so LoginViewModel surfaces error + retry over the
                        // still-present LoginScene cover (login's existing semantics, AC10).
                        throw;
                }
            }
            catch (Exception e)
            {
                // POST-REVEAL FAILURE (revealed == true): the destination is already revealed
                // and the old scene/cover is gone — we must NOT unload the entered scene or
                // rethrow (login would show an error over no scene). Log and swallow so the
                // player keeps the scene (with a possibly partial HUD) rather than being
                // stranded on a black screen.
                UnityEngine.Debug.LogException(e);
            }
            finally
            {
                // ALWAYS clears the "SceneLoading" block + hides the cover + drops the
                // re-entrancy guard — on success AND failure AND cancel — so a throw/cancel
                // can never strand the input lock or the overlay (AC5/AC9). hideCover hides
                // on failure too, so the overlay is never left covering the screen.
                inputBlock.SetMovementBlocker("SceneLoading", false);
                inputBlock.SetCameraDragForce("SceneLoading", false);
                hideCover?.Invoke();
                transitionInFlight = false;
            }
        }

        // A gated FULL RELOAD of a scene (non-additive LoadSceneMode.Single), used ONLY by the
        // friend-visit enter/return/re-visit flow. It shares the cover + readiness-gate +
        // re-entrancy primitives with RunGatedTransitionAsync but is a DISTINCT control flow — the
        // additive routine cannot serve it:
        //  - A Single load REPLACES the current scene (destroys it + activates the fresh one), so
        //    there is no additive overlap, no reveal-tail SetActive/unload, and — critically — the
        //    FAILURE path must NEVER unload the target (it is the ONLY loaded scene → black screen),
        //    unlike the additive catch which unloads the partial destination.
        //  - It has NO same-scene guard: Home→Home is the whole point — rebuild the scene so the fresh
        //    HomesteadLifetimeScope re-reads IFriendVisitState (visitor vs own mode).
        // The persistent HUD does NOT re-enter itself on a same-root reload; PersistentHudCoordinator
        // is made visit-aware to re-run OnEnterHud when IsVisiting changed (see its comments).
        private async UniTask RunGatedReloadAsync(string scene)
        {
            // Re-entrancy guard (shared with RunGatedTransitionAsync). Set synchronously before any
            // await; the always-run finally is the single clear site.
            if (transitionInFlight)
            {
                return;
            }

            try
            {
                transitionInFlight = true;

                transitionCts?.Dispose();
                transitionCts = new CancellationTokenSource();

                // Clear stale tokens, then hold a sentinel across the register+sync-ready window so an
                // inline loader completion cannot drain the gate to 0 prematurely (the same
                // sticky-completion race the additive routine guards — see its sentinel comment).
                gate.Reset();
                object readinessSentinel = gate.RegisterPending("reload-sentinel");

                // Cover BEFORE the load so the Single swap (old scene destroyed, fresh one built) is
                // occluded for the whole readiness wait; the finally lifts it.
                overlay.Show();
                inputBlock.SetMovementBlocker("SceneLoading", true);
                inputBlock.SetCameraDragForce("SceneLoading", true);

                // Non-additive: unloads the current scene, loads a fresh one (its build callback runs
                // here — registering readiness tokens BEFORE this await completes, the same timing the
                // additive path relies on), and sets it active. The fresh HomesteadLifetimeScope reads
                // IFriendVisitState during this load.
                await SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single)
                    .ToUniTask(cancellationToken: transitionCts.Token);

                gate.MarkReady(readinessSentinel);
                DisableAudioListenersOutsideScene(scene);

                // Block until every destination visual reports ready, then the finally lifts the cover.
                await gate.WaitUntilReadyAsync(transitionCts.Token);
            }
            catch (Exception e)
            {
                // Any failure (load throw, readiness timeout, cancel): with a Single reload the fresh
                // scene has ALREADY replaced the old one, so — unlike the additive catch — we must NOT
                // unload the target (it is the only scene). Log, reset the gate for the next
                // transition, and let the finally lift the cover on the fresh (possibly partial) scene.
                UnityEngine.Debug.LogException(e);
                gate.Reset();

                // A reload only fails on the friend visit enter / go-home path. Never leave the player
                // stranded in "visiting" mode on a half-built scene with no feedback: clear the visit
                // state (idempotent on go-home, which already cleared) and surface the same scene-load
                // error toast the additive transition uses.
                friendVisitState.Clear();
                ToastMsg.Show(CmsLocalizedSceneLoadError());
            }
            finally
            {
                // Single guaranteed clear site: drop the input block, lift the cover, release the
                // re-entrancy guard — on success AND failure AND cancel.
                inputBlock.SetMovementBlocker("SceneLoading", false);
                inputBlock.SetCameraDragForce("SceneLoading", false);
                overlay.Hide();
                transitionInFlight = false;
            }
        }

        // The user-facing "cannot visit" message (empty friend/visit payload — Steam release single-
        // player, or a friend with no placed facilities). Loc_FriendVisitUnavailable is authored
        // (KO+EN) in the CommonUI String Table by AddFriendVisitLocEntries; the last arg is the
        // missing-key/uninitialized sentinel (the key itself, per the ServerError/ConstraintMessage
        // convention), never an in-code translation (LOCALIZATION.md General).
        private static string CmsLocalizedVisitUnavailable()
        {
            return FS1.Cms.CmsLocalization.Get(
                "CommonUI", "Loc_FriendVisitUnavailable", "Loc_FriendVisitUnavailable");
        }

        // The user-facing scene-load failure message. Localized via the same one-shot
        // CmsLocalization lookup ToastMsg call sites use elsewhere; falls back to a Korean
        // default if the key is missing so the toast is never blank.
        private static string CmsLocalizedSceneLoadError()
        {
            return FS1.Cms.CmsLocalization.Get(
                "CommonUI", "Loc_SceneLoadFailed", "장면을 불러오지 못했습니다. 다시 시도해 주세요.");
        }

        // Disables every AudioListener that is NOT in the given scene, so the additive transition
        // overlap (source + destination both loaded under the cover) never has two active — Unity
        // warns "There are 2 audio listeners in the scene" every frame otherwise. The kept one is
        // the destination's, which survives the reveal; the disabled source listener unloads with
        // its scene. Re-disabling an already-disabled listener (FindObjectsInactive.Include) is a
        // no-op, so this is safe to call every transition.
        private static void DisableAudioListenersOutsideScene(string keepSceneName)
        {
            foreach (UnityEngine.AudioListener listener in
                UnityEngine.Object.FindObjectsByType<UnityEngine.AudioListener>(
                    UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None))
            {
                if (listener.gameObject.scene.name != keepSceneName)
                {
                    listener.enabled = false;
                }
            }
        }
    }
}
