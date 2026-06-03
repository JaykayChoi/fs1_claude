#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer;

namespace FS1.Backend.Local
{
    // Persistent DontDestroyOnLoad driver that accumulates ACTIVE gameplay time for the
    // loaded offline save and periodically persists it to save_files.playtime_seconds, so the
    // Steam Load/Save popup shows real playtime instead of always 0m.
    //
    // "Active" = BuildMode.Steam AND a save is loaded (HasActiveContext) AND the app has focus
    // AND the active scene is a gameplay scene (Homestead/Ocean). Login/Bootstrap screens,
    // unfocused/backgrounded time, and — with ProjectSettings.runInBackground=0 — the paused
    // wall-clock gap while unfocused are all excluded (see OnApplicationFocus).
    //
    // Persistence cadence: a flush every FlushIntervalSeconds of accumulated ACTIVE time
    // (crash-resilient — worst-case loss < the interval) PLUS a flush on every session-end
    // signal (focus loss / pause / leaving a gameplay scene / app quit). A flush is one
    // lightweight save_files UPDATE via ISaveBackend.UpdatePlaytimeAsync — no save blob, no
    // .bak refresh.
    //
    // Registration (mirrors SteamCallbacksDriver): RegisterComponentOnNewGameObject +
    // DontDestroyOnLoad in ProjectLifetimeScope's #if FS1_INCLUDE_LOCALBACKEND branch. Deps
    // arrive via the [Inject] Construct METHOD — a constructor is never injected on a
    // RegisterComponentOnNewGameObject MonoBehaviour. In Dev/Release the driver still exists
    // but stays inert because BuildMode.Current != Steam.
    public sealed class PlaytimeTracker : MonoBehaviour
    {
        // Flush after this many seconds of accumulated ACTIVE play. Bounds the worst-case
        // playtime lost to a hard crash (no graceful session-end flush) to < this value.
        private const double FlushIntervalSeconds = 60.0;

        // Per-sample delta clamp handed to the accumulator (seconds). See PlaytimeAccumulator:
        // a single Update gap longer than this is treated as a pause/stall and the excess is
        // discarded, so a missed focus callback can never inject a huge gap as play time.
        private const double MaxSampleDeltaSeconds = 2.0;

        private readonly PlaytimeAccumulator accumulator =
            new PlaytimeAccumulator(MaxSampleDeltaSeconds);

        private ISaveBackend saveBackend;
        private IReadOnlyActiveSaveContext activeSaveContext;
        private IReadOnlyBuildModeState buildMode;

        // True while the app has focus / is not paused. Updated by OnApplicationFocus /
        // OnApplicationPause. Starts true (the app has focus at startup).
        private bool appActive = true;

        // Cached "active scene is a gameplay scene" gate, refreshed on activeSceneChanged.
        private bool isGameplayScene;

        // The save the accumulator is currently attributing time to. When the active save
        // changes (logout → load a different save) the accumulator is reset so no remainder
        // leaks across saves.
        private SaveId? trackedSaveId;

        // Re-entrancy guard so a periodic fire-and-forget flush cannot overlap a session-end
        // flush (both would PeekWholeSeconds the same value and double-write). The loop is
        // single-threaded, so a bool flipped before the first await is sufficient.
        private bool isFlushing;

        private CancellationToken destroyToken;

        [Inject]
        public void Construct(
            ISaveBackend saveBackend,
            IReadOnlyActiveSaveContext activeSaveContext,
            IReadOnlyBuildModeState buildMode)
        {
            this.saveBackend = saveBackend;
            this.activeSaveContext = activeSaveContext;
            this.buildMode = buildMode;
        }

        private void Awake()
        {
            // Awake can run BEFORE [Inject] Construct on a RegisterComponentOnNewGameObject
            // component, so every field touched here is null-guarded.
            destroyToken = this.GetCancellationTokenOnDestroy();
            isGameplayScene = IsGameplayScene(SceneManager.GetActiveScene().name);
            trackedSaveId = activeSaveContext != null ? activeSaveContext.ActiveSaveId : null;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void Update()
        {
            // Construct fills the deps after Awake; wait for them.
            if (saveBackend == null)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;

            // A save switch (logout → load another save) must not carry the prior save's
            // unattributed remainder onto the new save. Leaving gameplay already flushed the
            // prior save (OnActiveSceneChanged), so any remainder here is sub-second; drop it.
            SaveId? current = activeSaveContext.ActiveSaveId;
            if (current != trackedSaveId)
            {
                accumulator.Reset();
                trackedSaveId = current;
            }

            accumulator.Sample(IsActive(), now);

            if (accumulator.UnflushedSeconds >= FlushIntervalSeconds)
            {
                FlushAsync().Forget();
            }
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        }

        // Unity raises this on focus gain/loss. With ProjectSettings.runInBackground=0 the
        // player loop is suspended while unfocused, so the wall clock advances but Update does
        // not — closing the segment here makes the next active sample start a FRESH segment on
        // resume, excluding the unfocused gap. Then flush what we have before a possible
        // suspend. (A spurious play-mode-entry focus toggle is harmless: the accumulator is
        // empty, so the flush is a no-op.)
        private void OnApplicationFocus(bool hasFocus)
        {
            SetAppActive(hasFocus);
        }

        // Mobile/standalone pause mirror of focus (paused == not active).
        private void OnApplicationPause(bool pauseStatus)
        {
            SetAppActive(!pauseStatus);
        }

        // Best-effort final flush. The async DB write is not guaranteed to complete before
        // process exit, which is why the periodic tick + focus-loss flush are the robust
        // guarantee; this only narrows the tail on a graceful quit.
        private void OnApplicationQuit()
        {
            if (saveBackend == null)
            {
                return;
            }

            accumulator.Sample(false, Time.realtimeSinceStartupAsDouble);
            FlushAsync().Forget();
        }

        private void SetAppActive(bool nowActive)
        {
            appActive = nowActive;
            if (!nowActive && saveBackend != null)
            {
                // Close the segment so the paused gap is excluded, then persist the remainder.
                accumulator.Sample(false, Time.realtimeSinceStartupAsDouble);
                FlushAsync().Forget();
            }
        }

        private void OnActiveSceneChanged(Scene from, Scene to)
        {
            bool wasGameplay = isGameplayScene;
            isGameplayScene = IsGameplayScene(to.name);

            // Leaving a gameplay scene (e.g. gameplay → LoginScene) is the REAL session-end
            // signal for the return-to-login flow — the active-save context is NOT cleared on
            // that path — so flush the remainder now rather than waiting for the next tick.
            if (wasGameplay && !isGameplayScene && saveBackend != null)
            {
                accumulator.Sample(false, Time.realtimeSinceStartupAsDouble);
                FlushAsync().Forget();
            }
        }

        private bool IsActive()
        {
            return buildMode != null
                && buildMode.Current == BuildMode.Steam
                && appActive
                && isGameplayScene
                && activeSaveContext != null
                && activeSaveContext.HasActiveContext;
        }

        private static bool IsGameplayScene(string sceneName)
        {
            return sceneName == GameSceneService.HomesteadSceneName
                || sceneName == GameSceneService.OceanSceneName;
        }

        // Persists the whole accumulated seconds, subtracting them from the accumulator ONLY
        // after the write succeeds — so a failed/cancelled write never silently loses time.
        // Fire-and-forget at every call site: the single UPDATE commits in milliseconds, well
        // inside the gameplay→login navigation window, so the Load popup reflects the latest
        // value without the caller having to await.
        private async UniTaskVoid FlushAsync()
        {
            // A bool guard (set before the first await) keeps a periodic flush from overlapping
            // a session-end flush — both would peek the same whole seconds and double-write.
            if (isFlushing)
            {
                return;
            }

            long whole = accumulator.PeekWholeSeconds();
            if (whole <= 0L)
            {
                return;
            }
            if (activeSaveContext == null || !activeSaveContext.HasActiveContext)
            {
                return;
            }

            isFlushing = true;
            try
            {
                await saveBackend.UpdatePlaytimeAsync(whole, destroyToken);
                accumulator.Consume(whole);
            }
            catch (OperationCanceledException)
            {
                // Tracker destroyed mid-write; drop quietly.
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                isFlushing = false;
            }
        }
    }
}
#endif
