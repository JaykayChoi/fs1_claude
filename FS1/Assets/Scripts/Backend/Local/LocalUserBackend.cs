#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Dto;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/user/nickname.go#handleRegisterNickname — change both sides
    // SERVER-PARITY: go/lobbyd/route/user/expand_tile.go#handleExpandTile — change both sides
    // SERVER-PARITY: go/lobbyd/route/user/profile_set_image.go#handleProfileSetImage — change both sides
    // SERVER-PARITY: go/lobbyd/route/user/profile_set_intro.go#handleProfileSetIntro — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): profile/setIntro drops go's forbidden-name / pushd
    // branch (pushd does not exist in localbackend — same divergence as registerNickname). The
    // profile fields (users.profile_image_no / users.intro) are plain display data, NOT
    // cheat-relevant economic state, so — like registerNickname's users.character_name — they hold
    // NO Secure* in-memory model: the DB row is the single source and setImage validates crew
    // ownership against the SHARED LocalCrewModel (the crew loader's model), not a private field.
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
    // handleRegisterNickname AND route/user/expand_tile.go handleExpandTile).
    //
    // This backend is NOT a status loader. Its two ops differ in cheat-relevance, so they
    // treat state differently:
    //   - registerNickname: the nickname is a plain text field on the users row
    //     (users.character_name), written once and read back at the NEXT auth time
    //     (LocalAuthBackend synthesizes Login.Nickname from it). It is NOT cheat-relevant
    //     economic state (a chosen display name is not an amount/cap/level), so it holds NO
    //     in-memory model — the DB row is the single source and the validation reads it directly.
    //   - expandTile: the homestead-expansion COUNT gates a paid, area-growing economic action, so
    //     it IS cheat-relevant. Per STEAM_BUILD_MODE.md § Cheat-Defense Layer 2, it validates/mutates
    //     against the SHARED in-memory Secure* LocalUserModel (never the display-cache Store, never a
    //     fresh mid-session DB read) — the go s.Store().User mirror, shared so the Track world reads
    //     the same count for ExpandTile quest completion. It is login-seeded (LocalAuthBackend) or
    //     lazy-seeded here on first use (see the userModel field + ExpandTileAsync comments). No
    //     LocalUserWorld: the go server keeps expandTile's logic in
    //     route/user (no world/wX), so the localbackend keeps it on this backend too (LOCALBACKEND.md
    //     §2 world-tier — go-faithful, not "incomplete").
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
        // the established two-class split). It owns the expandTile write-through tx too
        // (SaveExpandTileAsync — count bump + item deduct in one tx).
        private readonly ILocalSaveDatabase saveDb;

        // The SHARED Secure* item model (a DI singleton the Item loader fills; NOT new'd here) —
        // the cheat-defense authority the expandTile cost validates against (never the display-
        // cache ItemStore). Read for the Exp-total level gate + the cost sufficiency check.
        private readonly LocalItemModel itemModel;

        // The localbackend witem mirror — used post-commit to spend the single cost item in the
        // shared model and build the NEGATIVE-delta Item list for the L2C.ExpandTile.ItemDiff +
        // the ItemDiffEvent (the same idiom LocalFacilityBackend uses).
        private readonly LocalItemWorld itemWorld;

        // CMS access for the TileExpansion rows (next-step lookup, level gate, cost) + the
        // Exp-item / user-level derivation (CmsEx.ExpItemNo / UserLevelFromExp).
        private readonly ICmsProvider cms;

        // Used for the L2C publish (parity with the server response being published on
        // the bus via NetworkClientBase.PublishL2CResponse) and for LocalReject's failure
        // publish.
        private readonly NetworkEventBus eventBus;

        // Serializes expandTile against itself (a double-tap must not derive next twice off the
        // same count). Mirrors every other Local*Backend's mutationLock: the whole
        // seed/validate/persist/mutate/publish envelope runs under it, so the Secure* count and the
        // shared item model can never be observed mid-mutation by a concurrent call.
        private readonly SemaphoreSlim mutationLock = new SemaphoreSlim(1, 1);

        // The SHARED in-memory Secure* user-state model (a DI singleton, NOT new'd here) — the
        // Layer-2 cheat-defense authority for the homestead-expansion COUNT (a RAM scanner cannot
        // find a plaintext count; STEAM_BUILD_MODE.md § Layer 2). It is the localbackend mirror of
        // go's s.Store().User, shared so the Track world reads the SAME count this backend advances
        // (the ExpandTile quest completion value). LAZY-SEEDED from users.homestead_expansion_count
        // on the FIRST ExpandTile of a save that was not already login-seeded (LocalAuthBackend seeds
        // it at login in the normal flow), and thereafter the SOLE runtime source (never a fresh
        // mid-session DB read — that would defeat the Layer-2 defense). This backend is the ONLY
        // writer of the column, so seeding once per save has zero drift risk; the model's
        // LoadedForSaveId is the freshness stamp (a mismatch against backend.ActiveSaveId = a save
        // switch → re-seed for the new save).
        private readonly LocalUserModel userModel;

        // The SHARED Secure* crew model (a DI singleton the Crew loader fills; NOT new'd here) —
        // the ownership authority profile/setImage validates against (the profile image IS an owned
        // crew_no). The localbackend analog of the go handler's wdb.OwnsCrew read; validating against
        // the loaded model (never a fresh DB read) keeps setImage consistent with the crew authority.
        private readonly LocalCrewModel crewModel;

        public LocalUserBackend(
            LocalBackend backend, ILocalSaveDatabase saveDb, LocalItemModel itemModel,
            LocalItemWorld itemWorld, ICmsProvider cms, NetworkEventBus eventBus,
            LocalUserModel userModel, LocalCrewModel crewModel)
        {
            this.backend = backend;
            this.saveDb = saveDb;
            this.itemModel = itemModel;
            this.itemWorld = itemWorld;
            this.cms = cms;
            this.eventBus = eventBus;
            this.userModel = userModel;
            this.crewModel = crewModel;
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

        // SERVER-PARITY: go/lobbyd/route/user/expand_tile.go#handleExpandTile — change both sides
        // The localbackend 공관 tile-expansion authority — a faithful mirror of go's
        // handleExpandTile. Expands the homestead owned area by ONE step: derive next = curr + 1
        // (the request carries no desired count; the count is server/localbackend-owned), validate
        // the next TileExpansion row's max/level/cost gates against the in-memory Secure* count +
        // shared Secure* item model, then on success bump the count + deduct the single-item cost
        // in ONE SQLite tx, refresh the .bak, and publish BOTH the L2C.ExpandTile response AND the
        // matching negative ItemDiffEvent (localbackend bypasses NetworkClientBase's diff bridge, so
        // ItemStore needs the explicit publish — LOCALBACKEND.md §6 step 4 GOTCHA).
        //
        // Like every other localbackend mutation: all read/validate/decide runs BEFORE the first
        // await against the in-memory models (never the Stores, never a fresh mid-session DB read);
        // the DB tx is the first mutating await; the Secure* count mutation + item spend +
        // BackupVerified + Publish run AFTER the tx commits, on the resumed main thread. On a tx
        // throw the Secure* count + item model are still untouched, so the reject leaves model==DB.
        //
        // This is a SPEND, not a grant — there is deliberately NO GetItem/track accumulation (the
        // consumed cost item is not an acquisition), exactly like go handleExpandTile.
        //
        // Reject codes mirror go handleExpandTile (a specific reason per rejection, never
        // InvalidState for a routine reject): absent next-step row (already max) ->
        // TileExpansionMaxReached; user level below UserLevelLimit -> TileExpansionLevelRequired;
        // itemstore shortfall -> InsufficientItem. InvalidState is reserved for the localbackend-only
        // guards with no go analogue — no active save, a stale/never-loaded item model, and the
        // seed/tx-throw path.
        public async UniTask<NetworkResponse<ExpandTile>> ExpandTileAsync(
            Action<ExpandTile> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // No active save loaded → nothing to expand against (the popup only opens after a
                // successful localbackend login, so this is a caller-bug guard mirroring the server's
                // session requirement).
                if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
                {
                    return RejectExpand(EErrorCode.InvalidState, onError);
                }

                // Item-model freshness guard (LOCALBACKEND.md G1): the SHARED item model must be
                // loaded for THIS save. The level gate + cost check read it, so a stale/never-loaded
                // model (a save switch before the Item loader re-populated it) must reject rather
                // than validate against another save's items. Mirrors LevelUpStorage's guard.
                if (itemModel.LoadedForSaveId == null
                    || itemModel.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectExpand(EErrorCode.InvalidState, onError);
                }

                SaveId activeSave = backend.ActiveSaveId.Value;

                // Lazy-seed the shared Secure* model on first use (or after a save switch) — the
                // fallback for the standalone / test path that never ran a full login (LocalAuthBackend
                // seeds it at login in the normal flow, so this usually finds it already fresh and
                // skips). This backend is the SOLE writer of homestead_expansion_count, so a single
                // seed-at-first-use is drift-free; thereafter we validate/mutate against the Secure*
                // model ONLY (never a fresh DB read — that would defeat the Layer-2 cheat defense). A
                // DB read failure maps to InvalidState (the localbackend seed/tx-throw class, no go
                // analogue).
                if (!userModel.IsLoadedFor(activeSave))
                {
                    int seed;
                    try
                    {
                        seed = await saveDb.GetHomesteadExpansionCountAsync(activeSave);
                    }
                    catch
                    {
                        return RejectExpand(EErrorCode.InvalidState, onError);
                    }
                    userModel.Seed(seed, activeSave);
                }

                // The next expansion step = current count + 1. TileExpansion rows are 1-indexed by
                // step number (No == step), so step N's row describes the Nth expansion's cost/gate.
                int curr = userModel.HomesteadExpansionCount;
                int next = curr + 1;

                // Missing next-step row = already at the maximum expansion (the last TileExpansion
                // row). A routine, recoverable rejection (specific toast code, NEVER InvalidState —
                // that would toast + quit the app on a mis-tap).
                CmsTileExpansionRow row = cms.GetTileExpansion(next);
                if (row == null || row.IsInvalid())
                {
                    return RejectExpand(EErrorCode.TileExpansionMaxReached, onError);
                }

                // User-level gate: the next step's UserLevelLimit must be met. User level derives
                // from cumulative Exp = the Exp vault item's total amount (CmsEx.ExpItemNo, resolved
                // by ItemType==Exp at CMS load), read from the shared Secure* item model — the
                // localbackend analog of go's s.Store().Inven.MapByItemNo[cms.ExpItemNo].GetAmount().
                // Skipped when no Exp item is defined (CmsEx.ExpItemNo == 0), mirroring go's
                // `!cms.ExpItemNo.IsInvalid()` guard (no Exp to gate on).
                int expItemNo = CmsEx.ExpItemNo;
                if (expItemNo != 0)
                {
                    long totalExp = itemModel.OwnedAmount(expItemNo);
                    if (CmsEx.UserLevelFromExp(totalExp) < row.UserLevelLimit)
                    {
                        return RejectExpand(EErrorCode.TileExpansionLevelRequired, onError);
                    }
                }

                // Cost: a SINGLE item (row.ItemNo × row.ItemAmount), ITEMSTORE ONLY — a tile
                // expansion never draws from 선창 cargo (unlike facility/buy). Some rows are free
                // (ItemNo <= 0 or ItemAmount <= 0): then there is no consume and the ItemDiff stays
                // empty. Sufficiency is checked against the shared Secure* model (CheckCost ->
                // HasStack), never the display-cache Store.
                int costItemNo = row.ItemNo;
                long costAmount = row.ItemAmount;
                bool hasCost = costItemNo > 0 && costAmount > 0;
                if (hasCost && !itemWorld.CheckCost(costItemNo, costAmount))
                {
                    return RejectExpand(EErrorCode.InsufficientItem, onError);
                }

                // Persist in ONE tx (the FIRST mutating await): count bump + item deduct atomically
                // (users(5) before items(8), the go lock order). On a DB throw both the Secure* count
                // and the item model are still untouched (model == DB holds), so reject InvalidState.
                try
                {
                    await saveDb.SaveExpandTileAsync(
                        activeSave, curr, next, hasCost ? costItemNo : 0, hasCost ? costAmount : 0);
                }
                catch
                {
                    return RejectExpand(EErrorCode.InvalidState, onError);
                }

                // After commit (main thread via the resumed SyncContext): mutate the Secure* count,
                // spend the cost item in the shared model + build the negative-delta ItemDiff, refresh
                // the write-driven .bak ONCE for the whole tx, then publish. The expand_tile cost is
                // 골드 (Money — verified; TileExpansion.ItemNo is the gold currency), so it routes through
                // the Money-guarded currency door SpendCurrency (a Goods cost would throw loudly rather
                // than silently warehouse-only-consume it). Returns the { Amount = -costAmount } Item.
                // Write-through the shared model so a subsequent expand re-derives the next step from
                // fresh state AND the Track world reads the advanced count for ExpandTile completion.
                userModel.SetHomesteadExpansionCount(next);

                List<Item> itemDiff = hasCost
                    ? itemWorld.SpendCurrency(costItemNo, costAmount)
                    : new List<Item>();

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var expand = new ExpandTile
                {
                    NewHomesteadExpansionCount = next,
                    ItemDiff = itemDiff,
                };

                // Publish BOTH — parity with the online path where NetworkClientBase publishes the
                // L2C response AND extracts its ItemDiff into an ItemDiffEvent. AccountStore ingests
                // ExpandTile (the count), ItemStore ingests the ItemDiffEvent (the spend). The
                // localbackend bypasses that bridge, so this backend must publish the ItemDiffEvent
                // itself, or ItemStore would not reflect the deduction (§6 step 4 GOTCHA). Empty diff
                // (free expansion) skips the ItemDiffEvent (nothing to apply).
                eventBus.Publish<ExpandTile>(expand);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }

                onSuccess?.Invoke(expand);
                return new NetworkResponse<ExpandTile> { IsSuccess = true, Data = expand };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Typed reject helper for expandTile — thin wrapper over the shared LocalReject.Create
        // (resolves the code's Handle + publishes the Proto on the bus so ServerErrorService
        // toasts it; localbackend Handle policy: see LocalReject).
        private NetworkResponse<ExpandTile> RejectExpand(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ExpandTile>(eventBus, code, onError);
        }

        // SERVER-PARITY: go/lobbyd/route/user/profile_set_image.go#handleProfileSetImage — change both sides
        // The localbackend profile/setImage authority — mirror of go's handleProfileSetImage.
        // Sets the profile image to an OWNED crew's icon (the image IS a crew_no): validate crew
        // ownership against the SHARED LocalCrewModel, persist users.profile_image_no, refresh the
        // .bak, and publish L2C.ProfileSetImage. Profile data is plain display state (NOT
        // cheat-relevant), so there is no Secure* model to mutate — the DB row is the single source.
        //
        // Reject codes mirror go: not-owned crew -> ProfileCrewNotOwned. InvalidState is reserved
        // for the localbackend-only guards with no go analogue — no active save, a stale/never-loaded
        // crew model, and the DB-throw path.
        public async UniTask<NetworkResponse<ProfileSetImage>> SetProfileImageAsync(
            CrewNo crewNo,
            Action<ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null)
        {
            // No active save loaded → nothing to edit against (caller-bug guard mirroring the
            // server's session requirement).
            if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
            {
                return RejectImage(EErrorCode.InvalidState, onError);
            }

            SaveId activeSave = backend.ActiveSaveId.Value;

            // Crew-model freshness guard (LOCALBACKEND.md G1): the SHARED crew model must be loaded
            // for THIS save. The ownership check reads it, so a stale/never-loaded model must reject
            // rather than validate against another save's crews (mirrors ExpandTile's itemModel guard).
            if (crewModel.LoadedForSaveId == null || crewModel.LoadedForSaveId != activeSave)
            {
                return RejectImage(EErrorCode.InvalidState, onError);
            }

            // The profile image must be an OWNED crew (the go handler's wdb.OwnsCrew). A not-owned
            // crew is a routine, recoverable rejection (specific toast code, NEVER InvalidState).
            if (!crewModel.TryGetEntry(crewNo.Value, out _))
            {
                return RejectImage(EErrorCode.ProfileCrewNotOwned, onError);
            }

            try
            {
                await saveDb.SetProfileImageAsync(activeSave, crewNo.Value);
            }
            catch
            {
                // DB failure → reject (no persist); maps to InvalidState (the localbackend tx-throw
                // class, no go analogue).
                return RejectImage(EErrorCode.InvalidState, onError);
            }

            // Refresh the write-driven .bak after the committed write (LOCALBACKEND.md §6 step 6).
            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            var ack = new ProfileSetImage { ImageNo = crewNo.Value };

            // Publish for parity with the online path (the server's L2C response rides the bus via
            // PublishL2CResponse). No Store consumes ProfileSetImage today — the profile surfaces
            // elsewhere — but publishing keeps the localbackend path symmetric with the server.
            eventBus.Publish<ProfileSetImage>(ack);

            onSuccess?.Invoke(ack);
            return new NetworkResponse<ProfileSetImage> { IsSuccess = true, Data = ack };
        }

        // SERVER-PARITY: go/lobbyd/route/user/profile_set_intro.go#handleProfileSetIntro — change both sides
        // The localbackend profile/setIntro authority — mirror of go's handleProfileSetIntro.
        // Sets the one-line intro: validate the RUNE length (<= ProfileIntroMaxLength; an empty
        // intro clears it), persist users.intro, refresh the .bak, and publish L2C.ProfileSetIntro.
        //
        // INTENTIONAL DIVERGENCE: the go forbidden-name check (gconf.IsPushdEnabled →
        // notifier.CheckForbiddenName) depends on pushd, which does not exist in localbackend, so it
        // is dropped here — the same divergence as registerNickname.
        //
        // Reject codes mirror go: too-long -> ProfileIntroTooLong. InvalidState is reserved for the
        // localbackend-only guards (no active save, DB-throw path).
        public async UniTask<NetworkResponse<ProfileSetIntro>> SetProfileIntroAsync(
            string intro,
            Action<ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null)
        {
            if (!backend.ActiveSaveId.HasValue || !backend.OpenedSteamId.HasValue)
            {
                return RejectIntro(EErrorCode.InvalidState, onError);
            }

            string value = intro ?? string.Empty;

            // Rune (not UTF-16 char) length cap — parity with go's utf8.RuneCountInString. Empty is
            // allowed (clearing the intro). Too-long is a routine reject (specific toast code).
            if (RuneCount(value) > ProfileIntroMaxLength.Value)
            {
                return RejectIntro(EErrorCode.ProfileIntroTooLong, onError);
            }

            try
            {
                await saveDb.SetProfileIntroAsync(backend.ActiveSaveId.Value, value);
            }
            catch
            {
                return RejectIntro(EErrorCode.InvalidState, onError);
            }

            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            var ack = new ProfileSetIntro { Intro = value };
            eventBus.Publish<ProfileSetIntro>(ack);

            onSuccess?.Invoke(ack);
            return new NetworkResponse<ProfileSetIntro> { IsSuccess = true, Data = ack };
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create (resolve the code's
        // Handle + publish the Proto on the bus so ServerErrorService toasts it).
        private NetworkResponse<ProfileSetImage> RejectImage(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ProfileSetImage>(eventBus, code, onError);
        }

        private NetworkResponse<ProfileSetIntro> RejectIntro(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ProfileSetIntro>(eventBus, code, onError);
        }

        // Rune (Unicode text-element) count — the C# equivalent of go's utf8.RuneCountInString, so a
        // multi-byte intro (한글/emoji) is measured by visible units, not surrogate/UTF-16 char count.
        // Mirrors LocalGuildWorld.RuneCount (the established convention for this parity).
        private static int RuneCount(string s)
        {
            int count = 0;
            var e = StringInfo.GetTextElementEnumerator(s);
            while (e.MoveNext())
            {
                count++;
            }
            return count;
        }
    }
}
#endif
