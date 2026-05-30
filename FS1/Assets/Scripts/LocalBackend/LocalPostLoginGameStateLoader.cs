#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.LocalBackend
{
    // IPostLoginGameStateLoader implementation for the Steam (offline-capable) path.
    //
    // Instead of fetching live server state (as NetworkPostLoginGameStateLoader does),
    // this publishes typed empty events on NetworkEventBus so that every Store
    // initializes to an empty / default state. The stores subscribe to these same
    // event types and will clear their caches, giving a clean slate for offline play.
    //
    // The explicit <T> type parameter on each Publish call matches what stores
    // subscribe to (verified at NetworkEventBus.cs:40 — the key is typeof(T)).
    // Using the concrete L2C type prevents the T=object boxing path.
    //
    // Field names for the empty structs verified against L2C_gen.cs:
    //   ItemStatus.Items         : List<Item>       (L2C_gen.cs:621)
    //   FacilityStatus.Facilities: List<Facility>   (L2C_gen.cs:632)
    //   CrewStatus.Crews         : List<Crew>        (L2C_gen.cs:683)
    //   FleetStatus.Fleets       : List<Fleet>       (L2C_gen.cs:693)
    //   MailStatus.Mails         : List<Mail>        (L2C_gen.cs:921)
    //
    // The interface signature (UniTask LoadAllAsync() with no CancellationToken)
    // is preserved from IPostLoginGameStateLoader.cs — the existing two callers
    // (LoginViewModel.cs and SessionRecoveryManager.cs) are unchanged. CT
    // propagation is a deferred Follow-up (paired with Mobile login).
    public sealed class LocalPostLoginGameStateLoader : IPostLoginGameStateLoader
    {
        private readonly NetworkEventBus eventBus;

        public LocalPostLoginGameStateLoader(NetworkEventBus eventBus)
        {
            this.eventBus = eventBus;
        }

        /// <inheritdoc/>
        public UniTask LoadAllAsync()
        {
            // Publish typed empty events so every store initializes to an empty
            // default state. Order mirrors NetworkPostLoginGameStateLoader so any
            // ordering-dependent store code (if any) behaves consistently.
            eventBus.Publish<ItemStatus>(BuildEmptyItemStatus());
            eventBus.Publish<FacilityStatus>(BuildEmptyFacilityStatus());
            eventBus.Publish<CrewStatus>(BuildEmptyCrewStatus());
            eventBus.Publish<FleetStatus>(BuildEmptyFleetStatus());
            eventBus.Publish<MailStatus>(BuildEmptyMailStatus());
            return UniTask.CompletedTask;
        }

        // --------------------------------------------------------------------------
        //  Empty event builders — each list field must be an empty List, not null,
        //  to avoid NullReferenceException in any iterating subscriber.
        // --------------------------------------------------------------------------

        private static ItemStatus BuildEmptyItemStatus()
        {
            return new ItemStatus { Items = new List<Item>() };
        }

        private static FacilityStatus BuildEmptyFacilityStatus()
        {
            return new FacilityStatus { Facilities = new List<Facility>() };
        }

        private static CrewStatus BuildEmptyCrewStatus()
        {
            return new CrewStatus { Crews = new List<Crew>() };
        }

        private static FleetStatus BuildEmptyFleetStatus()
        {
            return new FleetStatus { Fleets = new List<Fleet>() };
        }

        private static MailStatus BuildEmptyMailStatus()
        {
            return new MailStatus { Mails = new List<Mail>() };
        }
    }
}
#endif
