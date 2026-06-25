#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/user/nickname.go#handleRegisterNickname — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): nickname onboarding drops go's DuplicateNickname
    // (MySQL unique-violation) branch and the forbidden-name / pushd branch, and writes
    // users.character_name instead of the server's nicknames table — all single-player-meaningless.
    // Auto-nickname IS mirrored (go createNicknameAuto, gameRule.genNicknameAuto ON): New-Game
    // seeds users.character_name with a "Port"+5char auto-nickname (LocalSaveDatabase.GenAutoNickname),
    // so every new save boots already named and RegisterNickname below ALWAYS rejects
    // AlreadyHaveNickname — exactly as go's handleRegisterNickname rejects when User.Name is set.
    // The handler is retained for the defensive not-yet-named (NULL character_name) path.
    //
    // User domain localbackend — the IUserBackend authority for the Steam /
    // LocalBackend build (the localbackend mirror of go route/user/nickname.go
    // handleRegisterNickname).
    //
    // Unlike the Facility/Mail/Fleet backends this is NOT a status loader and holds NO
    // in-memory Secure* model: the nickname is a plain text field on the users row,
    // written once here and read back at the NEXT auth time (LocalAuthBackend
    // synthesizes Login.Nickname from users.character_name). It is not cheat-relevant
    // economic state (a chosen display name is not an amount/cap/level), so the DB row
    // is the single source and the validation reads it directly.
    //
    // Localbackend divergences from the server handler, all by design (single-player):
    //   - The server writes the nicknames table; in localbackend the nickname lives on
    //     users.character_name (the column the localbackend Login synthesis reads).
    //   - The DuplicateNickname (MySQL unique-violation) branch is multiplayer-only —
    //     there is one user per localbackend DB, so a global nickname-uniqueness check is
    //     meaningless and is intentionally dropped.
    //   - The forbidden-name check (gconf.IsPushdEnabled → notifier.CheckForbiddenName)
    //     depends on pushd, which does not exist in localbackend; dropped.
    // The kept invariants mirror the server: empty → InvalidNickname; already set →
    // AlreadyHaveNickname.
    public sealed class LocalUserBackend : IUserBackend
    {
        private readonly LocalBackend backend;

        // The Save DB layer owns the users-row SQL (this backend owns no conn / no SQL,
        // the established two-class split).
        private readonly ILocalSaveDatabase saveDb;

        // Used for the L2C publish (parity with the server response being published on
        // the bus via NetworkClientBase.PublishL2CResponse) and for LocalReject's failure
        // publish.
        private readonly NetworkEventBus eventBus;

        public LocalUserBackend(
            LocalBackend backend, ILocalSaveDatabase saveDb, NetworkEventBus eventBus)
        {
            this.backend = backend;
            this.saveDb = saveDb;
            this.eventBus = eventBus;
        }

        // SERVER-PARITY: go/lobbyd/route/user/nickname.go#handleRegisterNickname — change both sides
        // The localbackend registerNickname authority — same flow as the server handler:
        // validate (empty → InvalidNickname) → already-registered guard
        // (non-empty character_name → AlreadyHaveNickname) → DB update → publish + respond.
        public async UniTask<NetworkResponse<RegisterNickname>> RegisterNicknameAsync(
            string nickname,
            Action<RegisterNickname> onSuccess = null,
            Action<Proto> onError = null)
        {
            // No active save loaded → nothing to register against (the onboarding flow
            // only runs after a successful localbackend login, so this is a caller-bug guard,
            // mirroring the server's session requirement).
            if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
            {
                return Reject(EErrorCode.InvalidState, onError);
            }

            // Empty-name reject (the server's len(nickname) == 0 → CodeInvalidNickname).
            if (string.IsNullOrEmpty(nickname))
            {
                return Reject(EErrorCode.InvalidNickname, onError);
            }

            try
            {
                // Already-have-nickname guard (the server's len(User.Name) != 0 →
                // CodeAlreadyHaveNickname). In localbackend the persisted name is
                // users.character_name; a non-empty value means it was already set.
                var save = await saveDb.GetSaveAsync(backend.ActiveSaveId.Value);
                if (save != null && !string.IsNullOrEmpty(save.CharacterName))
                {
                    return Reject(EErrorCode.AlreadyHaveNickname, onError);
                }

                await saveDb.SetCharacterNameAsync(backend.ActiveSaveId.Value, nickname);
            }
            catch
            {
                // DB failure → reject (no persist). The freshness/tx-throw class maps to
                // InvalidState (no go analogue), per the localbackend reject-code policy.
                return Reject(EErrorCode.InvalidState, onError);
            }

            // Refresh the write-driven rolling backup after the committed name write
            // (LOCALBACKEND.md §6 step 5 — once per committed mutation; non-fatal inside).
            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            // NameChangeCount mirrors the server's s.Store().User.NameChangeCount = 1 on a
            // first registration.
            var ack = new RegisterNickname { Nickname = nickname, NicknameChangeCount = 1 };

            // Publish for parity with the online path (the server's L2C response is put on
            // the bus by PublishL2CResponse). No Store consumes RegisterNickname today —
            // the nickname surfaces through the next Login synthesis — but publishing keeps
            // the localbackend path symmetric with the server response.
            eventBus.Publish<RegisterNickname>(ack);

            onSuccess?.Invoke(ack);
            return new NetworkResponse<RegisterNickname> { IsSuccess = true, Data = ack };
        }

        // Typed reject helper — thin wrapper over the shared LocalReject.Create, which
        // resolves the code's Handle and publishes the Proto on the bus so
        // ServerErrorService toasts it (localbackend Handle policy: see LocalReject).
        private NetworkResponse<RegisterNickname> Reject(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<RegisterNickname>(eventBus, code, onError);
        }
    }
}
#endif
