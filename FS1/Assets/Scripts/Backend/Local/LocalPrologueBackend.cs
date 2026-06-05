#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Prologue domain offline backend — the IPrologueBackend authority for the Steam /
    // LocalBackend build (the offline mirror of go route/user/prologue.go
    // handlePrologueCompleted, same logic incl. the idempotent short-circuit).
    //
    // Unlike the Facility/Mail/Fleet backends this is NOT a status loader and holds NO
    // in-memory Secure* model: the flag is a one-way boolean on the users row, read once
    // at auth time (LocalAuthBackend synthesizes Login.IsPrologueSeen from it) and set
    // once here — it is not cheat-relevant economic state (skipping one's own intro
    // cutscene is not a cheat), so the DB row is the single source and the read-back
    // short-circuit queries it directly.
    public sealed class LocalPrologueBackend : IPrologueBackend
    {
        private readonly LocalBackend backend;

        // The Save DB layer owns the users-row SQL (this backend owns no conn / no SQL,
        // the established two-class split).
        private readonly ILocalSaveDatabase saveDb;

        // Only for LocalReject's failure publish (this backend publishes no L2C event of
        // its own — the prologue flag surfaces through the next Login synthesis).
        private readonly NetworkEventBus eventBus;

        public LocalPrologueBackend(
            LocalBackend backend, ILocalSaveDatabase saveDb, NetworkEventBus eventBus)
        {
            this.backend = backend;
            this.saveDb = saveDb;
            this.eventBus = eventBus;
        }

        // The offline prologueCompleted authority — same flow as the server handler:
        // session(active context) guard → already-seen idempotent short-circuit → DB
        // update → respond. The model-update step the server has (s.Store().User) has no
        // offline analogue (no in-memory model — see class doc); AccountStore's login
        // snapshot is deliberately NOT touched, matching the server (its login packet is
        // also not retro-patched; the next login carries the persisted 1).
        public async UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
        {
            // No active save loaded → nothing to mark (the gating flow only runs after a
            // successful offline login, so this is a caller-bug guard, mirroring the
            // server's session requirement).
            if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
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
        // ServerErrorService toasts it (offline Handle policy: see LocalReject).
        private NetworkResponse<PrologueCompleted> Reject(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<PrologueCompleted>(eventBus, code, onError);
        }
    }
}
#endif
