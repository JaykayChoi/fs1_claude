using System.Collections.Generic;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    /// <summary>
    /// One in-flight tracked server request. Keyed in the registry by a minted
    /// client-side id (there is no network correlation id — see
    /// .omc/state/ib-explore-network.md §3). Carries the unique route label (for
    /// the orphan-timeout toast) and the unscaled wall-clock start timestamp the
    /// service stamped at <see cref="ServerRequestBlockState.Register"/> time.
    /// </summary>
    public readonly struct InFlightEntry
    {
        public readonly string Label;
        public readonly float StartSec;

        public InFlightEntry(string label, float startSec)
        {
            Label = label;
            StartSec = startSec;
        }
    }

    /// <summary>
    /// Read-only face of the server-request in-flight registry. ViewModels and
    /// the overlay read <see cref="IsBlocked"/>; the watchdog/Stage-2 logic in the
    /// service reads <see cref="InFlightCount"/> and the age queries.
    /// </summary>
    public interface IReadOnlyServerRequestBlockState
    {
        // Flips true while at least one request is registered (count > 0) and
        // false the instant the last one is removed. The single source of the
        // "is a blocking request in flight?" signal.
        IReadOnlyReactiveProperty<bool> IsBlocked { get; }

        // Number of currently-registered (not-yet-responded, not-yet-expired)
        // requests. The service's Stage-2 latch clears only when this returns 0.
        int InFlightCount { get; }

        // True if any registered entry started at or before cutoffSec. The
        // service calls this with (now - Stage2Sec) to decide whether to surface
        // the manual force-release affordance. Pure read — no mutation.
        bool AnyStartedAtOrBefore(float cutoffSec);
    }

    /// <summary>
    /// Writable face used only by <see cref="ServerRequestBlockService"/> (the
    /// single side-effect writer). All mutation funnels through here.
    /// </summary>
    public interface IServerRequestBlockState : IReadOnlyServerRequestBlockState
    {
        long Register(string label, float startSec);
        bool Unregister(long id);
        int RemoveExpired(float cutoffSec, List<string> expiredLabels);
    }

    /// <summary>
    /// The id-keyed in-flight registry for the global server-request input
    /// blocker. Deliberately a registry, NOT a bare counter: idempotent
    /// remove-by-id means a late response that arrives after the orphan watchdog
    /// already removed its entry simply no-ops (the id is gone) instead of
    /// driving the count negative or double-decrementing.
    ///
    /// PURE by design — it owns no time source. The service passes
    /// Time.unscaledTime into <see cref="Register"/> and the cutoff into
    /// <see cref="RemoveExpired"/>, so the registry's cutoff math is unit-testable
    /// with synthetic timestamps (RunServerRequestBlockTests) and the
    /// unscaled-wall-clock invariant lives entirely in the service.
    /// </summary>
    public sealed class ServerRequestBlockState : IServerRequestBlockState
    {
        private readonly Dictionary<long, InFlightEntry> inFlight = new();

        // Monotonic id source. Starts at 0 and pre-increments, so the first
        // minted id is 1 and 0 is never a valid id (callers can treat 0 as
        // "none"). Never reused even after Unregister, so a stale late response
        // can never collide with a newer request's id.
        private long nextId;

        private readonly ReactiveProperty<bool> isBlocked = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsBlocked => isBlocked;

        public int InFlightCount => inFlight.Count;

        public long Register(string label, float startSec)
        {
            long id = ++nextId;
            inFlight[id] = new InFlightEntry(label, startSec);
            isBlocked.Value = inFlight.Count > 0;
            return id;
        }

        // Idempotent: removing an id that is no longer present (already expired
        // by the watchdog, or already removed) returns false and changes nothing.
        // This is what makes a late response after timeout safe.
        public bool Unregister(long id)
        {
            bool removed = inFlight.Remove(id);
            if (removed)
            {
                isBlocked.Value = inFlight.Count > 0;
            }

            return removed;
        }

        // Removes every entry whose StartSec is at or before cutoffSec (i.e. has
        // been in flight at least the timeout window), appending each removed
        // entry's label to expiredLabels so the caller can toast which routes
        // hung. Returns the number removed. Pure cutoff math — the caller decides
        // cutoffSec = now - TimeoutSec on the unscaled wall-clock.
        public int RemoveExpired(float cutoffSec, List<string> expiredLabels)
        {
            // Collect first, then remove — cannot mutate the dictionary while
            // enumerating it.
            List<long> expiredIds = null;
            foreach (KeyValuePair<long, InFlightEntry> kv in inFlight)
            {
                if (kv.Value.StartSec <= cutoffSec)
                {
                    expiredIds ??= new List<long>();
                    expiredIds.Add(kv.Key);
                    expiredLabels?.Add(kv.Value.Label);
                }
            }

            if (expiredIds == null)
            {
                return 0;
            }

            foreach (long id in expiredIds)
            {
                inFlight.Remove(id);
            }

            isBlocked.Value = inFlight.Count > 0;
            return expiredIds.Count;
        }

        public bool AnyStartedAtOrBefore(float cutoffSec)
        {
            foreach (KeyValuePair<long, InFlightEntry> kv in inFlight)
            {
                if (kv.Value.StartSec <= cutoffSec)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
