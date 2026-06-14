#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Implemented by each domain's offline backend (LocalXBackend) so the login-time
    // orchestrator (LocalPostLoginGameStateLoader) can run every domain's status load
    // in Order — no per-domain query/DTO logic lives in the orchestrator. The backend
    // reads its table through its repository and publishes the matching L2C status
    // event. Load-only domains (Item, Crew) implement only this; mutation domains
    // (Facility/Mail/Fleet) implement IXBackend too (load + mutations in one class).
    // This is an interface, not a per-domain class — each domain is still two classes
    // (XRepository + LocalXBackend).
    public interface ILocalStatusLoader
    {
        // Publish order, mirroring RemotePostLoginGameStateLoader
        // (Item 0 -> Crew 1 -> Facility 2 -> Fleet 3 -> Mail 4 -> Track 5) so any
        // ordering-dependent store code behaves identically across modes. Crew runs BEFORE
        // facility+fleet so each derives its own assigned_crew_no view from the already-loaded
        // crew model (LocalAssignmentRebuilder rebuilds it from the crew rows); track runs
        // LAST (it mirrors the server's store-completeness latch).
        int Order { get; }

        // Read this domain's rows -> build its L2C status DTO -> publish.
        UniTask LoadAndPublishAsync();
    }
}
#endif
