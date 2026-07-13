#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using FS1.Steam;
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/auth/auth.go#newLoginPacket — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): localbackend Login synthesis — NetworkSession.IsValid
    // stays false, AccountId and UserId derive from TWO DISTINCT values (users.account_id vs
    // users.user_id), the session id is a `local:` string, and there is NO server session /
    // last_lobbyd_id CAS-claim analogue (go's claimUserLobbydOwnership). Single-player has no
    // session/cluster machinery to mirror.
    //
    // IAuthBackend implementation for the Steam (no-network-capable) login path.
    //
    // Responsibilities:
    //   1. Verifies that the calling handler (Continue / New Game / Load Game)
    //      has set an active save context on LocalBackend before LoginAsync fires.
    //   2. Resolves the player nickname from users.character_name via
    //      LocalSaveBackend.LoadSaveAsync — no cached duplicate on LocalBackend
    //      (single-source-of-truth, see plan ADR).
    //   3. Synthesizes a Login object with locally-minted fields.
    //   4. Publishes the Login on NetworkEventBus so AccountStore (and any other
    //      Login subscriber) populates exactly as it does on the Dev path, where
    //      LobbyClient.ReqDevLogin's onSuccess auto-publishes via PublishL2CResponse.
    //   5. Returns a successful NetworkResponse<Login>.
    //
    // IMPORTANT post-condition asymmetry:
    //   LocalAuthBackend does NOT call NetworkSession.StoreLoginData. NetworkSession
    //   remains invalid after a successful Steam auth. Any future feature that checks
    //   NetworkSession.IsValid must guard on BuildMode.Steam. See IAuthBackend XML doc.
    //
    // Only handles SteamAuthRequest; throws ArgumentException for any other type.
    public sealed class LocalAuthBackend : IAuthBackend
    {
        private readonly LocalBackend backend;
        private readonly ISteamIdProvider steamProvider;
        private readonly GameClock clock;
        private readonly NetworkEventBus eventBus;

        // LocalSaveBackend is injected so the nickname is resolved by querying the
        // authoritative users.character_name column at auth time (no cached
        // duplicate on LocalBackend).
        private readonly LocalSaveBackend saveBackend;

        // The save DB layer, injected to stamp users.last_login_dt at auth time (the
        // localbackend mirror of the server recording a login on the users row).
        private readonly ILocalSaveDatabase saveDb;

        // The SHARED in-memory Secure* user-state model (DI singleton) — seeded here at login from
        // users.homestead_expansion_count, the localbackend mirror of go loading s.Store().User at
        // session bootstrap. Seeding at login (not lazily) guarantees the Track world can read the
        // ExpandTile completion count before any reward/complete runs (LocalUserModel header).
        private readonly LocalUserModel userModel;

        public LocalAuthBackend(
            LocalBackend backend,
            ISteamIdProvider steamProvider,
            GameClock clock,
            NetworkEventBus eventBus,
            LocalSaveBackend saveBackend,
            ILocalSaveDatabase saveDb,
            LocalUserModel userModel)
        {
            this.backend = backend;
            this.steamProvider = steamProvider;
            this.clock = clock;
            this.eventBus = eventBus;
            this.saveBackend = saveBackend;
            this.saveDb = saveDb;
            this.userModel = userModel;
        }

        /// <inheritdoc/>
        // SERVER-PARITY: go/lobbyd/route/auth/auth.go#newLoginPacket — change both sides
        public async UniTask<NetworkResponse<Login>> AuthenticateAsync(
            IAuthRequest request, CancellationToken ct)
        {
            if (request is not SteamAuthRequest)
            {
                throw new ArgumentException(
                    $"LocalAuthBackend cannot handle request type {request.GetType().Name}",
                    nameof(request));
            }

            // Resolve the Steam ID (real or mock — SteamIdProvider handles both).
            // Not strictly needed for the active-context check below, but keeping
            // the call here verifies Steam access early and matches the plan shape.
            var steamId = await steamProvider.GetSteamIdAsync(ct);

            // The active save context MUST be set by the calling handler (Continue /
            // New Game / Load Game) BEFORE LoginAsync is invoked. If it is missing,
            // return a typed error so LoginViewModel's result.ErrorData path works
            // without adding a new codegen enum entry this session.
            //
            // DELIBERATE LocalReject bypass: this Proto is built raw (no bus publish)
            // because the error fires on the LOGIN screen, where LoginViewModel owns
            // the error surface via result.ErrorData — the global ServerErrorService
            // toast is an in-game surface and would be a duplicate/contextless popup
            // here. Do NOT "fix" this by routing through LocalReject.Create.
            // Shape verified: NetworkResponse<T>.ErrorData : Error (HttpTransport.cs:23),
            //   Error.Info : Proto (Co_gen.cs:20), Proto.Code : EErrorCode (Error_gen.cs:62),
            //   EErrorCode.InvalidState = 13 (Error_gen.cs:36).
            if (!backend.HasActiveContext)
            {
                return new NetworkResponse<Login>
                {
                    IsSuccess = false,
                    ErrorData = new Error
                    {
                        Info = new Proto { Code = EErrorCode.InvalidState },
                    },
                };
            }

            // Resolve the player nickname from the authoritative SQLite row.
            // LoadSaveAsync queries users.character_name; no cached duplicate.
            var loadResult = await saveBackend.LoadSaveAsync(backend.ActiveSaveId.Value, ct);
            string characterName = loadResult.IsSuccess ? loadResult.File?.CharacterName : null;
            string nickname = string.IsNullOrEmpty(characterName) ? "Player" : characterName;

            // Stamp users.last_login_dt (unix seconds) — the localbackend mirror of the server
            // recording the login on the users row.
            await saveDb.UpdateLastLoginAsync(backend.ActiveSaveId.Value, clock.GetUnixSec());

            // Read the prologue-watched flag from the users row so the synthesized Login
            // gates the prologue exactly like the server's login packet does (a fresh
            // save seeds 0 → prologue plays; LocalPrologueBackend sets 1 on completion).
            bool isPrologueSeen =
                await saveDb.GetIsPrologueSeenAsync(backend.ActiveSaveId.Value);

            // Read the persisted homestead expansion count from the users row so the synthesized
            // Login carries it exactly like the go server's newLoginPacket (which sets
            // HomesteadExpansionCount from s.HomesteadExpansionCount()). Without this, a re-login
            // re-seeds AccountStore.HomesteadExpansionCount to 0 and the owned area / 공관 popup
            // appear reset even though LocalUserBackend.ExpandTileAsync persisted the count.
            // SERVER-PARITY: go/lobbyd/route/auth/auth.go#newLoginPacket — change both sides.
            int homesteadExpansionCount =
                await saveDb.GetHomesteadExpansionCountAsync(backend.ActiveSaveId.Value);

            // Seed the SHARED user model with the login count (the go s.Store().User load mirror), so
            // the Track world's ExpandTile completion check reads the right count from the same
            // instance LocalUserBackend advances — even for a quest whose target is already met at
            // login (no expand this session). LocalUserBackend's lazy-seed then finds it fresh and
            // reuses it. LoadedForSaveId stamps the active save, so a save switch re-seeds.
            userModel.Seed(homesteadExpansionCount, backend.ActiveSaveId.Value);

            // AccountId and UserId now derive from TWO DISTINCT values (server parity):
            // AccountId from users.account_id (the locally-minted random id, ActiveOwnerId)
            // and UserId from users.user_id (the AUTOINCREMENT row id, ActiveSaveId). The
            // UserId(uint) ctor needs a uint while user_id is a long — narrow with an explicit
            // range guard (never a bare cast) so an out-of-range id fails loudly instead of
            // silently wrapping. AUTOINCREMENT ids count up from 1, so this cannot fire in
            // practice (uint.MaxValue rows per DB); the guard documents the contract.
            long userIdValue = backend.ActiveSaveId.Value.Value;
            if (userIdValue <= 0 || userIdValue > uint.MaxValue)
            {
                throw new InvalidOperationException(
                    $"[LocalAuthBackend] users.user_id {userIdValue} is outside the " +
                    "UserId(uint) range — cannot synthesize a Login for this save.");
            }

            // Synthesize the Login object. Field names verified against
            // FS1/Assets/Scripts/Network/L2C_gen.cs:207-236.
            // AccountId(uint) / UserId(uint) / I64Id(long) ctors verified at
            // FS1/Assets/Scripts/Cms/Id.cs:16, 63, 345.
            var login = new Login
            {
                // Int-based since the SaveId Guid→long retype (renders the user_id digits).
                SessionId = $"local:{backend.ActiveSaveId.Value}",
                AccountId = new AccountId(backend.ActiveOwnerId.Value),
                UserId = new UserId((uint)userIdValue),
                Nickname = nickname,
                // Steam mode has no session expiry concept.
                SessionTimeoutSec = int.MaxValue,
                ResetCycleHour = 0,
                ResetCycleWeekday = 0,
                ResetCycleDay = 1,
                ServersPerCluster = 1,
                ServerLocale = "en",
                // GameClock.GetUnixSec() returns long; I64Id(long) ctor matches.
                ServerUnixSec = new I64Id(clock.GetUnixSec()),
                Created = false,
                AppleId = null,
                GoogleId = null,
                Email = null,
                AccessToken = null,
                AccountCreatedUnixSec = new I64Id(0),
                NicknameChangeCount = 0,
                HomesteadExpansionCount = homesteadExpansionCount,
                IsPrologueSeen = isPrologueSeen,
                InvitorUserId = new UserId(0),
                Cached = false,
                TimeZoneUtcOffsetInSec = 0,
                // ClientCacheJsons must be an empty List, not null: any iterating
                // subscriber would NullReferenceException on a null list.
                ClientCacheJsons = new List<ClientCacheJson>(),
            };

            // Publish on NetworkEventBus so AccountStore and other Login subscribers
            // populate via their existing subscriptions — same pattern as the Dev path
            // where LobbyClient.ReqDevLogin's onSuccess fires PublishL2CResponse.
            // Explicit <Login> type parameter prevents the T=object boxing path in
            // NetworkEventBus.Publish<T> (verified at NetworkEventBus.cs:40-45).
            // NOTE: NetworkSession.StoreLoginData is intentionally NOT called.
            // NetworkSession.IsValid stays false in Steam mode.
            eventBus.Publish<Login>(login);

            return new NetworkResponse<Login> { IsSuccess = true, Data = login };
        }
    }
}
#endif
