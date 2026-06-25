#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/user/prologue.go#handlePrologueCompleted — change both sides
    // Prologue domain localbackend — the IPrologueBackend authority for the Steam /
    // LocalBackend build (the localbackend mirror of go route/user/prologue.go
    // handlePrologueCompleted, same logic incl. the idempotent short-circuit).
    //
    // Unlike the Facility/Mail/Fleet backends this is NOT a status loader and holds NO
    // in-memory Secure* model: the flag is a one-way boolean on the users row, read once
    // at auth time (LocalAuthBackend synthesizes Login.IsPrologueSeen from it) and set
    // once here — it is not cheat-relevant economic state (skipping one's own intro
    // cutscene is not a cheat), so the DB row is the single source and the read-back
    // short-circuit queries it directly.
    //
    // Because it reads no domain model, it cannot use the per-domain freshness guard the
    // model-owning mutation backends use; instead it gates on the aggregate
    // LocalStoreCompletion latch — the localbackend mirror of go handlePrologueCompleted's
    // rtutil.ValidateStoreComplete(s.Store()) call (go reads s.Store().User, so it gates
    // on the whole store being loaded; localbackend reads the DB row, so the gate protects no
    // read of its own, but is mirrored for behavioral parity and as the same defensive
    // "did the login sweep run" assertion go's gate is).
    public sealed class LocalPrologueBackend : IPrologueBackend
    {
        private readonly LocalBackend backend;

        // The Save DB layer owns the users-row SQL (this backend owns no conn / no SQL,
        // the established two-class split).
        private readonly ILocalSaveDatabase saveDb;

        // Only for LocalReject's failure publish (this backend publishes no L2C event of
        // its own — the prologue flag surfaces through the next Login synthesis).
        private readonly NetworkEventBus eventBus;

        // The localbackend ValidateStoreComplete — gates the ACK on the login status sweep
        // having finished for the active save (mirrors go's store.IsComplete gate).
        private readonly LocalStoreCompletion storeCompletion;

        public LocalPrologueBackend(
            LocalBackend backend, ILocalSaveDatabase saveDb, NetworkEventBus eventBus,
            LocalStoreCompletion storeCompletion)
        {
            this.backend = backend;
            this.saveDb = saveDb;
            this.eventBus = eventBus;
            this.storeCompletion = storeCompletion;
        }

        // The localbackend prologueCompleted authority — same flow as the server handler:
        // session(active context) guard → store-complete gate → already-seen idempotent
        // short-circuit → DB update → respond. The model-update step the server has
        // (s.Store().User) has no localbackend analogue (no in-memory model — see class doc);
        // AccountStore's login snapshot is deliberately NOT touched, matching the server
        // (its login packet is also not retro-patched; the next login carries the
        // persisted 1).
        // SERVER-PARITY: go/lobbyd/route/user/prologue.go#handlePrologueCompleted — change both sides
        public async UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
        {
            // No active save loaded → nothing to mark (the gating flow only runs after a
            // successful localbackend login, so this is a caller-bug guard, mirroring the
            // server's session requirement).
            if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
            {
                return Reject(EErrorCode.InvalidState, onError);
            }

            // Store-complete gate — the localbackend mirror of the server handler's
            // rtutil.ValidateStoreComplete(s.Store()): reject if the login status sweep has
            // not finished loading every domain model for this save. In a correct flow the
            // sweep runs (and latches) before the prologue cutscene ACK, so this never fires
            // — it is the same defensive assertion go's gate is. InvalidState mirrors go's
            // CodeInvalidState gate-fail and is the sanctioned localbackend freshness-guard code
            // (LocalReject clamps it to a recoverable Toast, never an app-close).
            if (!storeCompletion.IsComplete(backend.ActiveSaveId.Value))
            {
                return Reject(EErrorCode.InvalidState, onError);
            }

            var ack = new PrologueCompleted();

            try
            {
                // Idempotent short-circuit (the server handler's IsPrologueSeen() check):
                // a replayed completion call is a cheap no-op OK, never an error.
                if (await saveDb.GetIsPrologueSeenAsync(backend.ActiveSaveId.Value))
                {
                    onSuccess?.Invoke(ack);
                    return new NetworkResponse<PrologueCompleted> { IsSuccess = true, Data = ack };
                }

                await saveDb.SetPrologueSeenAsync(backend.ActiveSaveId.Value);
            }
            catch
            {
                // DB failure → reject; the flag stays 0 so the prologue replays next
                // login (the designed at-least-once behavior — the caller logs and
                // continues, never blocking game entry).
                return Reject(EErrorCode.InvalidState, onError);
            }

            // Refresh the write-driven rolling backup after the committed flag write
            // (LOCALBACKEND.md §6 step 5 — once per committed mutation; non-fatal inside).
            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            onSuccess?.Invoke(ack);
            return new NetworkResponse<PrologueCompleted> { IsSuccess = true, Data = ack };
        }

        // Typed reject helper — thin wrapper over the shared LocalReject.Create, which
        // resolves the code's Handle and publishes the Proto on the bus so
        // ServerErrorService toasts it (localbackend Handle policy: see LocalReject).
        private NetworkResponse<PrologueCompleted> Reject(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<PrologueCompleted>(eventBus, code, onError);
        }
    }
}
#endif
