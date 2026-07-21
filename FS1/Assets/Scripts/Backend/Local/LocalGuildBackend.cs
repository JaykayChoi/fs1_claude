#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/guild/guild_create.go#handleCreate — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_leave.go#handleLeave — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_disband.go#handleDisband — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_status.go#handleStatus — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_members.go#handleMembers — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_applicants.go#handleApplicants — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_notices_get.go#handleNoticesGet — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_notices_mark_read.go#handleNoticesMarkRead — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_search.go#handleSearch — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_set_emblem.go#handleSetEmblem — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_set_notice.go#handleSetNotice — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_get.go#handleStorageGet — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_deposit.go#handleStorageDeposit — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_withdraw.go#handleStorageWithdraw — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_join.go#handleJoin — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_approve.go#handleApprove — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_reject.go#handleReject — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_kick.go#handleKick — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_transfer_master.go#handleTransferMaster — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_appoint_vice.go#handleAppointVice — change both sides
    // SERVER-PARITY: go/lobbyd/route/guild/guild_remove_vice.go#handleRemoveVice — change both sides
    // (The seven above are the multi-user social ops the go server owns fully; in single-player
    //  localbackend they degrade to no-op success — SF-3 — but the file-pair anchor is still required
    //  so the serverparity CI link-checker stays green on both sides.)
    // SERVER-PARITY exception: guild chat + push (N1..N7) are go-only (STEAM_BUILD_MODE excluded —
    // pushd + chat), so this backend has NO chat method and no LocalGuildChatBackend twin.
    //
    // Guild (길드) domain localbackend — the localbackend authority for the guild CRUD lifecycle +
    // emblem + the shared storage vault. It implements IGuildBackend and is the localbackend twin of
    // the go handlers under route/guild. It validates against its in-memory Secure* LocalGuildModel
    // (loaded lazily from the encrypted SQLite guild tables), persists to SQLite in ONE tx, then
    // publishes the SAME L2C event types the go server returns on NetworkEventBus (and the matching
    // ItemDiffEvent for the currency/goods movements the create/storage ops make — the LOCALBACKEND.md
    // GOTCHA: localbackend publishing bypasses NetworkClientBase.DispatchResponseEffects, so ItemStore
    // is driven manually).
    //
    // LAZY-LOADED (the auction-board pattern): guild is NOT part of the login status sweep (it has no
    // Store to publish at login), so the model loads on the FIRST call via EnsureLoadedAsync, and
    // reloads on a save switch (the LoadedForSaveId freshness stamp). It is NOT an ILocalStatusLoader.
    //
    // SINGLE-PLAYER RETURN CONTRACT (SF-3, the authoritative pin — used identically here, in the code,
    // and in any doc):
    //   - create                 -> REAL: self becomes the sole Master of a new 1-member guild.
    //   - leave / disband        -> REAL. (leave always rejects GuildMasterCannotLeave in single-player
    //                               because the only member IS the master; disband is the real exit.)
    //   - set-emblem             -> REAL.
    //   - status / members /
    //     storage-get            -> REAL reads of the save's OWN guild (empty when in no guild;
    //                               a foreign guild_id in members yields an empty member list).
    //   - storage deposit /
    //     withdraw               -> REAL: gated on the first fleet docked at the homestead
    //                               (LocalFleetWorld.IsFirstFleetDockedAtHomestead -> PortTooFar),
    //                               stackable-only (unique/Money -> GuildStorageItemNotStackable),
    //                               slot cap = MaxStorageSlots(CalcLevel(exp)) -> GuildStorageFull,
    //                               stock -> GuildStorageInsufficient.
    //   - join / approve / reject
    //     / kick / transfer /
    //     appoint-vice /
    //     remove-vice / search    -> NO-OP SUCCESS returning an EMPTY payload, NEVER InvalidState.
    //                               A single-player world has no other players to join/approve/kick/
    //                               transfer to, and no cross-player directory to search. These
    //                               resolve success with an empty guild/members/results so a caller
    //                               is never wedged by a spurious rejection.
    //   - InvalidState is reserved for the localbackend-only guards (no active save / never-loaded
    //     model / tx throw), NEVER for a routine guild rejection (those each carry a specific
    //     handle:toast CodeGuild* reason).
    public sealed class LocalGuildBackend : IGuildBackend
    {
        private readonly LocalBackend backend;
        private readonly ILocalGuildDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory guild authority (loaded lazily from the encrypted guild tables). Every
        // mutation validates against + mutates THIS instance, never a Store.
        private readonly LocalGuildModel guildModel;

        // The guild-domain validation/derive layer (the go wguild mirror): CalcLevel + caps +
        // name/role/permission predicates.
        private readonly LocalGuildWorld guildWorld;

        // The SHARED item authority (the SAME DI singleton the Item loader fills). Create spends gold
        // against it; deposit consumes goods; withdraw grants goods — all through the shared item world.
        private readonly LocalItemWorld itemWorld;

        // The fleet dock gate (the go wfleet.IsFirstFleetDockedAtHomestead mirror). Storage deposit +
        // withdraw require the first fleet docked at the homestead (the physical vault-access gate).
        private readonly LocalFleetWorld fleetWorld;

        // The SHARED facility model (read-only here — the SAME DI singleton the Facility loader/
        // mutations maintain). Storage WITHDRAW is a Goods grant into the receiving inventory, so it
        // reads the placed storage's capacity for the storage-capacity gate (LocalStorageGuard via
        // itemWorld.ValidateOptionalDiff) BEFORE persisting — the localbackend mirror of the go
        // withdraw's pre-tx witem.ValidateDiff. Deposit is a CONSUME (net-negative) so it is never
        // gated. This backend only READS capacity, never mutates the facility model.
        private readonly LocalFacilityModel facilityModel;

        // Serializes the WHOLE of each mutation (validate -> tx -> mutate -> publish) on this instance,
        // exactly like LocalTradeBackend.mutationLock — every gate runs before the first await and the
        // model is mutated after commit, so without this lock two overlapping calls could both
        // validate the same pre-state.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalGuildBackend(
            LocalBackend backend, ILocalGuildDatabase db, NetworkEventBus eventBus, ICmsProvider cms,
            LocalGuildModel guildModel, LocalGuildWorld guildWorld, LocalItemWorld itemWorld,
            LocalFleetWorld fleetWorld, LocalFacilityModel facilityModel)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.guildModel = guildModel;
            this.guildWorld = guildWorld;
            this.itemWorld = itemWorld;
            this.fleetWorld = fleetWorld;
            this.facilityModel = facilityModel;
        }

        // Wall-clock now in unix SECONDS (localbackend single-player has no server clock — mirror
        // LocalMailBackend.NowSec). Used for created_unix_sec / joined_unix_sec stamps.
        private static long NowSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // Loads the save's guild aggregate into the model on first use / after a save switch (the
        // lazy auction-board pattern). Returns false when there is no active save (the caller rejects
        // InvalidState — the localbackend-only guard). Idempotent: a no-op when already fresh.
        private async UniTask<bool> EnsureLoadedAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return false;
            }
            if (guildModel.LoadedForSaveId != null && guildModel.LoadedForSaveId == backend.ActiveSaveId)
            {
                return true;
            }
            List<GuildRow> guildRows = await db.GetActiveSaveGuildRowsAsync();
            List<GuildMemberRow> memberRows = await db.GetActiveSaveGuildMemberRowsAsync();
            List<GuildItemRow> itemRows = await db.GetActiveSaveGuildItemRowsAsync();
            guildModel.LoadFrom(guildRows, memberRows, itemRows, backend.ActiveSaveId.Value);
            return true;
        }

        // guild/create — the caller creates a new guild as its sole Master (AC-5..AC-8). Charges the
        // GuildCreateCost gold in the same tx (0 = free). REAL in single-player.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_create.go#handleCreate — change both sides
        public async UniTask<NetworkResponse<GuildCreate>> CreateGuildAsync(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<GuildCreate> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildCreate>(EErrorCode.InvalidState, onError);
                }
                // Name gate (rune-length, reusing the nickname rule) + join-policy gate — routine,
                // player-correctable rejections -> InvalidParam (never InvalidState).
                if (!guildWorld.IsValidGuildName(name) || !joinPolicy.IsValid())
                {
                    return Reject<GuildCreate>(EErrorCode.InvalidParam, onError);
                }
                // Already-in-a-guild gate: a save may belong to exactly one guild.
                if (guildModel.MyGuildId != 0)
                {
                    return Reject<GuildCreate>(EErrorCode.GuildAlreadyJoinedAnotherGuild, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                int goldItemNo = (int)ItemNoGold.Value;
                long goldCost = GuildCreateCost.Value;
                // Affordability gate against the Secure* item model (only when the cost is non-zero).
                if (goldCost > 0 && !itemWorld.CheckCost(goldItemNo, goldCost))
                {
                    return Reject<GuildCreate>(EErrorCode.InsufficientItem, onError);
                }

                // Resolve the create-time emblem pick (0/unknown → default guild_amblem_001),
                // mirroring guild_create.go's existence check + fallback.
                int resolvedEmblem = cms.ContainsGuildEmblem(emblemNo) ? emblemNo : 1;

                long guildId = await db.GetNextGuildIdAsync();
                long nowSec = NowSec();
                const int serverId = 1; // single-player: the users.server_id default (auction parity).

                // Persist (the first await into the tx): gold deduct -> guilds INSERT -> guild_members
                // INSERT. A DB throw leaves the model untouched (mutated only after commit) -> InvalidState.
                try
                {
                    await db.SaveGuildCreateAsync(
                        userId, guildId, serverId, userId, name, (int)joinPolicy, 0L, resolvedEmblem, nowSec,
                        goldCost > 0 ? goldItemNo : 0, goldCost);
                }
                catch
                {
                    return Reject<GuildCreate>(EErrorCode.InvalidState, onError);
                }

                // After commit (main thread via the resumed SyncContext): mirror the new guild into the
                // model, spend the gold from the item model (negative delta for the ItemDiff bridge),
                // refresh the backup, then publish.
                var entry = new LocalGuildEntry
                {
                    GuildId = guildId,
                    ServerId = serverId,
                    MasterUserId = userId,
                    Name = name,
                    JoinPolicy = joinPolicy,
                    EmblemNo = resolvedEmblem,
                    CreatedUnixSec = nowSec,
                    Exp = (SecureLong)0L,
                };
                entry.Members.Add(new LocalGuildMemberEntry
                {
                    MemberUserId = userId,
                    Role = EGuildRole.Master,
                    JoinedUnixSec = nowSec,
                });
                guildModel.AddGuild(entry);

                List<Item> itemDiff = goldCost > 0
                    ? itemWorld.ConsumeStackItemToDiff(new Dictionary<int, long> { { goldItemNo, goldCost } })
                    : new List<Item>();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildCreate
                {
                    Guild = BuildGuildDto(entry),
                    Members = BuildMemberDtos(entry),
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<GuildCreate>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildCreate> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/leave — the caller (non-master) leaves their guild (AC-14, AC-15). REAL. In
        // single-player the sole member IS the master, so this always rejects GuildMasterCannotLeave
        // (faithful to the go rule — the master must disband, not leave).
        // SERVER-PARITY: go/lobbyd/route/guild/guild_leave.go#handleLeave — change both sides
        public async UniTask<NetworkResponse<GuildLeave>> LeaveGuildAsync(
            Action<GuildLeave> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildLeave>(EErrorCode.InvalidState, onError);
                }
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry))
                {
                    return Reject<GuildLeave>(EErrorCode.GuildNotMember, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                if (RoleOf(entry, userId) == EGuildRole.Master)
                {
                    return Reject<GuildLeave>(EErrorCode.GuildMasterCannotLeave, onError);
                }

                // Non-master leave (unreachable in single-player, kept for parity): delete the member
                // + clear the save's guild pointer.
                try
                {
                    await db.SaveGuildDeleteAsync(userId, entry.GuildId);
                }
                catch
                {
                    return Reject<GuildLeave>(EErrorCode.InvalidState, onError);
                }
                guildModel.RemoveMyGuild();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildLeave();
                eventBus.Publish<GuildLeave>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildLeave> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/disband — the master deletes a SOLO guild (AC-19). REAL. Deletes the guild + members +
        // applicants + vault + the pointer, atomically.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_disband.go#handleDisband — change both sides
        public async UniTask<NetworkResponse<GuildDisband>> DisbandGuildAsync(
            Action<GuildDisband> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildDisband>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry)
                    || RoleOf(entry, userId) != EGuildRole.Master)
                {
                    return Reject<GuildDisband>(EErrorCode.GuildNotMaster, onError);
                }
                // Solo-only: any member beyond the master blocks disband (never in single-player).
                if (entry.Members.Count > 1)
                {
                    return Reject<GuildDisband>(EErrorCode.GuildHasMembers, onError);
                }

                try
                {
                    await db.SaveGuildDeleteAsync(userId, entry.GuildId);
                }
                catch
                {
                    return Reject<GuildDisband>(EErrorCode.InvalidState, onError);
                }
                guildModel.RemoveMyGuild();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildDisband();
                eventBus.Publish<GuildDisband>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildDisband> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/setEmblem — the manager sets the guild emblem (AC-39, AC-40). REAL. UNGATED (no level
        // gate): existence + manager permission only.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_set_emblem.go#handleSetEmblem — change both sides
        public async UniTask<NetworkResponse<GuildSetEmblem>> SetEmblemAsync(
            int emblemNo,
            Action<GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildSetEmblem>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry)
                    || !guildWorld.IsManager(RoleOf(entry, userId)))
                {
                    return Reject<GuildSetEmblem>(EErrorCode.GuildNotManager, onError);
                }
                // Existence-only validation (no level gate) — a missing emblem is a routine toast.
                if (!cms.ContainsGuildEmblem(emblemNo))
                {
                    return Reject<GuildSetEmblem>(EErrorCode.GuildEmblemNotFound, onError);
                }

                try
                {
                    await db.SaveGuildSetEmblemAsync(userId, entry.GuildId, emblemNo);
                }
                catch
                {
                    return Reject<GuildSetEmblem>(EErrorCode.InvalidState, onError);
                }
                entry.EmblemNo = emblemNo;
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildSetEmblem { Guild = BuildGuildDto(entry) };
                eventBus.Publish<GuildSetEmblem>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildSetEmblem> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/setNotice — manager edits the guild notice (공지, B1). REAL: the notice is a
        // guild-level field the solo master owns in single-player. Length-checked via
        // guildWorld.IsValidGuildNotice (GuildNoticeTooLong); an empty notice clears it. Single-table
        // guilds UPDATE, mirroring SetEmblemAsync.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_set_notice.go#handleSetNotice — change both sides
        public async UniTask<NetworkResponse<GuildSetNotice>> SetNoticeAsync(
            string notice,
            Action<GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildSetNotice>(EErrorCode.InvalidState, onError);
                }
                long userId = backend.ActiveSaveId.Value.Value;
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry)
                    || !guildWorld.IsManager(RoleOf(entry, userId)))
                {
                    return Reject<GuildSetNotice>(EErrorCode.GuildNotManager, onError);
                }
                // Length gate (rune count) — a too-long notice is a routine toast, never invalid_state.
                if (!guildWorld.IsValidGuildNotice(notice))
                {
                    return Reject<GuildSetNotice>(EErrorCode.GuildNoticeTooLong, onError);
                }

                try
                {
                    await db.SaveGuildSetNoticeAsync(userId, entry.GuildId, notice);
                }
                catch
                {
                    return Reject<GuildSetNotice>(EErrorCode.InvalidState, onError);
                }
                entry.Notice = notice;
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildSetNotice { Guild = BuildGuildDto(entry) };
                eventBus.Publish<GuildSetNotice>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildSetNotice> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/status — the caller's own guild + member list (AC-21). REAL read. A caller in no guild
        // gets an empty payload (zero-value Guild, empty Members), NOT an error.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_status.go#handleStatus — change both sides
        public async UniTask<NetworkResponse<GuildStatus>> GetGuildStatusAsync(
            Action<GuildStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildStatus>(EErrorCode.InvalidState, onError);
                }
                var result = new GuildStatus { Members = new List<GuildMember>() };
                if (guildModel.TryGetMyGuild(out LocalGuildEntry entry))
                {
                    result.Guild = BuildGuildDto(entry);
                    result.Members = BuildMemberDtos(entry);
                }
                eventBus.Publish<GuildStatus>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildStatus> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/members — a guild's member list by id (AC-22). REAL for the save's OWN guild; a
        // foreign guild_id yields an empty list (single-player only knows its own guild).
        // SERVER-PARITY: go/lobbyd/route/guild/guild_members.go#handleMembers — change both sides
        public async UniTask<NetworkResponse<GuildMembers>> GetMembersAsync(
            GuildId guildId,
            Action<GuildMembers> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildMembers>(EErrorCode.InvalidState, onError);
                }
                var members = new List<GuildMember>();
                if (guildModel.TryGetGuild((long)(ulong)guildId, out LocalGuildEntry entry))
                {
                    members = BuildMemberDtos(entry);
                }
                var result = new GuildMembers { Members = members };
                eventBus.Publish<GuildMembers>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildMembers> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/applicants — the pending join-applicant list (B2). ALWAYS EMPTY in single-player: no
        // cross-player applicants (SF-3) and guild_applicants is inert. Returns an empty list without a
        // query and publishes nothing (no applicant Store; the VM reads the return value).
        // SERVER-PARITY: go/lobbyd/route/guild/guild_applicants.go#handleApplicants — change both sides
        public UniTask<NetworkResponse<GuildApplicants>> GetApplicantsAsync(
            GuildId guildId,
            Action<GuildApplicants> onSuccess = null,
            Action<Proto> onError = null)
            => NoOp(new GuildApplicants { Applicants = new List<GuildApplicant>() }, onSuccess);

        // guild/noticesGet — the guild notice feed (알림, B6). ALWAYS EMPTY in single-player (SF-3):
        // no local social events write notices, so the feed never has rows. Returns empty without a
        // query and publishes nothing.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_notices_get.go#handleNoticesGet — change both sides
        public UniTask<NetworkResponse<GuildNoticesGet>> GetNoticesAsync(
            Action<GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null)
            => NoOp(new GuildNoticesGet { Notices = new List<GuildNotice>() }, onSuccess);

        // guild/noticesMarkRead — mark the feed read (B6). No-op in single-player (the feed is empty).
        // SERVER-PARITY: go/lobbyd/route/guild/guild_notices_mark_read.go#handleNoticesMarkRead — change both sides
        public UniTask<NetworkResponse<GuildNoticesMarkRead>> MarkNoticesReadAsync(
            Action<GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null)
            => NoOp(new GuildNoticesMarkRead(), onSuccess);

        // guild/storageGet — read the shared vault contents. REAL. Member-only.
        // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_get.go#handleStorageGet — change both sides
        public async UniTask<NetworkResponse<GuildStorageGet>> StorageGetAsync(
            Action<GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildStorageGet>(EErrorCode.InvalidState, onError);
                }
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry))
                {
                    return Reject<GuildStorageGet>(EErrorCode.GuildNotMember, onError);
                }
                var result = new GuildStorageGet { Items = BuildVaultDtos(entry) };
                eventBus.Publish<GuildStorageGet>(result);
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildStorageGet> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/storageDeposit — move `amount` of `itemNo` from the warehouse into the vault (AC-41,
        // AC-42, AC-53). REAL. Gates IN ORDER (each its own reject code, no state mutated until all pass).
        // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_deposit.go#handleStorageDeposit — change both sides
        public async UniTask<NetworkResponse<GuildStorageDeposit>> StorageDepositAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // Amount must be positive — a malformed request, not a routine rejection.
                if (amount <= 0)
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.InvalidParam, onError);
                }
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.InvalidState, onError);
                }
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry))
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.GuildNotMember, onError);
                }
                // Fleet-docked gate — the physical hand-off happens at the homestead vault.
                if (!fleetWorld.IsFirstFleetDockedAtHomestead())
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.PortTooFar, onError);
                }

                int no = (int)itemNo;
                // Stackable-only guard (FS-B2): guild_items carries item_no+amount only (no
                // item_id/lv/opt), so an instanced/unique or Money item can never occupy a slot.
                CmsItemRow row = cms.GetItem(no);
                if (row == null || row.ItemType == EItemType.Money || ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.GuildStorageItemNotStackable, onError);
                }
                // Capacity gate: a NEW distinct item_no opens a slot, capped by the current level's
                // MaxStorageSlots. A top-up of an existing slot is never blocked.
                if (!entry.Vault.ContainsKey(no))
                {
                    int slotCap = guildWorld.MaxStorageSlots(guildWorld.CalcLevel((long)entry.Exp));
                    if (entry.Vault.Count >= slotCap)
                    {
                        return Reject<GuildStorageDeposit>(EErrorCode.GuildStorageFull, onError);
                    }
                }
                // Warehouse sufficiency (validate-only; the wrong-door throw can't happen — guarded
                // stackable-only above).
                var need = new Dictionary<int, long> { { no, amount } };
                if (!itemWorld.ConsumeWarehouseFor(need))
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.InsufficientItem, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                try
                {
                    await db.SaveGuildStorageDepositAsync(userId, entry.GuildId, no, amount);
                }
                catch
                {
                    return Reject<GuildStorageDeposit>(EErrorCode.InvalidState, onError);
                }

                // After commit: consume the goods from the item model (negative delta for the bridge),
                // add to the vault model, refresh backup, publish.
                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(need);
                entry.Vault.TryGetValue(no, out SecureLong prev);
                entry.Vault[no] = (SecureLong)((long)prev + amount);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildStorageDeposit
                {
                    Items = BuildVaultDtos(entry),
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<GuildStorageDeposit>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildStorageDeposit> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // guild/storageWithdraw — move `amount` of `itemNo` from the vault into the warehouse (AC-43,
        // AC-54). REAL. Grants through the shared item pipeline (publishes ItemDiff). (GetItem-track /
        // users.level plumbing is go-only for the guild vault — plan P14.)
        // SERVER-PARITY: go/lobbyd/route/guild/guild_storage_withdraw.go#handleStorageWithdraw — change both sides
        public async UniTask<NetworkResponse<GuildStorageWithdraw>> StorageWithdrawAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (amount <= 0)
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.InvalidParam, onError);
                }
                if (!await EnsureLoadedAsync())
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.InvalidState, onError);
                }
                if (!guildModel.TryGetMyGuild(out LocalGuildEntry entry))
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.GuildNotMember, onError);
                }
                if (!fleetWorld.IsFirstFleetDockedAtHomestead())
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.PortTooFar, onError);
                }

                int no = (int)itemNo;
                if (cms.GetItem(no) == null)
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.InvalidParam, onError);
                }
                // Stock gate: the vault must hold >= the requested amount.
                entry.Vault.TryGetValue(no, out SecureLong held);
                if ((long)held < amount)
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.GuildStorageInsufficient, onError);
                }

                // Storage-capacity gate on the RECEIVING inventory — the localbackend mirror of the
                // go withdraw's pre-tx witem.ValidateDiff (guild_storage_withdraw.go): a grant can
                // push the user's total Goods past the placed storage's capacity, which the go server
                // REJECTS, so the localbackend must too (LOCALBACKEND.md §4 / STEAM_BUILD_MODE.md:
                // every NEW Goods-granting backend calls the guard). ValidateOptionalDiff runs the
                // per-item MaxAmount cap FIRST, then the storage clause, returning the specific reason
                // code (ItemLimitExceeded / StorageCapacityExceeded) — no mutation on reject.
                var grant = new Dictionary<int, long> { { no, amount } };
                EErrorCode? gateErr = itemWorld.ValidateOptionalDiff(grant, facilityModel);
                if (gateErr != null)
                {
                    return Reject<GuildStorageWithdraw>(gateErr.Value, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveGuildStorageWithdrawAsync(userId, entry.GuildId, no, amount, cms);
                }
                catch
                {
                    return Reject<GuildStorageWithdraw>(EErrorCode.InvalidState, onError);
                }

                // After commit: mirror the grant into the item model + build the signed ItemDiff,
                // decrement the vault model (drop the slot at 0), refresh backup, publish.
                // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go withdraw threads two grant-site
                // standing rules the localbackend intentionally OMITS here — wtrack.AccumulateToDiff
                // (GetItem quest progress) and witem.UserLevelDeltaFromDiff (the users.level shadow).
                // Both are go-server-only by design: users.level is a write-only-never-read shadow, and
                // GetItem quest progress off a guild-vault withdraw is not a cheat-relevant invariant
                // the localbackend must mirror (single-player). Do NOT implement them in C#.
                itemWorld.ApplyGrantedRows(granted);
                List<Item> itemDiff = itemWorld.BuildGrantedItemDiff(granted, grant);
                long remaining = (long)held - amount;
                if (remaining > 0)
                {
                    entry.Vault[no] = (SecureLong)remaining;
                }
                else
                {
                    entry.Vault.Remove(no);
                }
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new GuildStorageWithdraw
                {
                    Items = BuildVaultDtos(entry),
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<GuildStorageWithdraw>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);
                return new NetworkResponse<GuildStorageWithdraw> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // ---- Single-player no-op social ops (SF-3): success + empty payload, never InvalidState ----
        // A single-player world has no other players, so join/approve/reject/kick/transfer/vice all
        // resolve success with an empty payload and search returns an empty result set. They touch no
        // state and publish nothing (an empty guild published on the bus could wrongly clear a Store),
        // so a caller is never wedged by a spurious rejection.

        public UniTask<NetworkResponse<GuildJoin>> JoinGuildAsync(
            GuildId guildId, string message, Action<GuildJoin> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildJoin(), onSuccess);

        public UniTask<NetworkResponse<GuildApprove>> ApproveApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildApprove> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildApprove(), onSuccess);

        public UniTask<NetworkResponse<GuildReject>> RejectApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildReject> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildReject(), onSuccess);

        public UniTask<NetworkResponse<GuildKick>> KickMemberAsync(
            UserId userId, Action<GuildKick> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildKick(), onSuccess);

        public UniTask<NetworkResponse<GuildTransferMaster>> TransferMasterAsync(
            UserId userId, Action<GuildTransferMaster> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildTransferMaster(), onSuccess);

        public UniTask<NetworkResponse<GuildAppointVice>> AppointViceAsync(
            UserId userId, Action<GuildAppointVice> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildAppointVice(), onSuccess);

        public UniTask<NetworkResponse<GuildRemoveVice>> RemoveViceAsync(
            UserId userId, Action<GuildRemoveVice> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildRemoveVice(), onSuccess);

        public UniTask<NetworkResponse<GuildSearch>> SearchGuildsAsync(
            string text, Action<GuildSearch> onSuccess = null, Action<Proto> onError = null)
            => NoOp(new GuildSearch { Guilds = new List<Guild>() }, onSuccess);

        // Resolves a no-op social op: success + the given empty payload, onSuccess invoked, no publish.
        private static UniTask<NetworkResponse<T>> NoOp<T>(T empty, Action<T> onSuccess)
        {
            onSuccess?.Invoke(empty);
            return UniTask.FromResult(new NetworkResponse<T> { IsSuccess = true, Data = empty });
        }

        // ---- DTO builders (Secure* model entry -> plain co wire types) ----

        private Guild BuildGuildDto(LocalGuildEntry entry)
        {
            return new Guild
            {
                GuildId = (GuildId)(ulong)entry.GuildId,
                ServerId = (ServerId)(uint)entry.ServerId,
                Name = entry.Name,
                MasterUserId = (UserId)(uint)entry.MasterUserId,
                JoinPolicy = entry.JoinPolicy,
                MemberCount = entry.Members.Count,
                Exp = (long)entry.Exp,
                EmblemNo = entry.EmblemNo,
                CreatedUnixSec = entry.CreatedUnixSec,
                Notice = entry.Notice ?? string.Empty,
            };
        }

        private List<GuildMember> BuildMemberDtos(LocalGuildEntry entry)
        {
            var members = new List<GuildMember>(entry.Members.Count);
            foreach (LocalGuildMemberEntry m in entry.Members)
            {
                members.Add(new GuildMember
                {
                    UserId = (UserId)(uint)m.MemberUserId,
                    // The member display name is not stored in the localbackend guild_members table
                    // (single-player has no cross-player nickname directory); left empty. The client
                    // resolves the solo master's own name from AccountStore where needed.
                    Name = string.Empty,
                    Role = m.Role,
                    Level = m.Level, // B4: users.level shadow, joined in GetActiveSaveGuildMemberRowsAsync.
                    Contribution = m.Contribution, // B5: display/sort only, always 0 (no accrual source).
                    JoinedUnixSec = m.JoinedUnixSec,
                });
            }
            return members;
        }

        private List<GuildItem> BuildVaultDtos(LocalGuildEntry entry)
        {
            var items = new List<GuildItem>(entry.Vault.Count);
            foreach (KeyValuePair<int, SecureLong> kv in entry.Vault)
            {
                items.Add(new GuildItem
                {
                    ItemNo = (ItemNo)kv.Key,
                    Amount = (long)kv.Value,
                });
            }
            return items;
        }

        // The caller's role within a member set (Member if not found — the caller is a member by
        // construction of every REAL op that reaches here). Mirror of go wguild.RoleOf.
        private static EGuildRole RoleOf(LocalGuildEntry entry, long userId)
        {
            foreach (LocalGuildMemberEntry m in entry.Members)
            {
                if (m.MemberUserId == userId)
                {
                    return m.Role;
                }
            }
            return EGuildRole.Member;
        }

        // Typed reject helper — the shared LocalReject.Create bridge (resolves the code's Handle +
        // publishes the Proto so ServerErrorService toasts it, matching the online HandleError path).
        private NetworkResponse<T> Reject<T>(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<T>(eventBus, code, onError);
        }
    }
}
#endif
