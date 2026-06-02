using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using UnityEngine.SceneManagement;

namespace FS1.Core.Navigation
{
    /// <summary>
    /// The sole sanctioned site for SceneManager calls outside BootstrapController
    /// (CLIENT_RULE §10.9). Beyond the legacy synchronous loads it owns the gated
    /// login→Homestead transition coordinator, which keeps LoginScene visible until
    /// every async homestead visual is loaded and placed.
    /// </summary>
    public sealed class GameSceneService : IGameSceneService
    {
        public const string LoginSceneName = "LoginScene";
        public const string HomesteadSceneName = "HomesteadScene";
        public const string OceanSceneName = "OceanScene";

        private readonly ISceneReadinessGate gate;
        private readonly IGameplayInputBlockState inputBlock;

        // The coordinator OWNS the transition token — it never accepts a caller's
        // CancellationToken. The Steam callers pass LoginView.GetCancellationTokenOnDestroy
        // into LoginAsync; if that token reached the reveal tail, unloading LoginScene would
        // destroy LoginView and FIRE the token, skipping the "SceneLoading" block-clear →
        // input/camera blocked forever in Homestead. A coordinator-owned CTS, fresh per
        // attempt, closes that soft-lock.
        private CancellationTokenSource transitionCts;

        // Read by ProjectLifetimeScope.OnSceneLoaded to discriminate the login→Homestead
        // additive transition (defer the persistent HUD until reveal) from sync/Ocean
        // entries (create the HUD inline as before). Set true immediately BEFORE the
        // additive LoadSceneAsync so OnSceneLoaded — which fires as that await completes —
        // already observes it; cleared once the deferred HUD-resolve runs (success) or in
        // the failure path so a later entry is not poisoned.
        public bool DeferHudToReveal { get; private set; }

        // Raised AFTER the LoginScene unload on the success path so ProjectLifetimeScope
        // runs its once-only persistent-HUD resolve sequence at reveal (not over the
        // covered, still-building scene). Invoked synchronously — the handler creates the
        // HUD before the invocation returns.
        public event Action HomesteadRevealed;

        public GameSceneService(ISceneReadinessGate gate, IGameplayInputBlockState inputBlock)
        {
            this.gate = gate;
            this.inputBlock = inputBlock;
        }

        public void LoadLogin() => SceneManager.LoadScene(LoginSceneName);

        public void LoadHomestead() => SceneManager.LoadScene(HomesteadSceneName);

        public void LoadOcean() => SceneManager.LoadScene(OceanSceneName);

        public async UniTask LoadHomesteadAsync()
        {
            // Fresh coordinator-owned token per attempt. A CTS cannot be reused after
            // cancel/dispose, so dispose the prior one and new up a clean source.
            transitionCts?.Dispose();
            transitionCts = new CancellationTokenSource();

            // Clear any stale tokens/failure from a previous (failed) attempt.
            gate.Reset();

            // Suppress gameplay input + force camera-drag off under the cover. The
            // coordinator owns these blockers (CLIENT_RULE §3 — the ViewModel must not
            // mutate gameplay Application State); the finally below is the single,
            // unconditional clear site that closes the soft-lock.
            inputBlock.SetMovementBlocker("SceneLoading", true);
            inputBlock.SetCameraDragForce("SceneLoading", true);

            // Defer the persistent HUD until reveal. Set BEFORE the additive load so
            // OnSceneLoaded (fires as the load await completes) sees the flag.
            DeferHudToReveal = true;

            bool revealed = false;
            try
            {
                // Additive so LoginScene stays loaded as the opaque cover. The scene's
                // build callback runs here, registering all three pending tokens before
                // the await below begins. ToUniTask bridges Unity's AsyncOperation to the
                // UniTask await (project pattern).
                await SceneManager.LoadSceneAsync(HomesteadSceneName, LoadSceneMode.Additive)
                    .ToUniTask(cancellationToken: transitionCts.Token);

                // Block until every async homestead visual reports ready. Throws
                // TimeoutException on a hang or the captured load exception on a hard
                // failure; OperationCanceledException propagates if the coordinator cancels.
                await gate.WaitUntilReadyAsync(transitionCts.Token);

                // SUCCESS PATH — past this point a late cancel must NOT undo the reveal, so
                // the reveal tail runs WITHOUT a cancellation token (CancellationToken.None).
                Scene homestead = SceneManager.GetSceneByName(HomesteadSceneName);
                if (homestead.IsValid())
                {
                    SceneManager.SetActiveScene(homestead);
                }

                // Reveal: drop the LoginScene cover. Runs token-free so it completes
                // atomically — never under a caller UI-destroy token (the soft-lock root).
                await SceneManager.UnloadSceneAsync(LoginSceneName).ToUniTask();
                revealed = true;

                // Run the deferred persistent-HUD resolve AFTER the LoginScene unload so
                // the HUD never flashes over the spinner. Synchronous handler.
                DeferHudToReveal = false;
                HomesteadRevealed?.Invoke();
            }
            catch (Exception) when (!revealed)
            {
                // PRE-REVEAL FAILURE (revealed == false): timeout, thrown load exception, or a
                // pre-reveal cancel — LoginScene is still the visible cover. Unload the PARTIAL
                // HomesteadScene and reset the gate so a retry is clean, then rethrow so
                // LoginViewModel surfaces error + retry over the still-present LoginScene.
                Scene partial = SceneManager.GetSceneByName(HomesteadSceneName);
                if (partial.IsValid() && partial.isLoaded)
                {
                    // Token-free so the cleanup unload always completes even when the
                    // failure WAS a cancel of transitionCts.
                    await SceneManager.UnloadSceneAsync(HomesteadSceneName).ToUniTask();
                }
                gate.Reset();
                throw;
            }
            catch (Exception e)
            {
                // POST-REVEAL FAILURE (revealed == true): the only throw-capable step left is
                // the synchronous deferred HUD resolve (HomesteadRevealed). The user is already
                // legitimately in HomesteadScene and LoginScene is unloaded — we must NOT unload
                // the entered scene or rethrow into LoginViewModel (which would show a login
                // error over no scene). Log and swallow so the player keeps the scene (with a
                // possibly partial HUD) rather than being stranded on a black screen.
                UnityEngine.Debug.LogException(e);
            }
            finally
            {
                // ALWAYS clears the "SceneLoading" block — on success AND failure AND
                // cancel — so a throw/cancel can never strand the input lock. On failure
                // also clear DeferHudToReveal so the next entry is not poisoned (a sync
                // Ocean/SessionRecovery entry must create its HUD inline).
                inputBlock.SetMovementBlocker("SceneLoading", false);
                inputBlock.SetCameraDragForce("SceneLoading", false);
                if (!revealed)
                {
                    DeferHudToReveal = false;
                }
            }
        }
    }
}
