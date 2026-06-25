#if FS1_INCLUDE_LOCALBACKEND
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Shared localbackend event bridge for facility/crew grants — the single place that mirrors a
    // GrantSideEffects (the facility/crew grants the L1 router routed OUT of the items table) into
    // the shared facility/crew models AND publishes the matching L2C events. It is the localbackend
    // analogue of NetworkClientBase synthesizing FacilityBuy/CrewHire from a response's
    // Facility/Crew arrays (DispatchResponseEffects does NOT run in localbackend).
    //
    // Extracted from LocalCheatBackend + LocalMailBackend, which held byte-identical private copies:
    // any change to how a granted facility/crew is mirrored+published (e.g. a future cap/payload
    // change) must now happen in ONE place, so the cheat and mail localbackend paths can never silently
    // diverge.
    //
    // Call ONLY post-commit (mutate-after-commit: a tx throw must leave the models untouched). Per
    // facility: AddBought under the minted id (so the published DTO's id == the DB row's
    // facility_id == the model entry's id — the single id source) → publish one L2C.FacilityBuy.
    // Per newly-granted crew_no: AddGranted (a plain unassigned entry) → publish one L2C.CrewHire.
    // The events fan out one-per-entity (DD1) so FacilityStore.HandleFacilityBuy /
    // CrewStore.HandleCrewHire upsert each. A null/empty sink (a goods-only grant) is a no-op.
    internal static class LocalGrantSideEffectPublisher
    {
        public static void ApplyAndPublish(
            GrantSideEffects sink, LocalFacilityModel facilityModel,
            LocalCrewModel crewModel, NetworkEventBus eventBus)
        {
            if (sink == null)
            {
                return;
            }
            foreach (GrantedFacility gf in sink.Facilities)
            {
                FacilityModelEntry entry =
                    facilityModel.AddBought(gf.FacilityId, gf.FacilityNo, gf.Opt);
                eventBus.Publish(new FacilityBuy { Facility = facilityModel.ToDto(entry) });
            }
            foreach (int crewNo in sink.CrewNos)
            {
                CrewModelEntry entry = crewModel.AddGranted(crewNo);
                eventBus.Publish(new CrewHire { Crew = crewModel.ToDto(entry) });
            }
        }
    }
}
#endif
