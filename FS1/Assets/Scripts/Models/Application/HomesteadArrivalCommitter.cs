using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Proactively commits the single active fleet's arrival by calling
    /// <see cref="IFleetBackend.ArriveAsync"/> when its CURRENT leg's eta has been reached
    /// (<c>now &gt;= EtaArrivalUnixSec</c>) — even while the player sits in the Homestead scene.
    ///
    /// Why this exists: the server keeps a fleet's wire <c>PosX/PosY</c> frozen at the leg-start
    /// until <c>/fleet/arrive</c> commits <c>Pos = Target</c>. That arrive is only ever issued from
    /// the Ocean scene (<c>OceanSceneManager.HandleShipArrived</c>), so a fleet that clock-arrives
    /// while the player is in Homestead stays "leg-start frozen" forever. Any
    /// <c>stationary (Pos == Target)</c> judgment (e.g. the warehouse 선창 via
    /// <see cref="FleetDockStatus.IsDockedAtPort"/>) then reads a false negative. This committer
    /// makes the data reflect reality so those judgments are accurate everywhere; the server stays
    /// the position authority (we ask it to commit, we never write Pos locally).
    ///
    /// Home vs foreign port is NOT distinguished: arrive is requested as soon as <c>now &gt;= eta</c>
    /// for any port. The <c>/fleet/arrive</c> round-trip itself supplies the small settle delay, so
    /// no extra dock-hold offset is added (the homestead dock-ship slide-in animation is a separate
    /// visual driven by <c>HomesteadShipArrivalBinder</c> and is unaffected by when we commit).
    ///
    /// Scene-scoped (registered in <c>HomesteadLifetimeScope</c>): it exists ONLY in the Homestead
    /// scene, so it cannot double-arrive with Ocean's <c>HandleShipArrived</c> — Ocean-exclusion is
    /// structural, not a runtime scene guard. The <c>Pos == Target</c> early-return makes any stray
    /// double-arrive benign regardless.
    ///
    /// Reads REAL fleet state only (<see cref="IFleetStore"/> / <see cref="IGameClock"/>), never the
    /// MQ1 cinematic's puppeteered dock-ship animation (CLIENT_RULE §13). Its eta-timer is an event
    /// subscription + a one-shot <c>UniTask.Delay</c> keyed to the eta; it needs no port iteration,
    /// only the single fleet's current leg.
    /// </summary>
    public sealed class HomesteadArrivalCommitter : IInitializable, IDisposable
    {
        // ArriveTooEarly recovery backoff (seconds): exponential 1/2/4/8, 4 attempts. The reject is
        // a pure timing disagreement (the server's A* path is longer than the client's, so its eta
        // is later) — waiting and re-issuing arrive eventually succeeds, no /fleet/path round-trip
        // (which is a no-op outside Ocean: FleetStore.HandleFleetPath raises only FleetPathReceived,
        // and there is no animator here to consume the corrected path).
        private static readonly int[] RetryBackoffSec = { 1, 2, 4, 8 };

        // Small grace added past the eta before committing, absorbing clock-diff jitter so the timer
        // never wakes a tick too early.
        private const int EtaEpsilonSec = 1;

        private readonly IFleetStore fleetStore;
        private readonly IGameClock gameClock;
        private readonly ITrackStore trackStore;
        private readonly IFleetBackend fleetBackend;
        private readonly IGameSceneService gameScene;
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead this
        // committer must stay fully dormant — see Initialize.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Cancels the pending arrival/backoff wake-up. Recreated per (re)schedule; cancelled on each
        // fleet/quest event and on Dispose so only the latest leg's timer can fire.
        private CancellationTokenSource timerCts;

        // Guards against issuing a second ArriveAsync while one is in flight.
        private bool inFlight;

        // ArriveTooEarly attempts spent on the CURRENT leg. Reset only when the observed leg
        // identity changes (ResetLeg), NOT on every event — so the backoff sequence is never reset
        // mid-retry by a spurious re-evaluation (consensus re-entrancy guard).
        private int arriveRejectCount;

        // Recorded identity of the leg the retry budget belongs to. Sentinel values force the first
        // moving leg to register as "new".
        private int legTargetX = int.MinValue;
        private int legTargetY = int.MinValue;
        private long legMoveStart = long.MinValue;

        public HomesteadArrivalCommitter(
            IFleetStore fleetStore, IGameClock gameClock, ITrackStore trackStore,
            IFleetBackend fleetBackend, IGameSceneService gameScene,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.fleetStore = fleetStore;
            this.gameClock = gameClock;
            this.trackStore = trackStore;
            this.fleetBackend = fleetBackend;
            this.gameScene = gameScene;
            this.friendVisitState = friendVisitState;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives here (RegisterEntryPoint
        // calls Initialize right after the scope builds), not in the constructor. The first Evaluate
        // catches a fleet that already clock-arrived before the player entered Homestead.
        public void Initialize()
        {
            // VISITOR READ-ONLY: /fleet/arrive commits the OWN player's fleet position (a server-state
            // mutation), so this committer must never run in a friend's homestead. Do not subscribe to
            // any fleet/quest event and do not Evaluate — the committer stays completely dormant for the
            // whole visit. The own homestead rebuild after go-home re-creates this entry point in its
            // active form. (Dispose's unsubscribe is a harmless no-op since we never subscribed.)
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }

            fleetStore.Loaded += HandleFleetChanged;
            fleetStore.FleetTargetUpdated += HandleFleetChanged;
            trackStore.MainQuestChanged += HandleFleetChanged;
            Evaluate();
        }

        public void Dispose()
        {
            fleetStore.Loaded -= HandleFleetChanged;
            fleetStore.FleetTargetUpdated -= HandleFleetChanged;
            trackStore.MainQuestChanged -= HandleFleetChanged;
            CancelTimer();
        }

        // A real fleet snapshot / quest transition supersedes any pending wake-up; re-derive from
        // scratch. The retry budget is NOT reset here — only Evaluate resets it, and only on a
        // genuine leg-identity change.
        private void HandleFleetChanged()
        {
            CancelTimer();
            Evaluate();
        }

        private void Evaluate()
        {
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet == null)
            {
                return;
            }

            // Already committed / stationary — no un-committed leg to arrive (also the
            // no-double-arrive guard). A stationary fleet ends the current leg.
            if (fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY)
            {
                ResetLeg(fleet);
                return;
            }

            long eta = fleet.EtaArrivalUnixSec.Value;
            if (eta <= 0)
            {
                // No resolved arrival time (unreachable path / nothing to report). EtaArrivalUnixSec == 0
                // is "no eta", never "arrived" (OCEAN_SYSTEM.md).
                return;
            }

            // A new leg gets a fresh retry budget.
            if (fleet.TargetPosX != legTargetX || fleet.TargetPosY != legTargetY
                || fleet.MoveStartUnixSec.Value != legMoveStart)
            {
                ResetLeg(fleet);
            }

            // MQ1 guard: block any real arrive while still in/at the tutorial fleet-arrival quest.
            // During MQ1 the player cannot reach the Ocean scene, so the fleet never has a real
            // movement leg to commit — blocking is harmless, keeps the warehouse 선창 working via the
            // seed's stationary state, and keeps the cinematic's puppeteered arrival away from a real
            // /fleet/arrive (CLIENT_RULE §13). MainQuest == null (not loaded yet) blocks too — the
            // safe default during early boot.
            if (trackStore.MainQuest == null
                || trackStore.MainQuest.No.Value <= MainQuestNos.FleetArrival)
            {
                return;
            }

            // Commit as soon as the leg's eta is reached — same for home and foreign ports. The
            // /fleet/arrive round-trip supplies the natural settle delay; no dock-hold offset.
            long now = gameClock.GetUnixSec();
            if (now >= eta)
            {
                CommitArrive();
            }
            else
            {
                ScheduleTimer(eta - now + EtaEpsilonSec);
            }
        }

        private void CommitArrive()
        {
            if (inFlight)
            {
                return;
            }
            inFlight = true;
            fleetBackend.ArriveAsync(
                onSuccess: _ =>
                {
                    // The published FleetArrive drives FleetStore → FleetTargetUpdated (Pos now ==
                    // Target) → HandleFleetChanged → Evaluate, which short-circuits on stationary.
                    inFlight = false;
                    arriveRejectCount = 0;
                },
                onError: HandleArriveError).Forget();
        }

        // Server-side anti-hack / divergence rejects on /fleet/arrive route here.
        private void HandleArriveError(Proto error)
        {
            inFlight = false;
            if (error == null)
            {
                return;
            }

            switch (error.Code)
            {
                case EErrorCode.ArriveTooEarly:
                    // Timing disagreement: retry with exponential backoff. The leg's eta has already
                    // passed locally, so the backoff wake re-issues arrive once the server's (later)
                    // eta is also satisfied.
                    if (arriveRejectCount < RetryBackoffSec.Length)
                    {
                        int delay = RetryBackoffSec[arriveRejectCount];
                        arriveRejectCount++;
                        Debug.LogWarning(
                            "[HomesteadArrivalCommitter] arrive rejected (ArriveTooEarly): " +
                            $"attempt={arriveRejectCount}/{RetryBackoffSec.Length}, retry in {delay}s");
                        ScheduleTimer(delay);
                    }
                    else
                    {
                        // 4 backoff retries (~15s) all failed → this is a persistent client/server
                        // desync, not a transient blip. Force re-login so the post-login reload
                        // re-fetches authoritative FleetStatus and resyncs the fleet. Same handling
                        // as ServerErrorService's EErrorHandle.Login (gameScene.LoadLogin()); scene
                        // nav via IGameSceneService (CLIENT_RULE §9), so no layering violation.
                        Debug.LogError(
                            "[HomesteadArrivalCommitter] arrive recovery exhausted after " +
                            $"{RetryBackoffSec.Length} attempts — forcing re-login to resync fleet.");
                        CancelTimer();
                        gameScene.LoadLogin();
                    }
                    break;
                case EErrorCode.PathUnreachable:
                    // Server self-repair exhausted — terminal. Not a desync the committer can fix by
                    // retrying or re-login; the fleet stays un-committed until the player re-targets
                    // or enters the Ocean scene (where HandleShipArrived's /fleet/path recovery runs).
                    Debug.LogError(
                        "[HomesteadArrivalCommitter] fleet position unrepairable (PathUnreachable).");
                    arriveRejectCount = 0;
                    break;
                default:
                    Debug.LogWarning(
                        $"[HomesteadArrivalCommitter] unexpected arrive error: code={error.Code}");
                    break;
            }
        }

        private void ResetLeg(Fleet fleet)
        {
            legTargetX = fleet.TargetPosX;
            legTargetY = fleet.TargetPosY;
            legMoveStart = fleet.MoveStartUnixSec.Value;
            arriveRejectCount = 0;
        }

        private void ScheduleTimer(long delaySec)
        {
            CancelTimer();
            if (delaySec < 0)
            {
                delaySec = 0;
            }
            timerCts = new CancellationTokenSource();
            WaitAndEvaluateAsync(delaySec, timerCts.Token).Forget();
        }

        private async UniTaskVoid WaitAndEvaluateAsync(long delaySec, CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken: ct);
                Evaluate();
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer fleet/quest event or disposal — expected.
            }
        }

        private void CancelTimer()
        {
            if (timerCts == null)
            {
                return;
            }
            timerCts.Cancel();
            timerCts.Dispose();
            timerCts = null;
        }
    }
}
