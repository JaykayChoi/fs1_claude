using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Per-facility auto-settle tick. Attached by <see cref="FacilitySpawner"/> to each owned
    /// facility GameObject; every ~1s it checks whether a full production cycle has elapsed and,
    /// if so, fires <see cref="IFacilityBackend.AddProducedCountAsync"/> ONCE to settle the
    /// accrued output. The settle decision mirrors the server's three conditions (a recipe is
    /// running, a crew is assigned, the producing clock is set) plus the time + material gate;
    /// the server remains the settle authority, so a skewed client at worst fires a spurious
    /// call the server rejects.
    ///
    /// In-flight guard — respawn-safe by design: <see cref="FacilitySpawner.OnFacilityUpdated"/>
    /// destroys and recreates this component on any storage-level FacilityUpdated, which would
    /// reset a per-instance guard and let a recreated ticker double-fire a settle that is still
    /// in flight. So the guard is NOT a field here — it is a Homestead-scoped
    /// <see cref="HashSet{FacilityId}"/> owned by the spawner (which is not destroyed on a
    /// per-facility respawn) and injected via <see cref="Init"/>. The id is added on fire and
    /// removed only in the settle's <c>finally</c>; the settle is bound to a spawner-lifetime
    /// token (not this component's lifecycle), so a respawn does not cancel it. A recreated
    /// ticker that sees its id still present therefore will not re-fire.
    /// </summary>
    public sealed class FacilityProductionTicker : MonoBehaviour
    {
        // Re-evaluate the settle gate roughly once per second (cheap per-facility check), not
        // every frame — the server settles in whole seconds, so sub-second cadence is wasted.
        private const float TickIntervalSec = 1f;

        private FacilityId facilityId;
        private IFacilityBackend backend;
        private IFacilityStore facilityStore;
        private IItemStore itemStore;
        private ICmsProvider cms;
        private IGameClock clock;
        // Homestead-scoped guard set (owned by FacilitySpawner). Contains a facility id while an
        // AddProducedCount for it is in flight — survives this component's destroy/recreate.
        private HashSet<FacilityId> inFlightSettles;
        // Spawner-lifetime token: cancelled on Homestead teardown / scene unload, NOT on a
        // per-facility respawn — so an in-flight settle is never cancelled by a respawn.
        private CancellationToken homesteadToken;

        private float elapsed;
        private bool initialized;

        public void Init(
            FacilityId facilityId,
            IFacilityBackend backend,
            IFacilityStore facilityStore,
            IItemStore itemStore,
            ICmsProvider cms,
            IGameClock clock,
            HashSet<FacilityId> inFlightSettles,
            CancellationToken homesteadToken)
        {
            this.facilityId = facilityId;
            this.backend = backend;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.cms = cms;
            this.clock = clock;
            this.inFlightSettles = inFlightSettles;
            this.homesteadToken = homesteadToken;
            initialized = true;
        }

        private void Update()
        {
            // Deps arrive via Init after AddComponent; ignore frames before that (the
            // ShipController "null guards in Update" pattern).
            if (!initialized)
            {
                return;
            }
            elapsed += Time.deltaTime;
            if (elapsed < TickIntervalSec)
            {
                return;
            }
            elapsed = 0f;
            TrySettle();
        }

        private void TrySettle()
        {
            // Already settling this facility — never stack a second call (would double-spend
            // materials / double-credit produced_count before the first lands).
            if (inFlightSettles.Contains(facilityId))
            {
                return;
            }

            Facility facility = FindFacility();
            if (facility == null)
            {
                return;
            }
            // Mirror the server gate: a recipe running, a crew assigned, the clock set.
            if (facility.ProductionNo.Value == 0
                || facility.AssignedCrewNo.Value == 0
                || facility.ProducingStartUnixSec.Value == 0)
            {
                return;
            }

            CmsProductionRow production = cms.GetProduction(facility.ProductionNo);
            // Missing CMS row or a non-positive duration → not ready (never throw).
            if (production == null || production.DurationSec <= 0)
            {
                return;
            }

            // At least one full cycle elapsed? (floor((now - start) / duration) >= 1.)
            long elapsedSec = clock.GetUnixSec() - facility.ProducingStartUnixSec.Value;
            if (elapsedSec < production.DurationSec)
            {
                return;
            }
            // ...and the player can afford at least one cycle of materials.
            if (!itemStore.HasEnoughMaterials(production))
            {
                return;
            }

            inFlightSettles.Add(facilityId);
            SettleAsync().Forget();
        }

        // Fire-and-forget the settle. The id is removed in finally regardless of success/error,
        // so a rejection or exception can never permanently wedge the facility. Bound to the
        // spawner-lifetime token (via AttachExternalCancellation) so Homestead teardown cancels
        // the await; a per-facility respawn does NOT (this UniTaskVoid is not tied to this
        // component's lifecycle), so the guard entry survives the respawn until the call lands.
        private async UniTaskVoid SettleAsync()
        {
            try
            {
                await backend.AddProducedCountAsync(facilityId)
                    .AttachExternalCancellation(homesteadToken);
            }
            catch (OperationCanceledException)
            {
                // Homestead teardown / scene unload — expected, not an error.
            }
            catch (Exception e)
            {
                Debug.LogError($"[FacilityProductionTicker] AddProducedCount failed: {e}");
            }
            finally
            {
                inFlightSettles.Remove(facilityId);
            }
        }

        // Look the facility up by id each tick: FacilityStore rebuilds its list on every change,
        // so caching a Facility reference would go stale.
        private Facility FindFacility()
        {
            if (facilityStore == null)
            {
                return null;
            }
            IReadOnlyList<Facility> facilities = facilityStore.Facilities;
            for (int i = 0; i < facilities.Count; i++)
            {
                Facility f = facilities[i];
                if (f.Id.Value == facilityId.Value)
                {
                    return f;
                }
            }
            return null;
        }

        // Stops the Update loop (Unity destroys the component). Deliberately does NOT touch
        // inFlightSettles: the in-flight SettleAsync's finally is the sole remover. Removing the
        // entry here would re-open the respawn double-settle window the guard exists to close —
        // a ticker recreated by the respawn must keep seeing the id while the settle is pending.
        private void OnDestroy()
        {
            initialized = false;
        }
    }
}
