#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
#if !FS1_STEAM_RELEASE
using FS1.Backend.Dto;
using FS1.Backend.Local.World;
#endif

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/friend/friend.go — change both sides
    //
    // Friend (친구) domain localbackend — the localbackend twin of the go route/friend handlers. It
    // implements IFriendBackend and is selected at the composition root in the Steam / localbackend
    // build. It is STATEFUL for GUESTBOOK (방명록) only; the friend GRAPH stays empty by design.
    //
    // (a) FRIEND GRAPH IS AN ONLINE FEATURE — the release localbackend list is EMPTY BY DESIGN. A
    //     friend graph is a cross-player social network; a single-player localbackend world has no
    //     other players. So every GRAPH read (recommend / search / list / presence) resolves success
    //     with an EMPTY summary list, and every GRAPH mutation (addRequest / respond / delete / block
    //     / unblock) resolves NO-OP SUCCESS with an empty payload — never a rejection, so a caller is
    //     never wedged. This IS the spec-correct Steam RELEASE behavior, not a stub.
    //
    // (b) GUESTBOOK IS STATEFUL — persisted to the encrypted SQLite `guestbooks` table via
    //     LocalFriendDatabase. This backend is the localbackend authority for guestbook write/delete/
    //     list: it validates (empty / rune-length), persists in ONE tx (INSERT + ring-trim), refreshes
    //     the backup, then publishes the SAME L2C.Guestbook* event the go server returns so a future
    //     GuestbookStore ingests it exactly as it would a server response. There is NO Secure* model —
    //     guestbook text is display data, not a cheat-relevant numeric invariant (LOCALBACKEND.md §4).
    //     The go server additionally gates on friend_blocks + forbidden-word (pushd); both are
    //     intentionally dropped here — see the per-method INTENTIONAL DIVERGENCE notes.
    //
    // (c) The DEV-ONLY procedural PASSIVE-BOT scaffold is now IMPLEMENTED (dev/editor only), gated
    //     #if FS1_INCLUDE_LOCALBACKEND && !FS1_STEAM_RELEASE — see LocalFriendBotScaffold. In a
    //     dev/editor build the friend GRAPH reads (list / recommend / search / presence) return the
    //     procedural bots and PUBLISH the L2C payload so FriendStore fills, the mutations flip the
    //     in-memory bot friend/blocked sets, VisitAsync renders a bot's procedural homestead, and
    //     HelpFacilityAsync grants the PLAYER the heart (money-type) against the shared LocalItemModel.
    //     A Steam RELEASE build compiles the bots OUT: every graph read then falls back to the EMPTY
    //     Success path and every mutation to no-op success — the release friend list stays EMPTY by
    //     design (friend is an online feature; note (a) is the release contract). The bots are PASSIVE
    //     (never send requests / write guestbook / help back) and Steam-excluded (no pushd, no
    //     receiver-side boost).
    //
    // (d) STATUS-LOADER + friend RED-DOT (US-010/011/012): this backend is ALSO an ILocalStatusLoader
    //     (Order 8). At login it publishes a FriendList (dev: the bot roster; release: empty) so
    //     FriendStore caches IncomingRequestCount BEFORE the friend HUD/popup opens — the localbackend
    //     mirror of the online path fetching friend/list in RemotePostLoginGameStateLoader, and of
    //     LocalMailBackend's loader priming the mail red-dot. The go NewFriendRequest pushd notification
    //     (friend_add_request.go, online-only) that lights the red-dot LIVE has its localbackend twin in
    //     PublishNewFriendRequestNotification — DORMANT by design (passive bots never send the player a
    //     request; pushd is Steam-excluded, so the twin drives the SAME client path by publishing the
    //     FriendList directly, like LocalCheatBackend re-publishing MailStatus).
    public sealed class LocalFriendBackend : IFriendBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly ILocalFriendDatabase db;
        private readonly NetworkEventBus eventBus;

        // Serializes the WHOLE of each guestbook op (validate -> tx -> backup -> reload -> publish) on
        // this instance, exactly like LocalGuildBackend.mutationLock — a read runs the same reload so
        // it must not observe a half-applied write.
        private readonly SemaphoreSlim mutationLock = new SemaphoreSlim(1, 1);

#if !FS1_STEAM_RELEASE
        // DEV/EDITOR ONLY (bots compiled out in Steam release). The heart grant in HelpFacilityAsync is
        // a REAL player-side item grant against the SHARED LocalItemModel — it needs the same item
        // plumbing the Cheat/Mail backends use (CMS classify, the items DB tx, the item-world grant
        // math, the GetItem track accumulation). The bot roster + graph state live in the scaffold.
        private readonly ICmsProvider cms;
        private readonly LocalItemModel itemModel;
        private readonly ILocalItemDatabase itemDb;
        private readonly LocalItemWorld itemWorld;
        private readonly LocalTrackBackend trackBackend;
        private readonly LocalFriendBotScaffold bots;
#endif

        public LocalFriendBackend(
            LocalBackend backend, ILocalFriendDatabase db, NetworkEventBus eventBus
#if !FS1_STEAM_RELEASE
            , ICmsProvider cms, LocalItemModel itemModel, ILocalItemDatabase itemDb,
            LocalItemWorld itemWorld, LocalTrackBackend trackBackend
#endif
            )
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
#if !FS1_STEAM_RELEASE
            this.cms = cms;
            this.itemModel = itemModel;
            this.itemDb = itemDb;
            this.itemWorld = itemWorld;
            this.trackBackend = trackBackend;
            this.bots = new LocalFriendBotScaffold(cms);
#endif
        }

        // ---- ILocalStatusLoader (LOAD half — login-time friend view) --------------------------------

        // Login-sweep slot. Friend has NO cross-domain dependency (nothing the sweep loads feeds it, and
        // no other loader reads it back), so it only needs to run after the core status domains
        // (Item 0 .. Track 7) — it primes FriendStore.IncomingRequestCount for the red-dot, nothing else.
        // Order 8 is SHARED with the publish-nothing economy loaders (LocalTownCommerceLoader /
        // LocalTradeEventLoader, both Order 8): harmless, because LocalPostLoginGameStateLoader sorts by
        // a STABLE OrderBy and friend is independent of the trade/town models, so the tie's run-order
        // among them is irrelevant.
        public int Order => 8;

        // At login publish a FriendList so FriendStore caches the incoming-request count BEFORE the friend
        // HUD/popup opens — the localbackend mirror of the online path fetching friend/list at login
        // (RemotePostLoginGameStateLoader) and of LocalMailBackend's loader priming the mail red-dot. Dev:
        // the passive-bot roster (IncomingRequests stays empty — bots never send the player a request, so
        // the red-dot is correctly off). Release: an empty FriendList (no other players). Unlike on-demand
        // ListAsync (which in release does NOT publish, so an idle list call never clears a populated
        // store), the login load ALWAYS publishes to establish the baseline count — an empty FriendList at
        // login is the correct initial state, not a spurious clear.
        public UniTask LoadAndPublishAsync()
        {
#if !FS1_STEAM_RELEASE
            eventBus.Publish<FriendList>(BuildBotFriendList());
#else
            eventBus.Publish<FriendList>(new FriendList
            {
                Friends = new List<FriendSummary>(),
                IncomingRequests = new List<FriendSummary>(),
                OutgoingRequests = new List<FriendSummary>(),
            });
#endif
            return UniTask.CompletedTask;
        }

        // ---- Guestbook (방명록) — STATEFUL ----------------------------------------------------------

        // guestbook/write — append `text` to `ownerUserId`'s book (writing on your OWN book is allowed).
        // Validation order mirrors go handleGuestbookWrite, EXCEPT two go gates are intentionally
        // dropped (see below): empty -> InvalidParam, rune-length > GuestbookTextMaxLength ->
        // GuestbookTextTooLong. Persists (INSERT + ring-trim to GuestbookRingSize) then publishes the
        // reloaded newest-first entries.
        public async UniTask<NetworkResponse<GuestbookWrite>> WriteGuestbookAsync(
            UserId ownerUserId, string text,
            Action<GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
                {
                    return Reject<GuestbookWrite>(EErrorCode.InvalidState, onError);
                }

                // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go handler ALSO rejects a block in either
                // direction (CodeFriendBlocked) and a forbidden word (pushd CheckForbiddenName ->
                // CodeGuestbookTextForbidden). The localbackend drops BOTH: the single-player friend
                // graph has no block state, and pushd (the forbidden-word source) is a Steam-excluded
                // feature (STEAM_BUILD_MODE.md). Do NOT add them here.

                if (string.IsNullOrEmpty(text))
                {
                    return Reject<GuestbookWrite>(EErrorCode.InvalidParam, onError);
                }
                // Rune (not UTF-16 char) length cap — parity with go's utf8.RuneCountInString.
                if (RuneCount(text) > GuestbookTextMaxLength.Value)
                {
                    return Reject<GuestbookWrite>(EErrorCode.GuestbookTextTooLong, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                long owner = (uint)ownerUserId;
                long entryId = await db.GetNextEntryIdAsync(userId);
                long nowSec = NowSec();
                const int serverId = 1; // single-player: the users.server_id default (auction parity).

                try
                {
                    await db.SaveGuestbookWriteAsync(
                        userId, entryId, owner, userId, serverId, text, nowSec,
                        GuestbookRingSize.Value);
                }
                catch
                {
                    return Reject<GuestbookWrite>(EErrorCode.InvalidState, onError);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                List<GuestbookEntry> entries = await LoadEntriesAsync(userId, owner);
                var result = new GuestbookWrite { Entries = entries };
                eventBus.Publish<GuestbookWrite>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuestbookWrite> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guestbook/delete — remove one entry; the caller must be the book's OWNER or the entry's
        // AUTHOR (mirror go handleGuestbookDelete). A missing entry maps to the SAME not-authorized
        // code so a probe cannot tell "gone" from "not yours". Response is the reloaded entries.
        public async UniTask<NetworkResponse<GuestbookDelete>> DeleteGuestbookAsync(
            UserId ownerUserId, GuestbookId entryId,
            Action<GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
                {
                    return Reject<GuestbookDelete>(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                GuestbookRow entry = await db.GetEntryAsync(userId, (long)(ulong)entryId);
                // Missing entry OR caller is neither owner nor author -> same not-authorized toast.
                if (entry == null || (entry.OwnerUserId != userId && entry.AuthorUserId != userId))
                {
                    return Reject<GuestbookDelete>(EErrorCode.GuestbookNotAuthorized, onError);
                }

                try
                {
                    await db.SaveGuestbookDeleteAsync(userId, (long)(ulong)entryId);
                }
                catch
                {
                    return Reject<GuestbookDelete>(EErrorCode.InvalidState, onError);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                List<GuestbookEntry> entries = await LoadEntriesAsync(userId, entry.OwnerUserId);
                var result = new GuestbookDelete { Entries = entries };
                eventBus.Publish<GuestbookDelete>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuestbookDelete> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guestbook/list — read `ownerUserId`'s book newest-first. Mirror go handleGuestbookList, EXCEPT
        // the go block gate is dropped (no block state in single-player) — an unconditional read.
        public async UniTask<NetworkResponse<GuestbookList>> ListGuestbookAsync(
            UserId ownerUserId,
            Action<GuestbookList> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!backend.ActiveSaveId.HasValue)
                {
                    return Reject<GuestbookList>(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                List<GuestbookEntry> entries = await LoadEntriesAsync(userId, (uint)ownerUserId);
                var result = new GuestbookList { Entries = entries };
                eventBus.Publish<GuestbookList>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuestbookList> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Reload an owner's book (capped at GuestbookRingSize) and map the DB rows to co wire entries.
        private async UniTask<List<GuestbookEntry>> LoadEntriesAsync(long userId, long ownerUserId)
        {
            List<GuestbookRow> rows =
                await db.LoadGuestbookAsync(userId, ownerUserId, GuestbookRingSize.Value);
            var entries = new List<GuestbookEntry>(rows.Count);
            foreach (GuestbookRow row in rows)
            {
                entries.Add(new GuestbookEntry
                {
                    EntryId = (GuestbookId)(ulong)row.EntryId,
                    AuthorUserId = (UserId)(uint)row.AuthorUserId,
                    AuthorName = row.AuthorName ?? string.Empty,
                    Text = row.Text,
                    CreatedUnixSec = row.CreatedUnixSec,
                });
            }
            return entries;
        }

        // ---- Friend graph — DEV bots (publish real data) / RELEASE empty reads + no-op mutations ----
        // In a dev/editor build (!FS1_STEAM_RELEASE) each read returns the procedural passive bots
        // (LocalFriendBotScaffold) and PUBLISHES the L2C payload so FriendStore fills exactly as it
        // would from a server response; each mutation flips the in-memory bot friend/blocked sets. In a
        // Steam RELEASE build the bots compile out and each falls back to the EMPTY Success (note (a) —
        // no publish of an empty payload) / no-op-success path, so the release friend list stays empty.

        public UniTask<NetworkResponse<FriendRecommend>> RecommendAsync(
            Action<FriendRecommend> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            return PublishSuccess(
                new FriendRecommend { Friends = CandidateSummaries(null) }, onSuccess);
#else
            return Success(new FriendRecommend { Friends = new List<FriendSummary>() }, onSuccess);
#endif
        }

        public UniTask<NetworkResponse<FriendSearch>> SearchAsync(
            string text,
            Action<FriendSearch> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            return PublishSuccess(
                new FriendSearch { Friends = CandidateSummaries(text) }, onSuccess);
#else
            return Success(new FriendSearch { Friends = new List<FriendSummary>() }, onSuccess);
#endif
        }

        public UniTask<NetworkResponse<FriendList>> ListAsync(
            Action<FriendList> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            // Friends = the bots currently marked friends; both request lists stay empty (passive bots
            // never send a request). Published so FriendStore ingests it like a server FriendList.
            return PublishSuccess(BuildBotFriendList(), onSuccess);
#else
            return Success(
                new FriendList
                {
                    Friends = new List<FriendSummary>(),
                    IncomingRequests = new List<FriendSummary>(),
                    OutgoingRequests = new List<FriendSummary>(),
                },
                onSuccess);
#endif
        }

        public UniTask<NetworkResponse<FriendPresence>> PresenceAsync(
            Action<FriendPresence> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            return PublishSuccess(new FriendPresence { Friends = FriendSummaries() }, onSuccess);
#else
            return Success(new FriendPresence { Friends = new List<FriendSummary>() }, onSuccess);
#endif
        }

        public UniTask<NetworkResponse<FriendAddRequest>> AddRequestAsync(
            UserId targetUserId,
            Action<FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            // Bots are passive, so an add IMMEDIATELY makes the target a friend (instant acceptance) —
            // the localbackend analogue of go handleAddRequest's reverse-pending "you both requested each
            // other → ACCEPT" branch, which likewise sends NO NewFriendRequest push. go's OTHER branch — a
            // genuinely NEW pending request — pushes NewFriendRequest to the RECIPIENT; that recipient-
            // notify twin is PublishNewFriendRequestNotification, which stays DORMANT here (passive bots
            // never create an incoming request for the player). The client re-reads the roster via
            // ListAsync, so no publish is needed on this player→bot add.
            bots.MakeFriend(NowSec(), (uint)targetUserId);
#endif
            return Success(new FriendAddRequest(), onSuccess);
        }

        public UniTask<NetworkResponse<FriendRespond>> RespondAsync(
            UserId userId, bool accept,
            Action<FriendRespond> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            // Passive bots never send a request, so there is nothing pending to respond to; an accept
            // is treated as an instant befriend (harmless), a decline as a no-op.
            if (accept)
            {
                bots.MakeFriend(NowSec(), (uint)userId);
            }
#endif
            return Success(new FriendRespond(), onSuccess);
        }

        public UniTask<NetworkResponse<FriendDelete>> DeleteAsync(
            UserId userId,
            Action<FriendDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            bots.RemoveFriend(NowSec(), (uint)userId);
#endif
            return Success(new FriendDelete(), onSuccess);
        }

        public UniTask<NetworkResponse<FriendBlock>> BlockAsync(
            UserId userId,
            Action<FriendBlock> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            bots.Block(NowSec(), (uint)userId);
#endif
            return Success(new FriendBlock(), onSuccess);
        }

        public UniTask<NetworkResponse<FriendUnblock>> UnblockAsync(
            UserId userId,
            Action<FriendUnblock> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            bots.Unblock(NowSec(), (uint)userId);
#endif
            return Success(new FriendUnblock(), onSuccess);
        }

        // friend/visit — READ-ONLY homestead snapshot. In a dev/editor build it returns the target
        // bot's owner summary + its procedural homestead (facility placement); in a Steam RELEASE build
        // the bots compile out and it resolves a no-op SUCCESS with an EMPTY FriendVisit (a single-player
        // release visit has nothing to show — note (a)).
        public UniTask<NetworkResponse<FriendVisit>> VisitAsync(
            UserId userId,
            Action<FriendVisit> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            // Return the target bot's owner summary + its procedural homestead. A non-bot target (the
            // save user / a bogus id) → FriendNotFound; a blocked bot → FriendBlocked. No publish — no
            // Store consumes FriendVisit; the caller reads the response payload (a VisitViewModel).
            long nowSec = NowSec();
            LocalFriendBotScaffold.Bot bot = bots.Find(nowSec, (uint)userId);
            if (bot == null)
            {
                return UniTask.FromResult(Reject<FriendVisit>(EErrorCode.FriendNotFound, onError));
            }
            if (bot.IsBlocked)
            {
                return UniTask.FromResult(Reject<FriendVisit>(EErrorCode.FriendBlocked, onError));
            }
            var payload = new FriendVisit
            {
                Owner = LocalFriendBotScaffold.ToSummary(bot),
                Facilities = new List<Facility>(bot.Homestead),
                HomesteadExpansionCount = bot.HomesteadExpansionCount,
                // go parity (FriendVisit.fleet_docked_at_home): the visitor scene renders the friend's
                // docked ship from this flag. Passive bots are always home, so bot.FleetDockedAtHome is
                // true; the release (empty) payload below leaves it default false.
                FleetDockedAtHome = bot.FleetDockedAtHome,
            };
            onSuccess?.Invoke(payload);
            return UniTask.FromResult(
                new NetworkResponse<FriendVisit> { IsSuccess = true, Data = payload });
#else
            return Success(
                new FriendVisit { Owner = new FriendSummary(), Facilities = new List<Facility>() },
                onSuccess);
#endif
        }

        // friend/helpFacility — help a friend's producing facility. In a dev/editor build this grants
        // the PLAYER the heart against the shared LocalItemModel (see HelpFacilityBotAsync); in a Steam
        // RELEASE build the bots compile out and it resolves a NO-OP SUCCESS with an EMPTY payload (no
        // friend to help — note (a)). There is NEVER a receiver-side boost or pushd (passive bots never
        // boost the player's own facilities; pushd is Steam-excluded).
        public UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null)
        {
#if !FS1_STEAM_RELEASE
            return HelpFacilityBotAsync(friendUserId, facilityId, onSuccess, onError);
#else
            return Success(new FriendHelpFacility { ItemDiff = new List<Item>() }, onSuccess);
#endif
        }

#if !FS1_STEAM_RELEASE
        // The DEV heart-grant path: helping a passive bot's producing facility grants the PLAYER
        // ItemNoHeart × FriendHelpHeartPerHelp (a money-type item) against the SHARED LocalItemModel —
        // the REAL player-side reward. Mirrors the LocalCheatBackend/LocalMailBackend item-grant
        // envelope: validate (self / friend / block / producing / daily give caps) → persist the heart
        // in the items DB tx (threading the GetItem track accumulation) → mirror the shared item model
        // → publish the ItemStore bridges (ItemDiffEvent delta + ItemStatusEvent post-state) →
        // BackupVerifiedAsync → raise the bot's intimacy + advance the daily counters → return the
        // heart ItemDiff + updated bot summary. There is NO receiver-side boost and NO pushd (passive
        // bots, Steam-excluded), so HelpBoostExpireUnixSec is always 0 and no facility_help_boosts row
        // is written. The response carries NO TrackDiff — trackBackend.ApplyAndPublish already drove
        // TrackStore via a TrackDiffEvent (the localbackend track bridge, exactly like MailReceive).
        private async UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityBotAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess, Action<Proto> onError)
        {
            await mutationLock.WaitAsync();
            try
            {
                // Freshness guard (localbackend-only, no go analogue): the SHARED item model must be
                // loaded for the active save before it is validated/mutated (mirror LocalCheatBackend
                // .IsContextFresh) — else a stale model would grant against the wrong save.
                if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue
                    || itemModel.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return Reject<FriendHelpFacility>(EErrorCode.InvalidState, onError);
                }

                long nowSec = NowSec();
                long targetId = (uint)friendUserId;

                // Validation order mirrors go handleHelpFacility: self → friend → block → producing →
                // give caps (each a specific FriendHelp*/Friend* toast).
                if (backend.ActiveSaveId.Value.Value == targetId)
                {
                    return Reject<FriendHelpFacility>(EErrorCode.FriendSelf, onError);
                }
                LocalFriendBotScaffold.Bot bot = bots.Find(nowSec, targetId);
                if (bot == null || !bot.IsFriend)
                {
                    return Reject<FriendHelpFacility>(EErrorCode.FriendNotFound, onError);
                }
                if (bot.IsBlocked)
                {
                    return Reject<FriendHelpFacility>(EErrorCode.FriendBlocked, onError);
                }
                if (FindProducingFacility(bot, (ulong)facilityId) == null)
                {
                    return Reject<FriendHelpFacility>(EErrorCode.FriendHelpNotProducing, onError);
                }
                // Daily give caps (per-friend + total), peeked WITHOUT mutating so a capped help never
                // grants a heart. Both map to FriendHelpGiveLimit (go parity).
                EErrorCode? capReject = bots.CheckGiveCaps(bot, nowSec);
                if (capReject != null)
                {
                    return Reject<FriendHelpFacility>(capReject.Value, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                int heartNo = (int)ItemNoHeart.Value;
                long heartAmount = FriendHelpHeartPerHelp.Value;
                var grants = new Dictionary<int, long> { { heartNo, heartAmount } };

                // GetItem 적립 (the localbackend GO_RULE hook mirror): compute the track change from the
                // heart grant and thread it into the SAME item tx (R2 same-tx).
                TrackUpsertData trackUpsert =
                    trackBackend.PrepareGetItemAccumulation(grants, out TrackAccumulationResult trackResult);

                // Persist (the first await): grant the one heart stack row in the items DB tx.
                ItemRow post;
                try
                {
                    post = await itemDb.CheatStackAsync(userId, heartNo, heartAmount, cms, trackUpsert);
                }
                catch
                {
                    return Reject<FriendHelpFacility>(EErrorCode.InvalidState, onError);
                }

                // After commit: mirror the grant into the shared item model + build both the post-state
                // (ItemStatusEvent) and the signed-delta (ItemDiffEvent + response ItemDiff) item lists.
                var granted = post != null ? new List<ItemRow>(1) { post } : new List<ItemRow>();
                List<Item> itemStatus = itemWorld.ApplyGrantedRows(granted);
                List<Item> itemDiff = itemWorld.BuildGrantedItemDiff(granted, grants);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Record the help only after the persist committed: raise the bot's intimacy + advance
                // the in-memory daily counters (a failed grant above never reaches here).
                bots.RecordHelp(bot);

                // Drive ItemStore (the localbackend GOTCHA bridge). ORDER MATTERS: the additive
                // ItemDiffEvent is published FIRST, then the absolute-post-state ItemStatusEvent, so the
                // cache lands exactly on the committed post-state regardless of prior heart holdings.
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                if (itemStatus.Count > 0)
                {
                    eventBus.Publish(new ItemStatusEvent(itemStatus));
                }
                // GetItem 적립 반영: track 모델 미러 + TrackDiffEvent publish (커밋 후).
                trackBackend.ApplyAndPublish(trackResult);

                var payload = new FriendHelpFacility
                {
                    ItemDiff = itemDiff,
                    Friend = LocalFriendBotScaffold.ToSummary(bot), // reflects the +intimacy
                    HelpBoostExpireUnixSec = (I64Id)0L,            // localbackend bots carry no boost
                };
                onSuccess?.Invoke(payload);
                return new NetworkResponse<FriendHelpFacility> { IsSuccess = true, Data = payload };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Finds a PRODUCING facility (State >= Placed, a recipe set, a crew assigned, the producing
        // clock running — the FacilityStore.IsProducing predicate) in the bot's homestead by id, or
        // null. A help targets a producing facility only (go FriendHelpNotProducing gate).
        private static Facility FindProducingFacility(LocalFriendBotScaffold.Bot bot, ulong facilityId)
        {
            if (bot.Homestead == null)
            {
                return null;
            }
            foreach (Facility f in bot.Homestead)
            {
                if ((ulong)f.Id == facilityId
                    && f.State >= EFacilityState.Placed
                    && f.ProductionNo.Value != 0
                    && f.ProducingStartUnixSec.Value != 0
                    && f.AssignedCrewNo.Value != 0)
                {
                    return f;
                }
            }
            return null;
        }

        // Builds the dev friend view published to FriendStore — the bots currently marked friends, with
        // BOTH request slices EMPTY: the procedural bots are PASSIVE and never send the player a request,
        // so IncomingRequests stays empty and the friend red-dot stays off (correct single-player state).
        // Shared by ListAsync (on-demand), LoadAndPublishAsync (login load), and
        // PublishNewFriendRequestNotification (the dormant push twin) so all three publish ONE shape.
        private FriendList BuildBotFriendList()
        {
            return new FriendList
            {
                Friends = FriendSummaries(),
                IncomingRequests = new List<FriendSummary>(),
                OutgoingRequests = new List<FriendSummary>(),
            };
        }

        // SERVER-PARITY: go/lobbyd/route/friend/friend_add_request.go#handleAddRequest — change both sides
        // Localbackend twin of the go NewFriendRequest pushd notification (US-011 parity). When the go
        // handler creates a NEW pending friend request it pushes NewFriendRequest to the RECIPIENT, whose
        // live client re-fetches friend/list and lights the friend red-dot from the incoming-request
        // slice. pushd is a Steam-excluded feature (no PushdEvent exists in localbackend mode), so the
        // localbackend drives the SAME client red-dot path by publishing the FriendList DIRECTLY on
        // NetworkEventBus — exactly how LocalCheatBackend re-publishes MailStatus to drive the live mail
        // red-dot.
        //
        // DORMANT by design: the procedural bots are PASSIVE (LocalFriendBotScaffold never sends the
        // player a request — see AddRequestAsync), so no incoming request is ever created locally and this
        // never fires. The path exists at parity with the go push; we do NOT fabricate a bot request to
        // force it (per US-011: "implement the code path at parity, don't force data").
        private void PublishNewFriendRequestNotification()
        {
            eventBus.Publish<FriendList>(BuildBotFriendList());
        }

        // Builds fresh FriendSummary payloads for the bots currently marked friends (a new list of new
        // instances each call, so a Store-cached payload never shares mutation with the live model).
        private List<FriendSummary> FriendSummaries()
        {
            List<LocalFriendBotScaffold.Bot> friends = bots.Friends(NowSec());
            var list = new List<FriendSummary>(friends.Count);
            foreach (LocalFriendBotScaffold.Bot b in friends)
            {
                list.Add(LocalFriendBotScaffold.ToSummary(b));
            }
            return list;
        }

        // Builds fresh FriendSummary payloads for the recommend / search candidate pool (non-friend,
        // non-blocked bots; `nameFilter` non-null filters by case-insensitive name substring).
        private List<FriendSummary> CandidateSummaries(string nameFilter)
        {
            List<LocalFriendBotScaffold.Bot> cand = bots.Candidates(NowSec(), nameFilter);
            var list = new List<FriendSummary>(cand.Count);
            foreach (LocalFriendBotScaffold.Bot b in cand)
            {
                list.Add(LocalFriendBotScaffold.ToSummary(b));
            }
            return list;
        }

        // Publishes the payload on the bus (so a Store ingests it like a server response) then resolves
        // a success — the bot-graph analog of Success() (which deliberately does NOT publish so an
        // empty release payload cannot wrongly clear a Store).
        private UniTask<NetworkResponse<T>> PublishSuccess<T>(T payload, Action<T> onSuccess)
        {
            eventBus.Publish(payload);
            onSuccess?.Invoke(payload);
            return UniTask.FromResult(new NetworkResponse<T> { IsSuccess = true, Data = payload });
        }
#endif

        // Resolves an empty-payload success for the friend GRAPH ops: onSuccess invoked, no publish
        // (an empty friend payload on the bus could wrongly clear a future FriendStore; nothing to
        // broadcast in single-player). Guestbook ops do NOT use this — they publish real data.
        private static UniTask<NetworkResponse<T>> Success<T>(T payload, Action<T> onSuccess)
        {
            onSuccess?.Invoke(payload);
            return UniTask.FromResult(new NetworkResponse<T> { IsSuccess = true, Data = payload });
        }

        // Typed reject helper — the shared LocalReject.Create bridge (resolves the code's Handle +
        // publishes the Proto so ServerErrorService toasts it, matching the online HandleError path).
        private NetworkResponse<T> Reject<T>(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<T>(eventBus, code, onError);
        }

        // Wall-clock now in unix SECONDS (localbackend single-player has no server clock — mirror
        // LocalGuildBackend.NowSec). Used for the guestbook created_unix_sec stamp.
        private static long NowSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // Rune (Unicode text-element) count — the C# equivalent of go's utf8.RuneCountInString, so a
        // multi-byte message (한글/emoji) is measured by visible units, not surrogate/UTF-16 char count.
        // Mirror of LocalGuildWorld.RuneCount / LocalUserBackend.RuneCount.
        private static int RuneCount(string s)
        {
            int count = 0;
            TextElementEnumerator e = StringInfo.GetTextElementEnumerator(s);
            while (e.MoveNext())
            {
                count++;
            }
            return count;
        }
    }
}
#endif
