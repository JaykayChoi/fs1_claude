#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Mail domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalMailDatabase = DB queries/writes, this = API processing). This class is the
    // offline authority for the Mail domain (LOCALBACKEND.md §4 Layer 3 / the go server's
    // route/mail/*.go): it implements BOTH
    //   - ILocalStatusLoader (the LOAD half: assemble the L2C MailStatus from the database +
    //     CMS and publish it) with Order => 4 (the Mail slot, matching
    //     RemotePostLoginGameStateLoader's Item 0 -> Crew 1 -> Facility 2 -> Fleet 3 ->
    //     Mail 4 -> Track 5 order), and
    //   - IMailBackend (the MUTATION half: Read / Receive / ReceiveAll / Delete, faithful
    //     mirrors of go handleRead/handleReceive/handleReceiveAll/handleDelete; plus
    //     RefreshStatusAsync which re-runs the load).
    //
    // SINGLE shared instance (the cheat-defense load-bearing invariant, mirroring Facility/
    // Fleet): the loader role populates the in-memory Secure* model, and the mutation role
    // validates against THAT same model — so both roles MUST run on one object. The DI
    // registration enforces this (one Lifetime.Singleton registered
    // As<ILocalStatusLoader>().AsSelf(), injected into MailBackendResolverForDev as the
    // concrete LocalMailBackend). Two instances would let a mutation validate a model the
    // loader never filled -> every mutation rejects InvalidState.
    //
    // Cross-domain item GRANT (Receive/ReceiveAll grant attachment rewards): there is no
    // IItemBackend, so item-quantity changes go through the SHARED LocalItemModel singleton +
    // the items rows (LOCALBACKEND.md §6). Mail receive returns the granted items as a SIGNED
    // DELTA (ItemDiff) — the same shape as every other grant (Facility.Buy / harvest / quest
    // reward), so it publishes an ItemDiffEvent (additive by id). The GOTCHA: the online
    // NetworkClientBase.DispatchResponseEffects bridge does not run offline, so this backend
    // must publish the matching item event ITSELF for ItemStore to update. The reward (보상 획득)
    // popup opens from that same ItemDiff (RewardPopupClassification) — a delta, not post-state,
    // so it shows the acquired amount rather than the player's total holding.
    public sealed class LocalMailBackend : IMailBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ILocalMailDatabase db;
        private readonly ICmsProvider cms;

        // The SHARED in-memory items model (DI singleton — the SAME instance LocalItemBackend
        // loads, and LocalFacilityBackend.Buy spends against). Receive grants attachment items
        // into THIS model after its tx commits (ApplyGrant), mirroring the items-TABLE grant
        // the DB tx already applied, so model and DB stay in lockstep.
        private readonly LocalItemModel itemModel;

        // The SHARED in-memory facility model (DI singleton — the SAME instance the Facility
        // loader/mutations maintain). Receive/ReceiveAll READ its placed-storage capacity for
        // the offline storage-capacity gate (LocalStorageGuard), validating a Goods grant
        // against the placed storage BEFORE persisting — the offline mirror of go's pre-tx
        // CheckStorageCapacity. It is ALSO mutated (AddBought) when a mail attachment grants a
        // facility-type item — the post-commit mirror of the facilities-table row the L1 router
        // inserted in the receive tx (model == DB), exactly like the cheat facility grant.
        private readonly LocalFacilityModel facilityModel;

        // The SHARED in-memory crew model (DI singleton — the SAME instance LocalCrewBackend
        // loads). Mutated (a plain crew_no entry) when a mail attachment grants a crew-type item
        // — the post-commit mirror of the crews-table row the L1 router inserted in the receive
        // tx (model == DB). There is no ICrewBackend, so this cross-domain crew write lives in
        // the granting backend (the LocalItemModel/Buy precedent).
        private readonly LocalCrewModel crewModel;

        // The items DB layer — threaded into the mail receive tx so the attachment grant runs
        // in the SAME tx as the mail-state flip (LocalMailDatabase.SetMailReceivedAsync calls
        // itemDb.GrantAttachments on its conn). The backend itself owns no SQL / no conn.
        private readonly ILocalItemDatabase itemDb;

        // The in-memory authoritative mail model (the genv mirror; LOCALBACKEND.md §3/§4).
        // Owned and `new`d here, NOT DI-registered: it is per-save state private to this
        // backend, and the backend is the only thing that loads/reads it. (Mail wraps state in
        // SecureInt — it gates reward claiming — and attachment amounts in SecureLong, and
        // stamps the loaded save id for the mutation freshness guard.)
        private readonly LocalMailModel model = new LocalMailModel();

        // Serializes the WHOLE of every mutation (validate -> tx -> mutate -> publish) on this
        // instance — mirrors LocalFacilityBackend.mutationLock. Without it, two overlapping
        // calls (a rapid double-click) could both validate pre-mutation against the same model
        // and both commit (double-claiming a reward, or granting items twice). Online the go
        // server serializes per session; offline there is no server, so this lock plays that
        // role. ONE lock shared by all four mutations because they share the same mail + items
        // models. Held across the tx await and the post-commit mutate+publish.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // Track 적립 진입점 (단일 LocalTrackBackend — 로더이자 적립 권위). receive 가 지급한
        // 첨부 아이템의 GetItem 적립을 mail tx 에 끼워 넣고(Prepare), 커밋 후 모델 미러 +
        // TrackStatus publish(ApplyAndPublish) 한다. GO_RULE GetItem 훅 규칙의 오프라인 미러.
        private readonly LocalTrackBackend trackBackend;

        public LocalMailBackend(
            LocalBackend backend, NetworkEventBus eventBus, ILocalMailDatabase db,
            ICmsProvider cms, LocalItemModel itemModel, LocalFacilityModel facilityModel,
            LocalCrewModel crewModel,
            ILocalItemDatabase itemDb, LocalTrackBackend trackBackend)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.db = db;
            this.cms = cms;
            this.itemModel = itemModel;
            this.facilityModel = facilityModel;
            this.crewModel = crewModel;
            this.itemDb = itemDb;
            this.trackBackend = trackBackend;
        }

        public int Order => 4;

        // The single in-memory model, shared by the load (populates it) and the mutations
        // (validate against + mutate it after their tx commits) on this same backend instance.
        // Exposed internal for the editor test runner to drive the load/mutate sequence.
        internal LocalMailModel Model => model;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), stamping the
            // active save id for the mutation freshness guard, then publish the PLAIN L2C
            // status the model emits (resolving sender/title from CMS). The published
            // MailStatus is identical to a server response, so MailStore is unchanged across
            // modes.
            List<MailRow> rows = await db.GetActiveSaveMailRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());

            var status = new MailStatus
            {
                Mails = model.ToStatusDtos(cms),
            };
            eventBus.Publish<MailStatus>(status);
        }

        // RefreshStatusAsync is the IMailBackend status re-fetch. (online: lobby.ReqMailStatus).
        // Offline it simply re-runs the load: re-read the mails table -> rebuild the model ->
        // publish MailStatus. This is the seam MailStore.Handle{Read,Receive,ReceiveAll,Delete}
        // calls after each mutation ACK (the Store re-fetches the post-mutation snapshot — the
        // exact online flow). Returns a success NetworkResponse carrying the freshly built
        // status so a direct awaiter (rare) also sees it.
        public async UniTask<NetworkResponse<MailStatus>> RefreshStatusAsync(
            Action<MailStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            List<MailRow> rows = await db.GetActiveSaveMailRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());

            var status = new MailStatus
            {
                Mails = model.ToStatusDtos(cms),
            };
            eventBus.Publish<MailStatus>(status);
            onSuccess?.Invoke(status);
            return new NetworkResponse<MailStatus> { IsSuccess = true, Data = status };
        }

        // ReadAsync — the offline mirror of go handleRead: flip eligible Unread mails to Read,
        // idempotently skipping mails already Read/RewardReceived/Deleted or absent (go's
        // silent skip). Batch (List<MailId>), looped in ONE tx. After commit it publishes the
        // MailRead ACK so MailStore re-fetches via RefreshStatusAsync (the online flow). An
        // all-skipped call (nothing eligible) still succeeds and still publishes the ACK so the
        // Store stays consistent (idempotent — the re-fetch is a no-op).
        public async UniTask<NetworkResponse<MailRead>> ReadAsync(
            List<MailId> mailIds,
            Action<MailRead> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return RejectRead(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // Collect the eligible Unread mail ids (validate against the in-memory model,
                // never MailStore). A missing mail or a non-Unread mail is silently skipped
                // (go handleRead's idempotent filter) — Read is never a hard reject.
                var eligible = new List<long>();
                if (mailIds != null)
                {
                    foreach (MailId mid in mailIds)
                    {
                        long key = (long)(ulong)mid;
                        if (model.TryGetEntry(key, out MailModelEntry entry)
                            && (EMailState)(int)entry.State == EMailState.Unread)
                        {
                            eligible.Add(key);
                        }
                    }
                }

                long readUs = NowSec();

                // Persist (the first await). An empty eligible set still commits an empty tx
                // for symmetry; the model mutation below is then also empty.
                if (eligible.Count > 0)
                {
                    try
                    {
                        await db.SetMailsReadAsync(userId, eligible, readUs);
                    }
                    catch
                    {
                        return RejectRead(EErrorCode.InvalidState, onError);
                    }

                    // After commit: mirror the flips into the model (mutate-after-commit), then
                    // refresh the write-driven backup once for the whole tx.
                    foreach (long key in eligible)
                    {
                        if (model.TryGetEntry(key, out MailModelEntry entry))
                        {
                            model.MarkRead(entry, readUs);
                        }
                    }
                    await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                }

                var ack = new MailRead();
                eventBus.Publish<MailRead>(ack);
                onSuccess?.Invoke(ack);
                return new NetworkResponse<MailRead> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // ReceiveAsync — the offline mirror of go handleReceive: validate one mail, grant its
        // attachment rewards into the shared items model + items rows IN THE SAME TX as the
        // mail-state flip to RewardReceived, then publish MailReceive (so MailStore re-fetches)
        // AND ItemStatusEvent (the GOTCHA — so ItemStore updates offline). Reject codes mirror
        // go: not-found/deleted -> MailNotFound; already received -> MailAlreadyReceived;
        // expired -> MailExpired; no attachment -> MailNoAttachment.
        public async UniTask<NetworkResponse<MailReceive>> ReceiveAsync(
            MailId mailId,
            Action<MailReceive> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return RejectReceive(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                long key = (long)(ulong)mailId;
                long nowSec = NowSec();

                // Validate against the in-memory model (never MailStore).
                if (!model.TryGetEntry(key, out MailModelEntry entry))
                {
                    return RejectReceive(EErrorCode.MailNotFound, onError);
                }
                var state = (EMailState)(int)entry.State;
                // go: a Deleted mail reports MailNotFound (not a distinct code).
                if (state == EMailState.Deleted)
                {
                    return RejectReceive(EErrorCode.MailNotFound, onError);
                }
                if (state == EMailState.RewardReceived)
                {
                    return RejectReceive(EErrorCode.MailAlreadyReceived, onError);
                }
                // Expiry: a non-zero ExpireUs in the past rejects (go's
                // ExpireTime.Before(now)). ExpireUs == 0 means no expiry (never expires).
                if (entry.ExpireUs != 0 && entry.ExpireUs < nowSec)
                {
                    return RejectReceive(EErrorCode.MailExpired, onError);
                }
                if (entry.Attachments.Count == 0)
                {
                    return RejectReceive(EErrorCode.MailNoAttachment, onError);
                }

                // Fold the attachment rewards into per-item_no totals (a mail listing the same
                // item_no twice grants the summed amount once — matches the items-table
                // one-row-per-stack invariant + go's IncItemGroupToDiff accumulation).
                Dictionary<int, long> grants = FoldAttachments(entry);

                // Cap/overflow gate (go's pre-tx witem.ValidateDiff at mail_receive.go:91):
                // reject BEFORE persisting if any granted item_no would breach its CMS MaxAmount
                // per go's CanIncItemAmount. Mirrors the server's ItemLimitExceeded reject —
                // nothing is granted and no state changes.
                if (!ValidateGrantWithinCaps(grants, out int _))
                {
                    return RejectReceive(EErrorCode.ItemLimitExceeded, onError);
                }

                // Storage-capacity gate (go's pre-tx CheckStorageCapacity, the storage clause of
                // ValidateOptionalDiff): reject BEFORE persisting if this Goods grant would push
                // total Goods over the placed storage's capacity. Runs after the MaxAmount cap so
                // an over-MaxAmount diff fails with its own code first (go ordering).
                if (!ValidateStorageCapacity(grants))
                {
                    return RejectReceive(EErrorCode.StorageCapacityExceeded, onError);
                }

                long expireUs = ComputeExpiry(entry, nowSec);

                // GetItem 적립 (GO_RULE 훅 규칙의 오프라인 미러): 지급될 첨부 아이템으로
                // 적립 변경분을 계산해 mail tx 에 same-tx 로 끼워 넣는다 (R2 오프라인).
                TrackUpsertData trackUpsert =
                    trackBackend.PrepareGetItemAccumulation(grants, out TrackAccumulationResult trackResult);

                // A mail attachment may carry a facility/crew-type item — the L1 ItemType router
                // inside GrantAttachments routes those into the facilities/crews table (NOT items)
                // within the receive tx, recording the minted facility_ids + granted crew_nos here
                // for the post-commit publish (the offline FacilityBuy/CrewHire bridge).
                var sink = new GrantSideEffects();

                // Persist (the first await): the DB grants the items + flips the mail state in
                // ONE atomic tx and returns the granted items' post-state.
                List<ItemRow> granted;
                try
                {
                    granted = await db.SetMailReceivedAsync(
                        userId, key, expireUs, grants, cms, trackUpsert, sink);
                }
                catch
                {
                    return RejectReceive(EErrorCode.InvalidState, onError);
                }

                // After commit (main thread via resumed SyncContext): mirror the grant + the
                // mail flip into the models, refresh the backup once, then publish both events.
                ApplyGrantToModel(granted);
                model.MarkRewardReceived(entry, expireUs);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Granted items as a SIGNED DELTA (positive grants) — the shape the online
                // mail_receive.go now sends (ItemDiff). ItemStore applies it additively and the
                // reward popup opens from it; NOT post-state (that would show the total holding).
                List<Item> itemDiff = BuildGrantedItemDiff(granted, grants);

                var receive = new MailReceive { ItemDiff = itemDiff };
                // (a) MailStore ingests the ACK and re-fetches the mail status.
                eventBus.Publish<MailReceive>(receive);
                // (b) ItemStore applies the granted delta — the manual bridge the offline path
                // needs (the online NetworkClientBase ItemDiff→ItemDiffEvent does not run offline).
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // (b2) FacilityBuy/CrewHire bridge: a facility/crew attachment landed in the
                // facilities/crews table — mirror it into the facility/crew models + publish one
                // event per entity so FacilityStore/CrewStore update in-session (DD1 fan-out;
                // the offline analogue of NetworkClientBase synthesizing them from the response).
                LocalGrantSideEffectPublisher.ApplyAndPublish(sink, facilityModel, crewModel, eventBus);
                // (c) GetItem 적립 반영: track 모델 미러 + TrackStatus publish (커밋 후).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(receive);
                return new NetworkResponse<MailReceive> { IsSuccess = true, Data = receive };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // ReceiveAllAsync — the offline mirror of go handleReceiveAll's PER-MAIL transaction
        // model (mail_receive_all.go). Each eligible mail (Unread|Read, has attachment, not
        // expired) is received INDEPENDENTLY: build its own fresh per-item_no grant -> validate
        // (MaxAmount cap + storage capacity) against the LIVE in-memory model -> per-mail DB tx
        // (the single-receive shape) -> apply to the models. A mail that fails validation
        // (storage overflow, item limit) OR its DB tx STAYS UNRECEIVED and the loop continues to
        // the next mail — a single over-capacity mail must NOT block the whole batch (this is the
        // whole reason go switched receiveAll from one combined all-or-nothing tx to per-mail).
        //
        // Ordering matters for cumulative capacity: mails are processed sequentially and each
        // applied grant mutates the in-memory items model, so mail N's storage-capacity check
        // sees the Goods already granted by mails 1..N-1. Each grant is folded fresh from its own
        // attachment so a failed mail never poisons a later mail's grant.
        //
        // GetItem accumulation runs over the SUCCESS SET ONLY: each successful mail's grant is
        // accumulated in its OWN tx (the R2 offline same-tx rule — Prepare before the per-mail tx,
        // ApplyAndPublish after its commit), so a skipped mail never feeds track progress. This
        // mirrors go's wtrack.AccumulateGetItems being fed only allItems (the successful mails'
        // granted items). Empty-eligible -> success with empty item status (go's empty path).
        // Capped at the mailbox size to bound the batch.
        public async UniTask<NetworkResponse<MailReceiveAll>> ReceiveAllAsync(
            Action<MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return RejectReceiveAll(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;
                long nowSec = NowSec();

                // Collect eligible mails (model.EnumerateReceivable already filters Unread|Read
                // + has-attachment); additionally skip expired ones (the caller knows `now`).
                List<MailModelEntry> receivable = model.EnumerateReceivable();
                var eligible = new List<MailModelEntry>();
                foreach (MailModelEntry entry in receivable)
                {
                    if (entry.ExpireUs != 0 && entry.ExpireUs < nowSec)
                    {
                        continue;
                    }
                    eligible.Add(entry);
                }

                // Cap to mailbox size (bound the batch). MailboxSize is a CMS const; cap defensively.
                int cap = MailboxCap();
                if (cap > 0 && eligible.Count > cap)
                {
                    eligible = eligible.GetRange(0, cap);
                }

                // Empty-eligible: success with empty item status (no tx, no publish of grants).
                // Still publish the ACK so MailStore re-fetches (idempotent no-op).
                if (eligible.Count == 0)
                {
                    var emptyAck = new MailReceiveAll { ItemDiff = new List<Item>() };
                    eventBus.Publish<MailReceiveAll>(emptyAck);
                    onSuccess?.Invoke(emptyAck);
                    return new NetworkResponse<MailReceiveAll> { IsSuccess = true, Data = emptyAck };
                }

                // Per-mail receive loop. Each iteration is fully independent: a failed mail is
                // skipped (left UNRECEIVED) and does not abort the batch. The SUCCESSFUL mails'
                // granted DELTAS are aggregated by item_id by SUMMING (a stack item granted by
                // two mails shares one id, so its per-mail +N deltas add up — go aggregateItemDiff's
                // sum-by-Id; keep-last would under-report the reward).
                var itemDiffById = new Dictionary<long, Item>();
                var itemDiffOrder = new List<long>();
                bool anyGranted = false;

                foreach (MailModelEntry entry in eligible)
                {
                    // Build a FRESH grant per mail so a failed mail cannot poison later state.
                    Dictionary<int, long> grants = FoldAttachments(entry);
                    if (grants.Count == 0)
                    {
                        continue;
                    }

                    // Validate this mail's grant ALONE against the LIVE model (MaxAmount cap +
                    // storage capacity). On failure: skip this mail, leave it UNRECEIVED, continue.
                    if (!ValidateGrantWithinCaps(grants, out int _))
                    {
                        continue;
                    }
                    if (!ValidateStorageCapacity(grants))
                    {
                        continue;
                    }

                    long expireUs = ComputeExpiry(entry, nowSec);

                    // GetItem 적립 (이 메일분만 — 성공-셋 적립): Prepare 는 현재 모델 스냅샷에서
                    // 델타를 계산하고, 같은 메일 tx 에 same-tx 로 들어간다 (R2 오프라인).
                    TrackUpsertData trackUpsert =
                        trackBackend.PrepareGetItemAccumulation(
                            grants, out TrackAccumulationResult trackResult);

                    // A facility/crew attachment routes into facilities/crews within THIS mail's
                    // tx; its minted ids / granted crew_nos collect in a FRESH per-mail sink (like
                    // the per-mail grant) for the post-commit publish.
                    var sink = new GrantSideEffects();

                    // Per-mail atomic tx (the single-receive shape): grant items + flip THIS mail
                    // to RewardReceived. A DB throw leaves the mail UNRECEIVED — skip and continue
                    // (the model is untouched for this mail; apply happens only after success).
                    List<ItemRow> granted;
                    try
                    {
                        granted = await db.SetMailReceivedAsync(
                            userId, entry.MailId, expireUs, grants, cms, trackUpsert, sink);
                    }
                    catch
                    {
                        continue;
                    }

                    // After this mail's commit: mirror the grant + the mail flip into the models
                    // (so the NEXT mail's capacity check sees the goods just granted), and reflect
                    // the track accumulation. Aggregate this mail's granted DELTA into the combined
                    // item diff (sum by item_id).
                    ApplyGrantToModel(granted);
                    model.MarkRewardReceived(entry, expireUs);
                    // FacilityBuy/CrewHire bridge for THIS mail's facility/crew attachments —
                    // published per-mail (post its own commit), mirroring the per-mail tx model.
                    LocalGrantSideEffectPublisher.ApplyAndPublish(sink, facilityModel, crewModel, eventBus);
                    trackBackend.ApplyAndPublish(trackResult);
                    anyGranted = true;

                    foreach (Item it in BuildGrantedItemDiff(granted, grants))
                    {
                        long id = (long)(ulong)it.Id;
                        if (itemDiffById.TryGetValue(id, out Item existing))
                        {
                            // SUM the deltas for a stack id granted across multiple mails.
                            existing.Amount = (I64Id)((long)existing.Amount + (long)it.Amount);
                        }
                        else
                        {
                            itemDiffOrder.Add(id);
                            itemDiffById[id] = it;
                        }
                    }
                }

                // Refresh the write-driven backup ONCE after the whole batch (every successful
                // mail's tx already committed; one .bak covers them all).
                if (anyGranted)
                {
                    await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                }

                var itemDiff = new List<Item>(itemDiffOrder.Count);
                foreach (long id in itemDiffOrder)
                {
                    itemDiff.Add(itemDiffById[id]);
                }

                var ack = new MailReceiveAll { ItemDiff = itemDiff };
                eventBus.Publish<MailReceiveAll>(ack);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(ack);
                return new NetworkResponse<MailReceiveAll> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // DeleteAsync — the offline mirror of go handleDelete: validate every mail first
        // (fail-fast), then soft-delete the batch in ONE tx. Reject codes mirror go: a missing
        // or already-Deleted mail -> MailNotFound; a non-RewardReceived mail that still carries
        // an attachment -> MailHasAttachment (the user must receive first). No item grant.
        public async UniTask<NetworkResponse<MailDelete>> DeleteAsync(
            List<MailId> mailIds,
            Action<MailDelete> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return RejectDelete(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // Validate ALL before mutating (go's fail-fast loop), collecting the ids.
                var toDelete = new List<long>();
                if (mailIds != null)
                {
                    foreach (MailId mid in mailIds)
                    {
                        long key = (long)(ulong)mid;
                        if (!model.TryGetEntry(key, out MailModelEntry entry))
                        {
                            return RejectDelete(EErrorCode.MailNotFound, onError);
                        }
                        var state = (EMailState)(int)entry.State;
                        if (state == EMailState.Deleted)
                        {
                            return RejectDelete(EErrorCode.MailNotFound, onError);
                        }
                        // Unreceived mail with an attachment cannot be deleted (only
                        // RewardReceived means the attachment is already claimed).
                        if (state != EMailState.RewardReceived && entry.Attachments.Count > 0)
                        {
                            return RejectDelete(EErrorCode.MailHasAttachment, onError);
                        }
                        toDelete.Add(key);
                    }
                }

                if (toDelete.Count > 0)
                {
                    try
                    {
                        await db.SetMailsDeletedAsync(userId, toDelete);
                    }
                    catch
                    {
                        return RejectDelete(EErrorCode.InvalidState, onError);
                    }

                    foreach (long key in toDelete)
                    {
                        if (model.TryGetEntry(key, out MailModelEntry entry))
                        {
                            model.MarkDeleted(entry);
                        }
                    }
                    await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                }

                var ack = new MailDelete();
                eventBus.Publish<MailDelete>(ack);
                onSuccess?.Invoke(ack);
                return new NetworkResponse<MailDelete> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Freshness guard (LOCALBACKEND.md G1): the model must have been loaded for the
        // CURRENTLY active save (null = never loaded; a mismatch = a stale model from a
        // different save). go has no analogue — its genv is always live — but offline a
        // singleton can outlive a save switch.
        private bool IsModelFresh()
        {
            return model.LoadedForSaveId != null
                && model.LoadedForSaveId == backend.ActiveSaveId;
        }

        // Folds one mail's attachments into per-item_no totals (a mail may list the same
        // item_no twice; the items table holds one row per stack item_no, so they must sum).
        private static Dictionary<int, long> FoldAttachments(MailModelEntry entry)
        {
            var grants = new Dictionary<int, long>();
            AccumulateAttachments(entry, grants);
            return grants;
        }

        // Adds one mail's attachments to a running per-item_no grant dict (used by both single
        // receive's fold and receiveAll's combined fold across many mails).
        private static void AccumulateAttachments(
            MailModelEntry entry, Dictionary<int, long> grants)
        {
            foreach (MailAttachmentEntry a in entry.Attachments)
            {
                grants.TryGetValue(a.No, out long running);
                grants[a.No] = running + (long)a.Amount;
            }
        }

        // Validates a combined per-item_no grant against the items model's current ownership —
        // the offline mirror of go's pre-tx witem.ValidateDiff -> OverflowItems -> CodeItemLimit
        // Exceeded (route/mail/mail_receive.go:91 + mail_receive_all.go:101, the cap branch of
        // finalizeItemActionInc -> cms.CanIncItemAmount(totalOwned, amount, GetItemMaxAmount)).
        // Returns true when EVERY granted item_no can be incremented; on the first one that
        // cannot, sets `failItemNo` and returns false so the caller rejects ItemLimitExceeded
        // BEFORE persisting (go validates before the tx).
        //
        // Per-item_no semantics, mirrored from go cms.CanIncItemAmount / GetItemMaxAmount
        // (go/cms/support_item.go) — STRICT cap (the fixed go semantics):
        //   - MaxAmount == 0 means UNLIMITED (go returns math.MaxInt), so the item is uncapped.
        //   - reject when `owned + amount > max` — the boundary `owned + amount == max` PASSES
        //     (it lands exactly at the cap). This is the CORRECTED go behaviour: the old lenient
        //     rule (reject only when `owned > max`) let a MaxAmount=1 item be acquired twice (the
        //     storage AC1 bug); the strict rule rejects the second grant. `owned + amount`
        //     overflowing (candi <= owned) is also a reject (the int64 overflow guard).
        // The owned total comes from the in-memory Secure* model (OwnedAmount), never ItemStore.
        private bool ValidateGrantWithinCaps(Dictionary<int, long> grants, out int failItemNo)
        {
            foreach (KeyValuePair<int, long> g in grants)
            {
                int itemNo = g.Key;
                long amount = g.Value;
                CmsItemRow row = cms.GetItem(itemNo);
                // MaxAmount == 0 (or a missing/uncapped CMS row) is treated as unlimited,
                // matching go GetItemMaxAmount's `row.MaxAmount == 0 -> math.MaxInt`.
                long max = row != null ? row.MaxAmount : 0L;
                if (max == 0L)
                {
                    continue;
                }
                long owned = itemModel.OwnedAmount(itemNo);
                // STRICT go CanIncItemAmount: reject when owned + amount > max, or on overflow.
                if (owned + amount <= owned || owned + amount > max)
                {
                    failItemNo = itemNo;
                    return false;
                }
            }
            failItemNo = 0;
            return true;
        }

        // The offline storage-capacity gate (the go pre-tx CheckStorageCapacity mirror) for a
        // pending Goods grant — returns true when the grant is allowed. Validates the COMBINED
        // per-item_no grant against the in-memory Secure* models (items-Goods used + placed-
        // storage capacity), NEVER a DB read or the Store: net Goods delta <= 0 grandfathers
        // (a user over capacity may still receive non-Goods or balanced grants), and the
        // boundary is inclusive (used+net == capacity passes). Runs AFTER ValidateGrantWithinCaps
        // (the MaxAmount cap) so an over-MaxAmount diff fails with its specific code first,
        // mirroring go's ValidateOptionalDiff ordering (overflow check, then storage gate).
        private bool ValidateStorageCapacity(Dictionary<int, long> grants)
        {
            long net = LocalStorageGuard.NetGoodsDelta(grants, cms);
            long used = LocalStorageGuard.UsedGoods(itemModel, cms);
            long capacity = facilityModel.PlacedStorageCapacity(cms);
            return LocalStorageGuard.Check(used, net, capacity);
        }

        // Mirrors the DB-returned granted post-state into the shared items model (upsert by
        // item_id). The DB is the id authority; the model copies its post-state, so model == DB.
        // Returns the post-state Item DTOs (one per granted row) — retained as a general helper,
        // though mail receive drives the wire/ItemStore from the SIGNED DELTA
        // (BuildGrantedItemDiff), not this post-state list. Callers that only need the model
        // mirror discard the return.
        private List<Item> ApplyGrantToModel(List<ItemRow> granted)
        {
            var itemStatus = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return itemStatus;
            }
            foreach (ItemRow row in granted)
            {
                ItemModelEntry entry = itemModel.ApplyGrant(
                    row.ItemId, row.ItemNo, row.Amount, row.Lv, row.Opt);
                itemStatus.Add(itemModel.ToDto(entry));
            }
            return itemStatus;
        }

        // Builds the granted items as a SIGNED DELTA (positive amounts) — the offline mirror of
        // go witem.ItemDiffToProtoItems, and the payload both the wire ItemDiff and the
        // ItemDiffEvent carry (the 보상 획득 reward popup renders it). The DELTA differs from the
        // granted ROW amount, which is why this is NOT just ApplyGrantToModel's post-state list:
        //   - Stack: GrantAttachments folds a whole item_no grant into ONE row whose Amount is the
        //     POST-STATE (owned + granted), so the delta is grants[item_no] (the acquired amount).
        //   - Unique: one row per unit (row.Amount == 1), each a +1 delta.
        // Facility/crew-type attachments are routed OUT of `granted` (into the facilities/crews
        // tables), so iterating `granted` naturally excludes them — matching the online ItemDiff,
        // which also excludes facility/crew. The Id is the real items-table id, so ItemStore's
        // additive ItemDiff lands on the right stack.
        private List<Item> BuildGrantedItemDiff(List<ItemRow> granted, Dictionary<int, long> grants)
        {
            var diff = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return diff;
            }
            foreach (ItemRow row in granted)
            {
                CmsItemRow ir = cms.GetItem(row.ItemNo);
                long delta;
                if (ir != null && ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    delta = 1L;
                }
                else
                {
                    grants.TryGetValue(row.ItemNo, out delta);
                }
                if (delta <= 0)
                {
                    continue;
                }
                // Reuse the row→Item mapper (wrapper-struct conversions), then override its
                // post-state amount with the acquired delta.
                Item item = ItemRowMapper.Map(row);
                item.Amount = (I64Id)delta;
                diff.Add(item);
            }
            return diff;
        }

        // Mirrors a GrantSideEffects (the facility/crew grants the L1 router routed out of the
        // Computes the set_expiry_on_attachment expiry (the offline mirror of go's
        // expireTime calc): if the mail has the flag AND its CMS row has RetensionSec > 0, the
        // expiry starts NOW (nowSec) + RetensionSec; otherwise 0 (no expiry change). RetensionSec
        // is CMS seconds and the column stores unix seconds, so it is added directly (no *1e6).
        private long ComputeExpiry(MailModelEntry entry, long nowSec)
        {
            if (!entry.SetExpiryOnAttachment)
            {
                return entry.ExpireUs;
            }
            CmsMailRow cmsRow = cms.GetMail((MailNo)entry.CmsId);
            if (cmsRow != null && cmsRow.RetensionSec > 0)
            {
                return nowSec + cmsRow.RetensionSec;
            }
            return entry.ExpireUs;
        }

        // The current time in unix SECONDS — the unit the mails *_us columns + the model
        // timestamps use, matching go (wmail/mail.go stamps mail.X Time.Unix() = unix seconds;
        // proto _us = "unix epoch seconds"). The offline L2C DTO must emit the same unit as go.
        //
        // WALL-CLOCK by design, NOT the server-aligned IGameClock: offline mail (and the dev
        // Cheat backend) stamp expiry from DateTimeOffset.UtcNow because there is no server
        // time offline — wall-clock is the only source. A system-clock rollback defeating
        // mail expiry is an accepted casual-cheat hole within the documented ceiling
        // (STEAM_BUILD_MODE.md), not a defect. (Fleet uses IGameClock for server-aligned
        // fleet MOTION — a different concern from expiry.)
        private static long NowSec()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        // The mailbox capacity cap for receiveAll — bounds the tx size. Mirrors the go server's
        // cms.MailboxSize (= 100, go/cms/const_gen.go); that const is server-only (not in the
        // client-side Cms.Const), so the value is mirrored here as a literal. Offline
        // single-player mailboxes are far below this, so the cap effectively never trims, but
        // it keeps the receiveAll tx bounded for parity with go handleReceiveAll.
        private const int MailboxSizeCap = 100;

        private static int MailboxCap()
        {
            return MailboxSizeCap;
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per
        // L2C payload (NetworkResponse is generic on the payload). LocalReject resolves the
        // code's Handle and publishes the Proto on the bus so ServerErrorService toasts it,
        // matching the online HandleError path (offline Handle policy: see LocalReject).
        private NetworkResponse<MailRead> RejectRead(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<MailRead>(eventBus, code, onError);
        }

        private NetworkResponse<MailReceive> RejectReceive(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<MailReceive>(eventBus, code, onError);
        }

        private NetworkResponse<MailReceiveAll> RejectReceiveAll(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<MailReceiveAll>(eventBus, code, onError);
        }

        private NetworkResponse<MailDelete> RejectDelete(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<MailDelete>(eventBus, code, onError);
        }
    }
}
#endif
