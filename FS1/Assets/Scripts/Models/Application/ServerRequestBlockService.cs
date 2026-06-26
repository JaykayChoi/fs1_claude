using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend.Blocking;
using FS1.Cms;
using FS1.Core.Toast;
using FS1.Core.UI;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Enrollment wrapper a caller awaits to register a server request as
    /// blocking, with an exemption opt-out. Decorators call
    /// <c>Track(inner.X(...), "Domain.Method")</c>.
    /// </summary>
    public interface IServerRequestBlockService
    {
        UniTask<T> Track<T>(UniTask<T> inner, string routeLabel);
    }

    /// <summary>
    /// The single side-effect writer of the global server-request input blocker.
    /// It owns the registry's only time source (unscaled wall-clock), the orphan
    /// watchdog, the Stage-2 manual-release latch, and the one place that pushes
    /// state onto the gameplay-input keys + the overlay. Registered EXACTLY ONCE
    /// as a VContainer entry point so the Track-facing instance and the
    /// watchdog/overlay instance are the SAME object.
    ///
    /// Why an entry point: the watchdog must tick on the PlayerLoop even at
    /// timeScale==0 (pause/cutscene), and the side-effects must be live from boot.
    /// </summary>
    public sealed class ServerRequestBlockService
        : IServerRequestBlockService, IInitializable, ITickable, IDisposable
    {
        // The single GameplayInputBlockState key this service owns across all of
        // its gameplay-input dimensions. One key is enough — the block is a
        // single global concern, raised/dropped atomically.
        private const string BlockKey = "ServerRequest";

        // Orphan watchdog hard cap. A request still in flight this long (measured
        // on UNSCALED wall-clock) is presumed black-holed: its registry entry is
        // force-removed so it can never lock input forever. Tuned generous enough
        // to outlast the 3-retry SendWithRetry worst case (~10-12s).
        private const float TimeoutSec = 15f;

        // Stage-2 mark. A request still pending this long surfaces the manual
        // force-release affordance, well before the 15s hard cap, so the player
        // is never trapped behind a multi-second wait with no escape.
        private const float Stage2Sec = 5f;

        // Localization table + key for the orphan-timeout toast. The key is not
        // yet in CMS (user-managed); CmsLocalization.Get returns the fallback
        // until it is added, so this is safe today and self-documents the key to
        // add. Convention: code-driven message tables (LOCALIZATION.md §B2).
        private const string TimeoutToastTable = "ConstraintMessage";
        private const string TimeoutToastKey = "Loc_ServerResponseDelayed";
        private const string TimeoutToastFallback = "서버 응답이 지연되고 있습니다";

        private readonly IServerRequestBlockState state;
        private readonly IGameplayInputBlockState gameplayBlock;
        private readonly IInputBlockOverlay overlay;

        // Reused scratch buffer for the watchdog sweep's expired labels — avoids
        // a per-tick allocation. Only ever touched on the main thread (Tick).
        private readonly List<string> expiredLabelsScratch = new();

        // Stage-2 latch. Set true when the player force-releases; cleared only
        // when InFlightCount returns to 0 (disarm-until-drain). While true,
        // shouldBlock is forced false even though entries are still registered —
        // new tracked requests during the drain do NOT re-raise the block.
        private bool manuallyReleased;

        // Whether a request has crossed the Stage-2 mark this frame. Maintained
        // by Tick; read by the single writer so the affordance toggles in lockstep
        // with the rest of the side-effects.
        private bool stage2Armed;

        public ServerRequestBlockService(
            IServerRequestBlockState state,
            IGameplayInputBlockState gameplayBlock,
            IInputBlockOverlay overlay)
        {
            this.state = state;
            this.gameplayBlock = gameplayBlock;
            this.overlay = overlay;
        }

        public void Initialize()
        {
            // React to every block raise/drop (Register/Unregister flip IsBlocked)
            // through the one writer, plus the player's Stage-2 force-release.
            state.IsBlocked.ValueChanged += OnIsBlockedChanged;
            overlay.ForceReleaseRequested += OnForceReleaseRequested;

            // Establish the initial (unblocked) side-effect state at boot.
            ApplyState();
        }

        public void Dispose()
        {
            state.IsBlocked.ValueChanged -= OnIsBlockedChanged;
            overlay.ForceReleaseRequested -= OnForceReleaseRequested;
        }

        // Enroll a blocking request. Exempt routes forward straight to the inner
        // port with no registry touch. T is the port's response type
        // (e.g. NetworkResponse<L2C.FacilityMove>).
        public async UniTask<T> Track<T>(UniTask<T> inner, string routeLabel)
        {
            if (ServerRequestExemptions.IsExempt(routeLabel))
            {
                return await inner;
            }

            // Stamp the start on the UNSCALED wall-clock so a timeScale==0 state
            // can never stretch the 15s cutoff. Register flips IsBlocked, which
            // drives OnIsBlockedChanged -> ApplyState on this (main) thread.
            long id = state.Register(routeLabel, Time.unscaledTime);
            try
            {
                return await inner;
            }
            finally
            {
                // Release on the main thread. Both transports resume their
                // UniTask continuation on the captured (main) SyncContext — online
                // UnityWebRequest is PlayerLoop-based, localbackend follows the
                // documented LocalItemBackend main-thread resume (LOCALBACKEND.md
                // §6). SwitchToMainThread is a synchronous no-op when already on
                // main (no extra frame), and a hard guarantee if any future port
                // ever resumes off-main — without it an off-main Unregister would
                // corrupt the registry Dictionary / touch Unity API off-thread,
                // and a release-build Debug.Assert would be stripped (plan risk).
                await UniTask.SwitchToMainThread();
                state.Unregister(id);
            }
        }

        public void Tick()
        {
            // Unscaled wall-clock: the ONLY valid now-source here (never IGameClock
            // / Time.time) so pause/cutscene/MQ1-cinematic timeScale==0 cannot
            // freeze the cutoff and lock input.
            float now = Time.unscaledTime;

            // Hard cap: force-remove every entry older than the timeout and toast
            // once if any were dropped. Other in-flight entries are untouched.
            expiredLabelsScratch.Clear();
            int expired = state.RemoveExpired(now - TimeoutSec, expiredLabelsScratch);
            if (expired > 0)
            {
                // Non-blocking notice; no auto-retry. (RemoveExpired already flipped
                // IsBlocked if it hit 0, driving ApplyState via OnIsBlockedChanged.)
                ToastMsg.Show(
                    CmsLocalization.Get(TimeoutToastTable, TimeoutToastKey, TimeoutToastFallback));
            }

            // Disarm-until-drain: once the in-flight set empties, clear the manual
            // latch so the NEXT request re-arms the block normally.
            if (state.InFlightCount == 0 && manuallyReleased)
            {
                manuallyReleased = false;
            }

            // Stage-2 arms when any entry has been pending past the mark. Recompute
            // every tick and push through the single writer if it changed.
            bool armed = state.AnyStartedAtOrBefore(now - Stage2Sec);
            if (armed != stage2Armed)
            {
                stage2Armed = armed;
                ApplyState();
            }
        }

        private void OnIsBlockedChanged(bool _)
        {
            ApplyState();
        }

        private void OnForceReleaseRequested()
        {
            // Player chose to escape the wait. Latch until the in-flight set drains
            // (Tick clears it at count 0). The still-registered entries' real
            // responses land on their Stores normally and no-op on Unregister.
            manuallyReleased = true;
            ApplyState();
        }

        // The ONE place any side-effect is written. shouldBlock is the single
        // truth: blocked iff a request is in flight AND the player has not manually
        // released. IsBlocked==false => shouldBlock==false always.
        private void ApplyState()
        {
            bool shouldBlock = state.IsBlocked.Value && !manuallyReleased;

            // Gameplay-layer coverage a UI cover can't provide: the mouse-wheel
            // camera zoom + pan + player movement + world tap read the Input System
            // directly, and the ESC/back chain is the shortcut driver.
            gameplayBlock.SetMovementBlocker(BlockKey, shouldBlock);
            gameplayBlock.SetWorldInteractionBlocker(BlockKey, shouldBlock);
            gameplayBlock.SetCameraZoomBlocker(BlockKey, shouldBlock);
            gameplayBlock.SetCameraPanBlocker(BlockKey, shouldBlock);
            gameplayBlock.SetShortcutBlocker(BlockKey, shouldBlock);

            // UI-layer cover + dim + spinner. Drops instantly on false (the overlay
            // handles the fade-out vs instant-cover-drop split internally).
            overlay.SetBlocking(shouldBlock);

            // The Stage-2 affordance only makes sense while actually blocking.
            overlay.SetForceReleaseVisible(shouldBlock && stage2Armed);
        }
    }
}
