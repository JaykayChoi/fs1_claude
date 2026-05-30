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
    // IAuthBackend implementation for the Steam (offline-capable) login path.
    //
    // Responsibilities:
    //   1. Verifies that the calling handler (Continue / New Game / Load Game)
    //      has set an active save context on LocalBackend before LoginAsync fires.
    //   2. Resolves the player nickname from save_files.character_name via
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
        // authoritative save_files.character_name column at auth time (no cached
        // duplicate on LocalBackend).
        private readonly LocalSaveBackend saveBackend;

        public LocalAuthBackend(
            LocalBackend backend,
            ISteamIdProvider steamProvider,
            GameClock clock,
            NetworkEventBus eventBus,
            LocalSaveBackend saveBackend)
        {
            this.backend = backend;
            this.steamProvider = steamProvider;
            this.clock = clock;
            this.eventBus = eventBus;
            this.saveBackend = saveBackend;
        }

        /// <inheritdoc/>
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
            // LoadSaveAsync queries save_files.character_name; no cached duplicate.
            var loadResult = await saveBackend.LoadSaveAsync(backend.ActiveSaveId.Value, ct);
            string characterName = loadResult.IsSuccess ? loadResult.File?.CharacterName : null;
            string nickname = string.IsNullOrEmpty(characterName) ? "Player" : characterName;

            // Synthesize the Login object. Field names verified against
            // FS1/Assets/Scripts/Network/L2C_gen.cs:207-236.
            // AccountId(uint) / UserId(uint) / I64Id(long) ctors verified at
            // FS1/Assets/Scripts/Cms/Id.cs:16, 63, 345.
            var login = new Login
            {
                SessionId = $"local:{backend.ActiveSaveId.Value}",
                AccountId = new AccountId(backend.ActiveOwnerId.Value),
                UserId = new UserId(backend.ActiveOwnerId.Value),
                Nickname = nickname,
                // Steam mode has no session expiry concept.
                SessionTimeoutSec = int.MaxValue,
                ResetCycleHour = 0,
                ResetCycleWeekday = 0,
                ResetCycleDay = 1,
                ServersPerCluster = 1,
                ServerLocale = "en",
                // GameClock.GetUnixSec() returns long; I64Id(long) ctor matches.
                ServerUs = new I64Id(clock.GetUnixSec()),
                Created = false,
                AppleId = null,
                GoogleId = null,
                Email = null,
                AccessToken = null,
                AccountCreatedUs = new I64Id(0),
                NicknameChangeCount = 0,
                HomesteadExpansionCount = 0,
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
