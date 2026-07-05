#if FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD)
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/cheat/cheat.go#handleItem — change both sides
    // SERVER-PARITY: go/lobbyd/route/cheat/mail.go#handleMail — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): two go cheats are NOT mirrored in localbackend —
    // cheat/setBoolVar (a transient genv dev flag with no persisted localbackend analog) and
    // cheat/pendingMail (a server delivery-queue mechanism; localbackend has no pending pipeline, so
    // CheatPendingMailAsync materializes a real mail row instead). cheat/delUniqueItem IS mirrored
    // (handleDelUniqueItem <-> CheatDelUniqueItemAsync); chat/registerChat is an excluded Steam
    // feature, not a cheat (STEAM_BUILD_MODE.md), so neither is a divergence here.
    //
    // Cheat domain localbackend — the dev-only ICheatBackend authority for the Steam /
    // LocalBackend build (the localbackend mirror of go route/cheat/cheat.go + mail.go). Gated
    // FS1_INCLUDE_LOCALBACKEND && (UNITY_EDITOR || DEVELOPMENT_BUILD): the LocalBackend
    // intersection with ICheatBackend's own (UNITY_EDITOR || DEVELOPMENT_BUILD) gate, so no
    // cheat code ships in FS1_STEAM_RELEASE.
    //
    // Unlike the Facility/Mail/Fleet backends this is NOT a status loader — cheats have no
    // login-time load; they only mutate. It is therefore registered AsSelf as the localbackend
    // ICheatBackend (mirroring how RemoteCheatBackend is bound in RegisterDebugConsole), and
    // it does NOT own its own in-memory models: it reuses the SHARED LocalItemModel (filled
    // by the Item loader) for item grants/consumes and drives the SINGLE LocalMailBackend (the
    // mail loader + mutation authority) to surface a cheated mail. Both are DI singletons, so
    // the cheated state lands in the very models the rest of the localbackend validates
    // against — no second copy.
    //
    // Item bridge (the GOTCHA, LOCALBACKEND.md §6): cheat/item and cheat/newUniqueItem return
    // an ItemStatus POST-STATE snapshot, so this publishes an ItemStatusEvent (upsert by id) —
    // NOT an ItemDiffEvent (delta is reserved for spends like Facility.Buy). The online
    // NetworkClientBase.DispatchResponseEffects bridge does not run in localbackend, so this backend
    // must publish the matching item event itself for ItemStore to update.
    //
    // Mail surfacing (Critic #8): MailStore does NOT subscribe to CheatMail, so after inserting
    // a cheat mail row this calls the mail loader's LoadAndPublishAsync(), which republishes the
    // MailStatus the unchanged MailStore already ingests. There is no fake pushd/CheatMail event.
    // The inserted row persists, so the mail survives a reload.
    public sealed class LocalCheatBackend : ICheatBackend
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory items model (DI singleton — the SAME instance LocalItemBackend
        // loads and the Facility/Mail backends mutate). cheat/item and cheat/newUniqueItem
        // grant/consume against THIS model after their DB tx commits, mirroring the items-TABLE
        // change, so model and DB stay in lockstep.
        private readonly LocalItemModel itemModel;

        // The SHARED in-memory facility model (DI singleton — the SAME instance the Facility
        // loader/mutations maintain). cheat/item READS its placed-storage capacity for the
        // localbackend storage-capacity gate (LocalStorageGuard) on a positive Goods grant — the
        // localbackend mirror of go's pre-tx CheckStorageCapacity (cheat/item routes through the same
        // ValidateOptionalDiff gate online). It is ALSO mutated (AddBought) when cheat/item grants
        // a facility-type item — the post-commit mirror of the facilities-table row the L1 router
        // inserted, so model == DB (the Facility backend is the loader, but a cheat grant is a
        // cross-domain write into the facility table exactly like Facility.Buy, so the cheat
        // backend mirrors it here under the SAME minted id the DB used).
        private readonly LocalFacilityModel facilityModel;

        // The SHARED in-memory crew model (DI singleton — the SAME instance LocalCrewBackend
        // loads). Mutated (a plain crew_no entry) when cheat/item grants a crew-type item — the
        // post-commit mirror of the crews-table row the L1 router inserted, so model == DB. Crew
        // is plain (no Secure*), so the mirror is a simple add. There is no ICrewBackend, so this
        // cross-domain crew write lives in the granting backend (the LocalItemModel/Buy precedent).
        private readonly LocalCrewModel crewModel;

        // The items DB layer — the cheat grant/consume tx is owned here (the backend itself owns
        // no SQL / no conn).
        private readonly ILocalItemDatabase itemDb;

        // The mail DB layer — the cheat-mail insert tx is owned here.
        private readonly ILocalMailDatabase mailDb;

        // The SINGLE LocalMailBackend (loader + mutation authority). cheat/mail and
        // cheat/pendingMail insert a row via mailDb, then call mailBackend.LoadAndPublishAsync()
        // to re-read the mails table, rebuild its in-memory model, and republish MailStatus so
        // MailStore surfaces the cheated mail through its unchanged subscription. Injecting the
        // concrete (not IMailBackend) is correct: LoadAndPublishAsync is the ILocalStatusLoader
        // load half, and the resolver-injected mutation IMailBackend is the same instance.
        private readonly LocalMailBackend mailBackend;

        // Serializes the WHOLE of every cheat mutation (validate -> tx -> mutate -> publish) on
        // this instance — mirrors LocalFacilityBackend/LocalMailBackend.mutationLock. The item
        // cheats share the items model with the Facility/Mail backends, but those each hold
        // their OWN lock, so this lock guards only cheat-vs-cheat overlap (a rapid double cheat).
        // It is held across the tx await and the post-commit mutate+publish.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // 단일 LocalTrackBackend — 두 용도: (1) cheat item 양수 지급의 GetItem 적립
        // (GO_RULE 훅 규칙의 localbackend 미러; 음수 소비는 적립 없음 — fs1 에 SpendItem
        // 타입이 없다), (2) cheat goto 위임 (track 모델/DB 의 권위는 track backend —
        // cheat mail 이 LocalMailBackend 로 위임하는 것과 같은 구도).
        private readonly LocalTrackBackend trackBackend;

        // 단일 LocalFacilityBackend (Facility 로더/뮤테이션 권위) — cheat storageLevel 을
        // 여기에 위임한다 (Facility 모델/DB 의 권위는 facility backend — cheat goto 가
        // LocalTrackBackend 로, cheat mail 이 LocalMailBackend 로 위임하는 것과 같은 구도).
        private readonly LocalFacilityBackend facilityBackend;

        // The localbackend witem mirror — the shared item-economy math/model-op layer (the same DI
        // singleton Mail/Track/Cargo/Trade inject). The cheat item paths delegate their cost /
        // storage / grant / unique-consume math to it (against the same Secure* LocalItemModel)
        // rather than re-deriving the arithmetic inline.
        private readonly LocalItemWorld itemWorld;

        public LocalCheatBackend(
            LocalBackend backend, NetworkEventBus eventBus, ICmsProvider cms,
            LocalItemModel itemModel, LocalFacilityModel facilityModel,
            LocalCrewModel crewModel,
            ILocalItemDatabase itemDb, ILocalMailDatabase mailDb,
            LocalMailBackend mailBackend, LocalTrackBackend trackBackend,
            LocalFacilityBackend facilityBackend, LocalItemWorld itemWorld)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.facilityModel = facilityModel;
            this.crewModel = crewModel;
            this.itemDb = itemDb;
            this.mailDb = mailDb;
            this.mailBackend = mailBackend;
            this.trackBackend = trackBackend;
            this.facilityBackend = facilityBackend;
            this.itemWorld = itemWorld;
        }

        // SERVER-PARITY: go/lobbyd/route/cheat/cheat.go#handleItem — change both sides
        // CheatItemAsync — the localbackend mirror of go cheat.go handleItem + makeStackItemDiff:
        // grant (amount > 0) or consume (amount < 0) a STACKABLE item. Validation mirrors go:
        //   - amount == 0 -> InvalidParam ("amount is 0");
        //   - item_no absent from CMS -> ItemNotFound;
        //   - unique-type item -> InvalidParamIgnored ("not stackable");
        //   - consume more than owned -> InsufficientItem.
        // On success the DB grants/consumes the one stack row in a tx and returns its post-state;
        // the model is mirrored, the backup refreshed, and BOTH the CheatItem ACK and an
        // ItemStatusEvent (the localbackend bridge) are published. `lv` mirrors the go packet but the
        // localbackend stack grant carries no per-row lv distinction (stack items fold by item_no),
        // so it is accepted for signature parity and not persisted beyond the row's lv.
        public async UniTask<NetworkResponse<CheatItem>> CheatItemAsync(
            ItemNo no, long amount, int lv = 0,
            Action<CheatItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsContextFresh())
                {
                    return RejectItem(EErrorCode.InvalidState, onError);
                }

                // amount == 0 -> InvalidParam (go makeStackItemDiff's first guard).
                if (amount == 0)
                {
                    return RejectItem(EErrorCode.InvalidParam, onError);
                }

                int itemNo = (int)no;
                CmsItemRow ir = cms.GetItem(itemNo);
                if (ir == null || ir.IsInvalid())
                {
                    return RejectItem(EErrorCode.ItemNotFound, onError);
                }
                // Unique items are not stackable — go rejects InvalidParamIgnored. cheat/item is
                // the stack path; unique grants go through CheatNewUniqueItemAsync.
                if (ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    return RejectItem(EErrorCode.InvalidParamIgnored, onError);
                }

                // Facility/crew-type cheat grant (the localbackend mirror of the go cheat pipeline
                // routing facility/crew through saveInventoryBatch). These are NOT stack items —
                // they land in the facilities / crews tables, not items — so they take a dedicated
                // grant path (the L1 router) rather than the stack path below. A NEGATIVE amount is
                // rejected with FacilityCrewDecUnsupported (DD3): facility/crew removal is not a
                // grant-unification feature (facilities are removed via facility_id-keyed keep/
                // demolish; crew has no removal). Validated HERE, before the first await, against
                // the CMS type (the in-memory cheat-defense gate: a Dec never reaches the DB).
                if (ItemTypeEx.IsFacilityType(ir.ItemType) || ItemTypeEx.IsCrewType(ir.ItemType))
                {
                    if (amount < 0)
                    {
                        return RejectItem(EErrorCode.FacilityCrewDecUnsupported, onError);
                    }
                    return await GrantFacilityCrewCheatAsync(itemNo, amount, onSuccess, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // Consume guard: validate sufficiency against the in-memory Secure* model (never
                // the display-cache ItemStore), mirroring go ig.CanDecAmount -> InsufficientItem.
                // itemWorld.CheckCost wraps the model's HasStack (the shared witem affordability).
                if (amount < 0 && !itemWorld.CheckCost(itemNo, -amount))
                {
                    return RejectItem(EErrorCode.InsufficientItem, onError);
                }

                // Storage-capacity gate (go's pre-tx CheckStorageCapacity — cheat/item routes
                // through ValidateOptionalDiff online): a POSITIVE Goods grant must fit the placed
                // storage's capacity. A consume (amount < 0) nets <= 0 and is grandfathered, so
                // only the grant path is gated. Validated against the in-memory Secure* models
                // (items-Goods used + placed-storage capacity), never a DB read or the Store.
                if (amount > 0)
                {
                    var goodsCheck = new Dictionary<int, long> { { itemNo, amount } };
                    if (!itemWorld.CheckStorageCapacity(goodsCheck, facilityModel))
                    {
                        return RejectItem(EErrorCode.StorageCapacityExceeded, onError);
                    }
                }

                // GetItem 적립 (양수 지급만 — GO_RULE 훅 규칙의 localbackend 미러). 적립 변경분을
                // cheat tx 에 same-tx 로 끼워 넣는다 (R2 localbackend).
                TrackUpsertData trackUpsert = null;
                TrackAccumulationResult trackResult = null;
                if (amount > 0)
                {
                    var grants = new Dictionary<int, long> { { itemNo, amount } };
                    trackUpsert = trackBackend.PrepareGetItemAccumulation(grants, out trackResult);
                }

                // Part D — users.level write-only shadow: detect a level change from an Exp
                // grant/consume PRE-tx, against the Secure* item model (BEFORE ApplyGrantedRows
                // mirrors this grant), then thread the new level into the DB tx below. Only the Exp
                // item moves the user level; any other item_no leaves newUserLevel null (no-op).
                int? newUserLevel = null;
                if (itemNo == CmsEx.ExpItemNo)
                {
                    (int lvl, bool changed) = LocalUserLevel.DeltaFromGrant(itemModel, amount);
                    if (changed)
                    {
                        newUserLevel = lvl;
                    }
                }

                // Persist (the first await): grant/consume the one stack row in a DB tx and read
                // back its post-state.
                ItemRow post;
                try
                {
                    post = await itemDb.CheatStackAsync(
                        userId, itemNo, amount, cms, trackUpsert, newUserLevel);
                }
                catch
                {
                    return RejectItem(EErrorCode.InvalidState, onError);
                }

                // After commit: mirror the post-state into the shared items model (upsert by id),
                // refresh the write-driven backup, then publish the CheatItem ACK + the
                // ItemStatusEvent (the localbackend ItemStore bridge). itemWorld.ApplyGrantedRows is the
                // shared cost-0 grant mirror (ApplyGrant -> ToDto); a null post yields an empty list
                // exactly as the inline guard did.
                List<Item> itemStatus = itemWorld.ApplyGrantedRows(
                    post != null ? new List<ItemRow>(1) { post } : null);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new CheatItem { ItemStatus = itemStatus };
                if (itemStatus.Count > 0)
                {
                    eventBus.Publish(new ItemStatusEvent(itemStatus));
                }
                // GetItem 적립 반영: track 모델 미러 + TrackStatus publish (커밋 후).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(ack);
                return new NetworkResponse<CheatItem> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Grants a facility/crew-type cheat item through the L1 ItemType router and publishes the
        // facility/crew L2C events — the localbackend mirror of the go cheat pipeline persisting
        // facility/crew via saveInventoryBatch then the response carrying FFacility/FCrew. Called
        // from CheatItemAsync (the mutationLock is already held; the freshness + non-negative
        // guards already ran). The flow mirrors the cheat stack path:
        //   - Persist (first await): GrantItemsAsync routes the grant via GrantAttachments with a
        //     GrantSideEffects sink — facility-type → `amount` facilities rows (minted ids), crew-
        //     type → an idempotent crew_no upsert — in its own tx. The over-cap drop (facility
        //     per-type MaxAmount) is handled inside the router, so a dropped grant simply yields an
        //     empty sink (nothing published — the ACK is still success, matching the items-path
        //     drop semantics).
        //   - Post-commit: mirror each minted facility into the facility model (AddBought, the
        //     SAME minted id → model == DB) and each newly-granted crew_no into the crew model
        //     (AddGranted), refresh the backup, then publish ONE L2C.FacilityBuy per facility +
        //     ONE L2C.CrewHire per crew (the DD1 fan-out — FacilityStore.HandleFacilityBuy /
        //     CrewStore.HandleCrewHire upsert each). These are the localbackend bridge the online
        //     NetworkClientBase synthesizes from the response's Facility/Crew fields; in localbackend we
        //     publish them directly so FacilityStore/CrewStore update in-session.
        // GetItem track accumulation is intentionally NOT run for a facility/crew cheat grant
        // (the existing cheat stack path accumulates Goods; a facility/crew item is not a Goods
        // stack and the cheat-facility/crew GetItem hook is out of this task's scope — DD3 covers
        // only the Dec reject). The CheatItem ACK carries an empty ItemStatus (no items-table row
        // was created — the whole point of the router).
        private async UniTask<NetworkResponse<CheatItem>> GrantFacilityCrewCheatAsync(
            int itemNo, long amount,
            Action<CheatItem> onSuccess, Action<Proto> onError)
        {
            long userId = backend.ActiveSaveId.Value.Value;

            var grants = new Dictionary<int, long> { { itemNo, amount } };
            var sink = new GrantSideEffects();
            try
            {
                await itemDb.GrantItemsAsync(userId, grants, cms, sink);
            }
            catch
            {
                return RejectItem(EErrorCode.InvalidState, onError);
            }

            // After commit: mirror the routed facility/crew grants into their shared models under
            // the SAME ids/nos the DB used (model == DB), then publish the per-entity events. The
            // mirror+publish lives in the shared LocalGrantSideEffectPublisher (cheat and mail share
            // it verbatim — see that class).
            LocalGrantSideEffectPublisher.ApplyAndPublish(sink, facilityModel, crewModel, eventBus);
            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            // The cheat ACK carries an empty ItemStatus — a facility/crew grant created NO items
            // row, so there is no item post-state to surface (FacilityStore/CrewStore are driven
            // by the FacilityBuy/CrewHire events published above instead).
            var ack = new CheatItem { ItemStatus = new List<Item>() };
            onSuccess?.Invoke(ack);
            return new NetworkResponse<CheatItem> { IsSuccess = true, Data = ack };
        }

        // SERVER-PARITY: go/lobbyd/route/cheat/cheat.go#handleNewUniqueItem — change both sides
        // CheatNewUniqueItemAsync — the localbackend mirror of go cheat.go handleNewUniqueItem:
        // create ONE unique item instance. Validation mirrors go:
        //   - item_no absent from CMS -> ItemNotFound;
        //   - not a unique-type item -> InvalidParamIgnored ("not unique item").
        // (go additionally gates IsSimpleUniqueItemOpt, but that classifier is not ported to the
        // client CMS — the localbackend creates a simple unique instance for any unique-type
        // item, the casual-cheat scope.) On success the DB inserts one unique row (amount 1, its
        // own minted item_id) and returns its post-state; the model is mirrored and BOTH the
        // CheatNewUniqueItem ACK and an ItemStatusEvent are published.
        public async UniTask<NetworkResponse<CheatNewUniqueItem>> CheatNewUniqueItemAsync(
            ItemNo no,
            Action<CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsContextFresh())
                {
                    return RejectNewUnique(EErrorCode.InvalidState, onError);
                }

                int itemNo = (int)no;
                CmsItemRow ir = cms.GetItem(itemNo);
                if (ir == null || ir.IsInvalid())
                {
                    return RejectNewUnique(EErrorCode.ItemNotFound, onError);
                }
                if (!ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    return RejectNewUnique(EErrorCode.InvalidParamIgnored, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // Persist (the first await): one unique-grant of amount 1 routes through the
                // items DB's unique branch (one row, freshly-minted item_id). The grant dict
                // carries the single unique item_no with amount 1.
                List<ItemRow> granted;
                try
                {
                    granted = await GrantOneAsync(userId, itemNo, 1);
                }
                catch
                {
                    return RejectNewUnique(EErrorCode.InvalidState, onError);
                }

                // After commit: mirror each granted unique row into the model, refresh the
                // backup, publish the ACK + ItemStatusEvent. itemWorld.ApplyGrantedRows is the
                // shared cost-0 grant mirror (ApplyGrant -> ToDto per row).
                List<Item> itemStatus = itemWorld.ApplyGrantedRows(granted);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new CheatNewUniqueItem { ItemStatus = itemStatus };
                if (itemStatus.Count > 0)
                {
                    eventBus.Publish(new ItemStatusEvent(itemStatus));
                }
                onSuccess?.Invoke(ack);
                return new NetworkResponse<CheatNewUniqueItem> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // CheatDelUniqueItemAsync — the localbackend mirror of go cheat.go handleDelUniqueItem: delete
        // ONE unique item instance by its item_id (the inverse of CheatNewUniqueItemAsync). Validation
        // mirrors go:
        //   - the item_id is absent from the inventory -> ItemNotFound (go's
        //     `myInven.MapByItemId[packet.Id] == nil`);
        //   - the row exists but is a STACK (non-unique) item -> InvalidParamIgnored ("not unique
        //     item", go's `item.ToUniqueItem() == nil`).
        // (go additionally re-validates the consume diff; in localbackend the delete is unconditional once
        // the row is confirmed to exist and be unique, the casual-cheat scope.) Validated against
        // the in-memory Secure* model (never the display-cache ItemStore), so a delete of an id the
        // model doesn't hold rejects before any DB write. On success the DB DELETEs the one items
        // row in a tx, the model drops the entry, the backup is refreshed, and BOTH the
        // CheatDelUniqueItem ACK and an ItemStatusEvent (the localbackend bridge) carry the removed item's
        // POST-STATE — amount 0, the go DiffToProtoStatus of a consumed unique — so ItemStore drops
        // it (UpsertItems removes an entry whose post-state amount is <= 0).
        public async UniTask<NetworkResponse<CheatDelUniqueItem>> CheatDelUniqueItemAsync(
            ItemId id,
            Action<CheatDelUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsContextFresh())
                {
                    return RejectDelUnique(EErrorCode.InvalidState, onError);
                }

                long itemId = (long)(ulong)id;

                // The instance must exist in the inventory model (go: MapByItemId miss -> ItemNotFound).
                ItemModelEntry entry = itemModel.FindById(itemId);
                if (entry == null)
                {
                    return RejectDelUnique(EErrorCode.ItemNotFound, onError);
                }

                // It must be a UNIQUE-type item — cheat/delUniqueItem is the unique path (go:
                // ToUniqueItem == nil -> InvalidParamIgnored "not unique item"). A stack row is
                // deleted via the stack consume cheat, not here.
                CmsItemRow ir = cms.GetItem(entry.No);
                if (ir == null || !ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    return RejectDelUnique(EErrorCode.InvalidParamIgnored, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // Persist (the first await): DELETE the one items row in a DB tx.
                try
                {
                    await itemDb.CheatDelUniqueAsync(userId, itemId);
                }
                catch
                {
                    return RejectDelUnique(EErrorCode.InvalidState, onError);
                }

                // After commit: drop the entry from the shared items model (model == DB), refresh
                // the write-driven backup, then publish the ACK + the ItemStatusEvent. Both carry the
                // removed item's post-state with amount 0 (the go DiffToProtoStatus of a consumed
                // unique) so ItemStore removes the cache entry by id. itemWorld.ConsumeUniqueItemToDiff
                // is the shared mirror (RemoveById -> amount-0 post-state Item); the pre-validation
                // above (FindById exists-check + unique-type check) precludes its null return, so the
                // built Item is always present here.
                Item post = itemWorld.ConsumeUniqueItemToDiff(itemId);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var itemStatus = new List<Item>(1) { post };

                var ack = new CheatDelUniqueItem { ItemStatus = itemStatus };
                eventBus.Publish(new ItemStatusEvent(itemStatus));
                onSuccess?.Invoke(ack);
                return new NetworkResponse<CheatDelUniqueItem> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/cheat/mail.go#handleMail — change both sides
        // CheatMailAsync — the localbackend mirror of go cheat/mail handleMail: insert a REAL mail row
        // (state Unread) into the mails table with the cheat's title/body/attachment + the
        // ExpirationSec expiry rule, then surface it to MailStore via the mail loader's
        // LoadAndPublishAsync() (republishes MailStatus — MailStore does not subscribe to
        // CheatMail). Validation mirrors go: cms_id absent from CMS -> InvalidParam. The inserted
        // attachment is MATERIALIZED into the row (the localbackend mail load has no CMS-attachment
        // fallback), so the reward is non-empty after reload.
        public UniTask<NetworkResponse<CheatMail>> CheatMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
        {
            return InsertCheatMailAsync(cmsId, title, body, attachment, expirationSec,
                onSuccess, onError);
        }

        // CheatPendingMailAsync — the localbackend mirror of go cheat/pendingMail handlePendingMail.
        // Online a pending row lands in mail_pendings and resolves into a real mail on the next
        // status load. In localbackend there is no separate pending pipeline AND no CMS-attachment
        // fallback on load, so the localbackend-faithful behavior (and the only way to guarantee the
        // reward is NON-EMPTY after the player next loads) is to MATERIALIZE the pending as a
        // real mail row at insert time, exactly like cheat/mail does (mirroring the New-Game seed
        // path that also materializes the CMS attachment into the row). The "resolves on the next
        // load" contract is then satisfied by the same LoadAndPublishAsync() republish, and the
        // reward survives reload because it is a persisted row — never a silently-empty pending.
        public UniTask<NetworkResponse<CheatMail>> CheatPendingMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess = null,
            Action<Proto> onError = null)
        {
            return InsertCheatMailAsync(cmsId, title, body, attachment, expirationSec,
                onSuccess, onError);
        }

        // Shared insert+surface path for cheat/mail and cheat/pendingMail (both materialize a
        // real mail row in localbackend — see CheatPendingMailAsync). Validates the cms_id against CMS,
        // computes the expiry per the ExpirationSec rule, inserts the row in a tx, refreshes the
        // backup, then republishes MailStatus via the mail loader so MailStore surfaces it.
        private async UniTask<NetworkResponse<CheatMail>> InsertCheatMailAsync(
            MailNo cmsId, string title, string body, string attachment, int expirationSec,
            Action<CheatMail> onSuccess, Action<Proto> onError)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsContextFresh())
                {
                    return RejectMail(EErrorCode.InvalidState, onError);
                }

                // cms_id must exist in CMS (go: "mail CmsId %d not found in CMS").
                if (cms.GetMail((int)cmsId) == null)
                {
                    return RejectMail(EErrorCode.InvalidParam, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // ExpirationSec expiry rule (go handleMail):
                //   -1 -> set_expiry_on_attachment mode (no initial expiry; expire_unix_sec = 0,
                //         set_expiry_on_attachment = 1; the expiry starts when the reward is
                //         received, handled by the localbackend ReceiveAsync's ComputeExpiry);
                //    0 -> no expiry (expire_unix_sec = 0, set_expiry_on_attachment = 0);
                //   >0 -> explicit expiry now + N seconds (the *_unix_sec columns store unix seconds).
                bool setExpiryOnAttachment = expirationSec == -1;
                long expireUnixSec = 0;
                if (expirationSec > 0)
                {
                    expireUnixSec = NowSec() + expirationSec;
                }

                // Persist (the first await): insert the materialized mail row and read it back as
                // the inserted MailRow (for the CheatMail ACK + a non-empty attachment proof).
                MailRow inserted;
                try
                {
                    inserted = await mailDb.InsertCheatMailAsync(
                        userId, (int)cmsId, title, body, attachment,
                        setExpiryOnAttachment, expireUnixSec);
                }
                catch
                {
                    return RejectMail(EErrorCode.InvalidState, onError);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Surface to MailStore: re-run the mail loader so it re-reads the mails table,
                // rebuilds its in-memory model, and republishes MailStatus (the unchanged
                // MailStore subscription ingests it). Do NOT fabricate a CheatMail/pushd event.
                await mailBackend.LoadAndPublishAsync();

                var ack = new CheatMail { Mail = BuildMailDto(inserted) };
                onSuccess?.Invoke(ack);
                return new NetworkResponse<CheatMail> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // cheat goto — 검증/영속화/publish 전부 track 권위(LocalTrackBackend)에 위임.
        public UniTask<NetworkResponse<CheatMainQuestGoTo>> CheatMainQuestGoToAsync(
            MainQuestNo mainQuestNo,
            Action<CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null)
            => trackBackend.GoToMainQuestAsync(mainQuestNo, onSuccess, onError);

        // cheat storageLevel — 검증/영속화/publish 전부 facility 권위
        // (LocalFacilityBackend)에 위임 (cheat goto 가 track 권위로 위임하는 것과 같은 구도;
        // facility 모델/DB 는 facility backend 가 소유).
        public UniTask<NetworkResponse<CheatStorageLevel>> CheatStorageLevelAsync(
            int level,
            Action<CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null)
            => facilityBackend.CheatStorageLevelAsync(level, onSuccess, onError);

        // cheat facilityProducingStart — 검증/영속화/publish 전부 facility 권위
        // (LocalFacilityBackend)에 위임 (cheat storageLevel 과 같은 구도; facility 모델/DB 는
        // facility backend 가 소유).
        public UniTask<NetworkResponse<CheatFacilityProducingStart>> CheatFacilityProducingStartAsync(
            FacilityId facilityId, int elapsedSec,
            Action<CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null)
            => facilityBackend.CheatFacilityProducingStartAsync(
                facilityId, elapsedSec, onSuccess, onError);

        // Grants one item_no of `amount` (unique branch yields `amount` rows; here always the
        // single unique grant). Routes through the items DB's GrantAttachments tx primitive via a
        // one-entry grants dict, returning every affected row's post-state.
        private UniTask<List<ItemRow>> GrantOneAsync(long userId, int itemNo, long amount)
        {
            var grants = new Dictionary<int, long> { { itemNo, amount } };
            return itemDb.GrantItemsAsync(userId, grants, cms);
        }

        // Builds the PLAIN L2C Mail DTO for the just-inserted cheat mail row, resolving sender /
        // title / body fallback from CMS exactly as LocalMailModel.ToStatusDtos does (the CheatMail
        // ACK must match what a server response carries). A null/empty attachment column yields an
        // empty AttachedItems list.
        private Mail BuildMailDto(MailRow row)
        {
            CmsMailRow cmsRow = cms.GetMail(row.CmsId);

            var attached = new List<StackDropItem>();
            if (!string.IsNullOrEmpty(row.Attachment))
            {
                List<AttachmentJson> parsed = null;
                try
                {
                    parsed = Newtonsoft.Json.JsonConvert
                        .DeserializeObject<List<AttachmentJson>>(row.Attachment);
                }
                catch
                {
                    parsed = null;
                }
                if (parsed != null)
                {
                    foreach (AttachmentJson a in parsed)
                    {
                        attached.Add(new StackDropItem
                        {
                            No = (ItemNo)a.No,
                            Amount = (I64Id)a.Amount,
                        });
                    }
                }
            }

            return new Mail
            {
                MailId = (MailId)(ulong)row.MailId,
                CmsId = (MailNo)row.CmsId,
                State = (EMailState)row.State,
                CreatedUnixSec = row.CreatedUnixSec,
                ReadUnixSec = row.ReadUnixSec,
                ExpireUnixSec = row.ExpireUnixSec,
                SetExpiryOnAttachment = row.SetExpiryOnAttachment != 0,
                Title = !string.IsNullOrEmpty(row.Title) ? row.Title : (cmsRow?.Title ?? string.Empty),
                Body = !string.IsNullOrEmpty(row.Body) ? row.Body : (cmsRow?.Body ?? string.Empty),
                BodyFormatValue = row.BodyFormatValue,
                AttachedItems = attached,
                SenderName = cmsRow?.SenderName ?? string.Empty,
                SenderProfile = cmsRow?.SenderProfile ?? string.Empty,
            };
        }

        // Context-fresh guard: cheats require an active save (the encrypted DB open + a loaded
        // save). null = no active save → InvalidState (go's validateCheatInProgress +
        // ValidateStoreComplete equivalent: no localbackend session to cheat against).
        //
        // The shared LocalItemModel must ALSO be loaded for the active save: the item cheats
        // (CheatItem / CheatNewUniqueItem) validate sufficiency and apply grants against that
        // model, but it is a DI singleton that can outlive a save switch — if a cheat fires
        // after the active save changed but BEFORE the Item loader re-populated the model, the
        // model still holds the PREVIOUS save's items, so a cheat would validate / mutate the
        // wrong save's inventory. Gate on the items model's freshness stamp (mirrors how
        // Facility.Buy / Mail.Receive gate on their own model's stamp) so that window rejects
        // InvalidState instead. (The mail cheats re-run the mail loader themselves, so the mail
        // model needs no stamp here.)
        private bool IsContextFresh()
        {
            return backend.ActiveSaveId.HasValue && backend.OpenedSteamId.HasValue
                && itemModel.LoadedForSaveId == backend.ActiveSaveId;
        }

        // The current time in unix SECONDS — the unit the mails *_unix_sec columns use (matching go's
        // timeop.UnixSecNow()). Mirrors LocalMailBackend.NowSec.
        private static long NowSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per
        // L2C payload (NetworkResponse is generic on the payload). LocalReject resolves the
        // code's Handle and publishes the Proto on the bus so ServerErrorService toasts it,
        // matching the online HandleError path (localbackend Handle policy: see LocalReject).
        private NetworkResponse<CheatItem> RejectItem(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatItem>(eventBus, code, onError);
        }

        private NetworkResponse<CheatNewUniqueItem> RejectNewUnique(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatNewUniqueItem>(eventBus, code, onError);
        }

        private NetworkResponse<CheatDelUniqueItem> RejectDelUnique(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatDelUniqueItem>(eventBus, code, onError);
        }

        private NetworkResponse<CheatMail> RejectMail(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatMail>(eventBus, code, onError);
        }
    }
}
#endif
