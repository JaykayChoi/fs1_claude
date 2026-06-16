using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Ocean;
using FS1.Network;
using FS1.Network.Core;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read surface for the OceanButton RedDot badge: true while the player's
    /// fleet is arrived (stationary) within port-enter distance of a port other
    /// than the homestead (port no 1) — i.e. the player could enter that port
    /// if they sailed out. Display-only derived state; nothing mutates it from
    /// outside.
    /// </summary>
    public interface IOceanRedDotTracker
    {
        IReadOnlyReactiveProperty<bool> IsRedDotVisible { get; }

        // The non-homestead port the fleet can currently enter, or null when none (i.e. whenever
        // IsRedDotVisible is false). Set ATOMICALLY with IsRedDotVisible at the single tail write
        // in Reevaluate, so the badge and the port identity never disagree. Read on demand (main
        // thread) by the Homestead ocean-button handler to decide PortScene vs OceanScene and which
        // port to load — NOT subscribed to (the bool drives the badge; this carries the target).
        CmsPortRow EnterablePort { get; }
    }

    /// <summary>
    /// Derived display-state computer for the OceanButton RedDot.
    ///
    /// Layer note (ADR in .omc/plans/oceanbutton-reddot.md): this maps to no
    /// CLIENT_RULE layer-table row on purpose. The predicate needs the async
    /// world tilemap, CMS port table, dock-tile math, and an eta timer — too
    /// heavy to inline in a ViewModel, and putting it on FleetStore would force
    /// scene-math/CMS dependencies onto a pure server-cache Store. So it lives
    /// as a small entry-point singleton (Initialize-subscribe, IDisposable)
    /// that owns derivation only and stays UI-free; MainViewModel delegates
    /// the property and the View just toggles a class.
    ///
    /// Evaluation cadence: FleetStore.Loaded / FleetTargetUpdated events plus a
    /// one-shot UniTask delay that fires when the in-flight leg's EtaArrivalUs
    /// is reached, so the dot flips on in real time while the player stays in
    /// Homestead. Never per-frame.
    ///
    /// Known accepted lead: the arrived check includes clock arrival
    /// (now >= EtaArrivalUs), while HomesteadShipArrivalBinder's docked state
    /// uses PosXY == TargetXY only — the dot can turn on while the dock-ship
    /// arrival animation is still sliding in. Spec-sanctioned; not a bug.
    /// </summary>
    public sealed class OceanRedDotTracker : IOceanRedDotTracker, IInitializable, IDisposable
    {
        // CMS Port "No" of the homestead settlement — parked there means "you
        // are home", never a red dot. Mirrors OceanSceneManager's port-1 branch
        // and HomesteadShipArrivalBinder.HomesteadPortNo.
        private const int HomesteadPortNo = 1;

        // Enter threshold in tiles, wrap-aware Euclidean against the resolved
        // dock tile. MUST stay equal to the Ocean port-click Enter/Move
        // decision (OceanSceneManager.HandlePortClicked) — the badge promises
        // "you can enter", so the two judgments must never disagree.
        private const float EnterDistanceTiles = 2.0f;

        // Broad-phase pre-filter: a port whose raw wrap-aware delta to the
        // resting position exceeds dock-search-radius + enter-margin can never
        // pass the fine check, so skip its 31x31 dock scan entirely.
        private const float BroadPhaseRadius =
            PortDockTileResolver.DefaultSearchRadius + EnterDistanceTiles;

        // Small grace after EtaArrivalUs before re-evaluating, absorbing
        // clock-diff jitter so the timer never fires a tick too early.
        private const int EtaEpsilonSec = 1;

        private readonly IFleetStore fleetStore;
        private readonly ICmsProvider cmsProvider;
        private readonly IGameClock gameClock;
        private readonly IWorldTilemapProvider tilemapProvider;

        private readonly ReactiveProperty<bool> isRedDotVisible = new ReactiveProperty<bool>();

        // The matched enterable port, written together with isRedDotVisible at Reevaluate's tail.
        // Plain field (not a ReactiveProperty): consumers read it on demand at click time, never
        // subscribe — the bool already drives the badge. Null whenever isRedDotVisible is false.
        private CmsPortRow enterablePort;

        // Cached after the first successful GetAsync; evaluation is a no-op
        // (dot stays false) until the tilemap is available. In HomesteadScene
        // the load is usually pre-paid by HomesteadShipArrivalBinder's warm-up.
        private WorldTilemapData tilemap;
        private bool tilemapRequested;

        // Cancels the pending eta wake-up. Recreated on every (re)schedule;
        // cancelled on each new fleet event and on Dispose so only the latest
        // leg's timer can fire.
        private CancellationTokenSource etaCts;

        public IReadOnlyReactiveProperty<bool> IsRedDotVisible => isRedDotVisible;

        public CmsPortRow EnterablePort => enterablePort;

        public OceanRedDotTracker(
            IFleetStore fleetStore, ICmsProvider cmsProvider,
            IGameClock gameClock, IWorldTilemapProvider tilemapProvider)
        {
            this.fleetStore = fleetStore;
            this.cmsProvider = cmsProvider;
            this.gameClock = gameClock;
            this.tilemapProvider = tilemapProvider;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives
        // in IInitializable.Initialize (RegisterEntryPoint calls this right
        // after container build), not in the constructor.
        public void Initialize()
        {
            fleetStore.Loaded += HandleFleetChanged;
            fleetStore.FleetTargetUpdated += HandleFleetChanged;
        }

        public void Dispose()
        {
            fleetStore.Loaded -= HandleFleetChanged;
            fleetStore.FleetTargetUpdated -= HandleFleetChanged;
            CancelEtaTimer();
            isRedDotVisible.Dispose();
        }

        private void HandleFleetChanged()
        {
            // Every fleet snapshot invalidates the previous leg's wake-up.
            CancelEtaTimer();
            EvaluateAsync().Forget();
        }

        private async UniTaskVoid EvaluateAsync()
        {
            try
            {
                if (tilemap == null)
                {
                    // One-shot lazy load; the provider caches, so concurrent or
                    // repeated calls are cheap. Guard keeps us from stacking
                    // awaiters when events burst before the first load finishes
                    // (the in-flight call re-evaluates on completion anyway).
                    if (tilemapRequested) return;
                    tilemapRequested = true;
                    tilemap = await tilemapProvider.GetAsync();
                }

                Reevaluate();
            }
            catch (Exception e)
            {
                // Asset-load failure: keep the dot off rather than throwing
                // into the UniTask void. Allow a retry on the next event.
                tilemapRequested = false;
                Debug.LogWarning($"[OceanRedDotTracker] evaluation failed: {e.Message}");
            }
        }

        private void Reevaluate()
        {
            CmsPortRow matched = null;

            if (fleetStore.Fleets.Count > 0 && tilemap != null)
            {
                Fleet fleet = fleetStore.Fleets[0];
                long now = gameClock.GetUnixSec();
                // Resting position is always the leg goal: stationary snapshots
                // have Pos == Target, and a clock-arrived fleet has reached
                // TargetPosX/Y by definition (server records it on /fleet/arrive).
                var restingPos = new Vector2(fleet.TargetPosX, fleet.TargetPosY);

                // Stationary snapshot — the only state where Pos/Target agree.
                // EtaArrivalUs == 0 must NOT be read as "arrived": both backends
                // (go toProtoFleet and the parity-mirrored LocalFleetBackend) emit
                // 0 for "no eta to report" — e.g. an unreachable path — so a
                // mid-move fleet with eta 0 is "eta unknown", never "arrived".
                if (fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY)
                {
                    matched = FindEnterableForeignPort(restingPos);
                }
                else if (fleet.EtaArrivalUs.Value > 0)
                {
                    // Mid-move with a reported eta (both modes — LocalFleetBackend
                    // emits go-parity etas): the authority's absolute arrival
                    // timestamp (same unit GetUnixSec returns — the comparison
                    // mirrors OceanSceneManager's ETA math; do not "fix" it).
                    if (now >= fleet.EtaArrivalUs.Value)
                    {
                        matched = FindEnterableForeignPort(restingPos);
                    }
                    else
                    {
                        ScheduleEtaTimer(fleet.EtaArrivalUs.Value);
                    }
                }
                else
                {
                    // Mid-move with NO reported eta (rare in both modes — the
                    // authority's A* found no path, or a legacy snapshot): try to
                    // derive the arrival time from the same path math the
                    // authority would use — mirrors
                    // HomesteadShipArrivalBinder.ComputeArrivalOfflineAsync.
                    long arrivalSec = ComputeOfflineArrivalSec(fleet, now);
                    if (arrivalSec > 0 && now >= arrivalSec)
                    {
                        matched = FindEnterableForeignPort(restingPos);
                    }
                    else if (arrivalSec > 0)
                    {
                        ScheduleEtaTimer(arrivalSec);
                    }
                    // arrivalSec == 0: no resolvable path (degenerate leg) —
                    // keep the dot off; the next fleet event re-evaluates.
                }
            }

            // Single tail write: set the matched port and the badge bool TOGETHER from the one
            // captured local, so EnterablePort and IsRedDotVisible can never momentarily disagree
            // (extends the badge's "the two judgments must never disagree" promise to port identity).
            enterablePort = matched;
            isRedDotVisible.Value = matched != null;
        }

        // Offline arrival T = leg start + ceil(fullPathLength / speed) — matches
        // the server's EtaArrivalUs math so online and offline agree (same formula
        // as HomesteadShipArrivalBinder.ComputeArrivalOfflineAsync). Returns 0
        // when the calculator cannot resolve a path. Event-driven cadence only —
        // the A* inside Calculate is too costly for per-frame use.
        private long ComputeOfflineArrivalSec(Fleet fleet, long nowSec)
        {
            FleetMovementResult result = FleetMovementCalculator.Calculate(
                fleet, OceanConstants.OceanFleetSpeed, tilemap, nowSec);
            if (result.PathLength <= 0f)
            {
                return 0;
            }
            return fleet.MoveStartUs.Value
                + (long)Math.Ceiling(result.PathLength / OceanConstants.OceanFleetSpeed);
        }

        // Returns the FIRST non-homestead port (in CMS enumeration order) the fleet can enter from
        // restingPos, or null when none. Returning the matched row (not a bool) lets the Homestead
        // ocean button know WHICH port to load. First-match is deterministic but arbitrary for two
        // co-near ports — acceptable (the Ocean click path also resolves a single port); switch to
        // nearest-by-distance only if that ambiguity ever matters.
        private CmsPortRow FindEnterableForeignPort(Vector2 restingPos)
        {
            foreach (CmsPortRow port in cmsProvider.GetAllPortRows())
            {
                if (port == null || port.No == HomesteadPortNo) continue;

                // Broad phase: same wrap-aware X delta as the fine check —
                // a plain |x1-x2| would false-negative seam-adjacent ports.
                float bdx = OceanCoordConverter.GetWrapAround(restingPos.x, port.PosX);
                float bdy = restingPos.y - port.PosY;
                if (bdx * bdx + bdy * bdy > BroadPhaseRadius * BroadPhaseRadius) continue;

                // Fine phase: identical dock resolution + threshold as the
                // Ocean Enter/Move decision (parity requirement).
                if (!PortDockTileResolver.TryFind(
                        port.PosX, port.PosY, restingPos, tilemap,
                        out Vector2 dockTile))
                {
                    continue;
                }

                float dx = OceanCoordConverter.GetWrapAround(restingPos.x, dockTile.x);
                float dy = dockTile.y - restingPos.y;
                if (Mathf.Sqrt(dx * dx + dy * dy) <= EnterDistanceTiles)
                {
                    return port;
                }
            }

            return null;
        }

        private void ScheduleEtaTimer(long etaArrival)
        {
            if (etaArrival <= 0) return;

            // Drop any previous timer (e.g. when re-entered from the timer's
            // own Reevaluate) so at most one wake-up is ever pending.
            CancelEtaTimer();

            long remaining = etaArrival - gameClock.GetUnixSec();
            if (remaining < 0) remaining = 0;

            etaCts = new CancellationTokenSource();
            WaitAndReevaluateAsync(remaining + EtaEpsilonSec, etaCts.Token).Forget();
        }

        private async UniTaskVoid WaitAndReevaluateAsync(long delaySec, CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken: ct);
                Reevaluate();
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer fleet event or disposal — expected.
            }
        }

        private void CancelEtaTimer()
        {
            if (etaCts == null) return;
            etaCts.Cancel();
            etaCts.Dispose();
            etaCts = null;
        }
    }
}
