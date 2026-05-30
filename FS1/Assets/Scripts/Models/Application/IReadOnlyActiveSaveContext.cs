using FS1.Backend;
using FS1.Backend.Dto;

namespace FS1.Models.Application
{
    // Read-only view of the active save context held by LocalBackend.
    // Lives un-gated (no #if FS1_INCLUDE_LOCALBACKEND) so that consumers
    // such as HomesteadSceneEntryGuard can reference this interface regardless
    // of which build target is compiled (CLIENT_RULE §6 — Scene Binders depend
    // on IReadOnlyXxxState, never on concrete infrastructure types).
    //
    // The concrete LocalBackend class implements this interface and is
    // registered as IReadOnlyActiveSaveContext in ProjectLifetimeScope when
    // FS1_INCLUDE_LOCALBACKEND is defined. On Mobile builds the interface still
    // compiles but is never registered, so any code that injects it must be
    // gated by #if FS1_INCLUDE_LOCALBACKEND (e.g. HomesteadSceneEntryGuard).
    //
    // The writable counterpart (IActiveSaveContext) is deferred until the
    // first external consumer outside LocalBackend needs to mutate context
    // (CLIENT_RULE §3 read/write split — ADR Follow-up).
    public interface IReadOnlyActiveSaveContext
    {
        // The Steam user ID of the currently active save session, or null
        // when no save context has been established.
        ulong? ActiveSteamId { get; }

        // The save file identifier of the currently active save, or null
        // when no save context has been established.
        SaveId? ActiveSaveId { get; }

        // The in-game account owner ID (uint to match AccountId(uint) ctor at
        // Cms/Id.cs:16) of the currently active save, or null when no context
        // has been established.
        uint? ActiveOwnerId { get; }

        // True when all three context values are non-null, meaning a valid
        // save is loaded and LocalAuthBackend can proceed with authentication.
        bool HasActiveContext { get; }
    }
}
