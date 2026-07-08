#if FS1_INCLUDE_LOCALBACKEND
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
    // SERVER-PARITY: go/lobbyd/route/mail/mail_status.go#handleStatus — change both sides
    // SERVER-PARITY: go/lobbyd/route/mail/mail_read.go#handleRead — change both sides
    // SERVER-PARITY: go/lobbyd/route/mail/mail_receive.go#handleReceive — change both sides
    // SERVER-PARITY: go/lobbyd/route/mail/mail_receive_all.go#handleReceiveAll — change both sides
    // SERVER-PARITY: go/lobbyd/route/mail/mail_delete.go#handleDelete — change both sides
    // Mail domain localbackend (the "API/business" half of the domain's two-class
    // split: LocalMailDatabase = DB queries/writes, this = API processing). This class is the
    // localbackend authority for the Mail domain (LOCALBACKEND.md §4 Layer 3 / the go server's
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
    // NetworkClientBase.DispatchResponseEffects bridge does not run in localbackend, so this backend
    // must publish the matching item event ITSELF for ItemStore to update. The reward (보상 획득)
    // popup opens from that same ItemDiff (RewardPopupClassification) — a delta, not post-state,
    // so it shows the acquired amount rather than the player's total holding.
    public sealed class LocalMailBackend : IMailBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ILocalMailDatabase db;
        private readonly ICmsProvider cms;

        // The SHARED in-memory facility model (DI singleton — the SAME instance the Facility
        // loader/mutations maintain). Receive/ReceiveAll READ its placed-storage capacity for
        // the localbackend storage-capacity gate (LocalStorageGuard), validating a Goods grant
        // against the placed storage BEFORE persisting — the localbackend mirror of go's pre-tx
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

        // The in-memory authoritative mail model (the genv mirror; LOCALBACKEND.md §3/§4) — a
        // SHARED DI singleton, ctor-injected (NOT `new`d here). Behavior is unchanged because
        // there is exactly one LocalMailBackend singleton, and the model is still loaded per-save
        // via LoadFrom + LoadedForSaveId; promoting it to DI lets LocalMailWorld inject the SAME
        // instance so the route and the world's state-flip helpers mutate one model. (Mail wraps
        // state in SecureInt — it gates reward claiming — and attachment amounts in SecureLong,
        // and stamps the loaded save id for the mutation freshness guard.)
        private readonly LocalMailModel model;

        // Serializes the WHOLE of every mutation (validate -> tx -> mutate -> publish) on this
        // instance — mirrors LocalFacilityBackend.mutationLock. Without it, two overlapping
        // calls (a rapid double-click) could both validate pre-mutation against the same model
        // and both commit (double-claiming a reward, or granting items twice). Online the go
        // server serializes per session; in localbackend there is no server, so this lock plays that
        // role. ONE lock shared by all four mutations because they share the same mail + items
        // models. Held across the tx await and the post-commit mutate+publish.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // Track 적립 진입점 (단일 LocalTrackBackend — 로더이자 적립 권위). receive 가 지급한
        // 첨부 아이템의 GetItem 적립을 mail tx 에 끼워 넣고(Prepare), 커밋 후 모델 미러 +
        // TrackStatus publish(ApplyAndPublish) 한다. GO_RULE GetItem 훅 규칙의 localbackend 미러.
        private readonly LocalTrackBackend trackBackend;

        // The localbackend item-economy world (the witem mirror) — the consolidation point for the
        // item-cap / storage-gate / grant-apply / grant-diff logic. Mail's receive grants validate
        // (ValidateOptionalDiff) and apply (ApplyGrantedRows / BuildGrantedItemDiff) through this
        // shared instance against the same Secure* LocalItemModel the rest of the localbackend
        // spends/grants against, rather than re-deriving the arithmetic inline.
        private readonly LocalItemWorld itemWorld;

        // The localbackend mail-domain world (the wmail mirror) — the consolidation point for the
        // mail-DOMAIN helpers (ResolveAttachment/HasAttachment, the attachment fold, ComputeExpiry,
        // NowSec/MailboxCap, and the ApplyRead/ApplyReceive/ApplyDelete model state-flips). The
        // Read/Receive/ReceiveAll/Delete handlers route these mail-domain ops through this shared
        // instance (over the same Secure* LocalMailModel this backend's `model` points at), rather
        // than re-deriving them inline.
        private readonly LocalMailWorld mailWorld;

        public LocalMailBackend(
            LocalBackend backend, NetworkEventBus eventBus, ILocalMailDatabase db,
            ICmsProvider cms, LocalMailModel model,
            LocalFacilityModel facilityModel, LocalCrewModel crewModel,
            LocalTrackBackend trackBackend, LocalItemWorld itemWorld,
            LocalMailWorld mailWorld)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.db = db;
            this.cms = cms;
            this.model = model;
            this.facilityModel = facilityModel;
            this.crewModel = crewModel;
            this.trackBackend = trackBackend;
            this.itemWorld = itemWorld;
            this.mailWorld = mailWorld;
        }

        public int Order => 5;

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
            //
            // Deliberately NOT taken under `mutationLock` (Decision 2): this reload — and
            // RefreshStatusAsync — is only ever invoked from single-threaded main-loop call sites
            // (the login status sweep, the MailStore re-fetch after a mutation ACK, and the
            // cross-domain delivery-mail republish after a committed tx that inserted a mail row —
            // LocalCheatBackend cheat mail, LocalAuctionBackend buy/cancel), and UniTask
            // resumes continuations on the captured main-thread SyncContext, so a LoadFrom can never
            // actually overlap an in-flight mutation's post-commit model apply. `mutationLock` guards
            // the mutation paths against rapid double-action; the load/refresh has no concurrent
            // writer to serialize against. The cross-domain callers may hold THEIR OWN domain
            // mutationLock while awaiting this — safe for the same reason (this method takes no
            // lock, so there is no lock-order edge).
            List<MailRow> rows = await db.GetActiveSaveMailRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());

            var status = new MailStatus
            {
                Mails = model.ToStatusDtos(cms, mailWorld.NowSec()),
            };
            eventBus.Publish<MailStatus>(status);
        }

        // RefreshStatusAsync is the IMailBackend status re-fetch. (online: lobby.ReqMailStatus).
        // The localbackend simply re-runs the load: re-read the mails table -> rebuild the model ->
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
                Mails = model.ToStatusDtos(cms, mailWorld.NowSec()),
            };
            eventBus.Publish<MailStatus>(status);
            onSuccess?.Invoke(status);
            return new NetworkResponse<MailStatus> { IsSuccess = true, Data = status };
        }

        // SERVER-PARITY: go/lobbyd/route/mail/mail_read.go#handleRead — change both sides
        // ReadAsync — the localbackend mirror of go handleRead: flip eligible Unread mails to Read,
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

                long readUnixSec = mailWorld.NowSec();

                // Persist (the first await). An empty eligible set still commits an empty tx
                // for symmetry; the model mutation below is then also empty.
                if (eligible.Count > 0)
                {
                    try
                    {
                        await db.SetMailsReadAsync(userId, eligible, readUnixSec);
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
                            mailWorld.ApplyRead(entry, readUnixSec);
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

        // SERVER-PARITY: go/lobbyd/route/mail/mail_receive.go#handleReceive — change both sides
        // ReceiveAsync — the localbackend mirror of go handleReceive: validate one mail, grant its
        // attachment rewards into the shared items model + items rows IN THE SAME TX as the
        // mail-state flip to RewardReceived, then publish MailReceive (so MailStore re-fetches)
        // AND ItemStatusEvent (the GOTCHA — so ItemStore updates in localbackend). Reject codes mirror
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
                long nowSec = mailWorld.NowSec();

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
                // Expiry: a non-zero ExpireUnixSec in the past rejects (go's
                // ExpireTime.Before(now)). ExpireUnixSec == 0 means no expiry (never expires).
                if (entry.ExpireUnixSec != 0 && entry.ExpireUnixSec < nowSec)
                {
                    return RejectReceive(EErrorCode.MailExpired, onError);
                }
                if (!mailWorld.HasAttachment(entry))
                {
                    return RejectReceive(EErrorCode.MailNoAttachment, onError);
                }

                // Resolve the attachment rewards into per-item_no totals (a mail listing the same
                // item_no twice grants the summed amount once — matches the items-table
                // one-row-per-stack invariant + go's IncItemGroupToDiff accumulation).
                Dictionary<int, long> grants = mailWorld.ResolveAttachment(entry);

                // Pre-tx item-economy gate (go's witem.ValidateOptionalDiff at mail_receive.go:91):
                // reject BEFORE persisting if the grant breaches a CMS MaxAmount cap OR pushes total
                // Goods over the placed storage's capacity. The ORDER is load-bearing — the per-no
                // MaxAmount cap clause runs FIRST (an over-cap grant fails ItemLimitExceeded, NOT
                // StorageCapacityExceeded), then the storage clause — preserving Mail's exact codes
                // and ordering. Nothing is granted and no state changes on reject.
                EErrorCode? gateErr = itemWorld.ValidateOptionalDiff(grants, facilityModel);
                if (gateErr != null)
                {
                    return RejectReceive(gateErr.Value, onError);
                }

                long? expireUnixSec = mailWorld.ComputeExpiry(entry, nowSec);

                // GetItem 적립 (GO_RULE 훅 규칙의 localbackend 미러): 지급될 첨부 아이템으로
                // 적립 변경분을 계산해 mail tx 에 same-tx 로 끼워 넣는다 (R2 localbackend).
                TrackUpsertData trackUpsert =
                    trackBackend.PrepareGetItemAccumulation(grants, out TrackAccumulationResult trackResult);

                // A mail attachment may carry a facility/crew-type item — the L1 ItemType router
                // inside GrantAttachments routes those into the facilities/crews table (NOT items)
                // within the receive tx, recording the minted facility_ids + granted crew_nos here
                // for the post-commit publish (the localbackend FacilityBuy/CrewHire bridge).
                var sink = new GrantSideEffects();

                // Part D — users.level write-only shadow: detect a level change from this mail's Exp
                // attachment PRE-tx (against the Secure* item model via itemWorld, BEFORE
                // ApplyGrantedRows mirrors it), then thread the new level into the receive tx.
                int? newUserLevel = null;
                int expItemNo = CmsEx.ExpItemNo;
                if (expItemNo != 0 && grants.TryGetValue(expItemNo, out long expDelta) && expDelta != 0)
                {
                    (int lvl, bool changed) =
                        LocalUserLevel.DeltaFromGrant(itemWorld.OwnedAmount(expItemNo), expDelta);
                    if (changed)
                    {
                        newUserLevel = lvl;
                    }
                }

                // Persist (the first await): the DB grants the items + flips the mail state in
                // ONE atomic tx and returns the granted items' post-state.
                List<ItemRow> granted;
                try
                {
                    granted = await db.SetMailReceivedAsync(
                        userId, key, expireUnixSec, grants, cms, trackUpsert, sink, newUserLevel);
                }
                catch
                {
                    return RejectReceive(EErrorCode.InvalidState, onError);
                }

                // After commit (main thread via resumed SyncContext): mirror the grant + the
                // mail flip into the models, refresh the backup once, then publish both events.
                itemWorld.ApplyGrantedRows(granted);
                mailWorld.ApplyReceive(entry, expireUnixSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Granted items as a SIGNED DELTA (positive grants) — the shape the online
                // mail_receive.go now sends (ItemDiff). ItemStore applies it additively and the
                // reward popup opens from it; NOT post-state (that would show the total holding).
                List<Item> itemDiff = itemWorld.BuildGrantedItemDiff(granted, grants);

                var receive = new MailReceive { ItemDiff = itemDiff };
                // (a) MailStore ingests the ACK and re-fetches the mail status.
                eventBus.Publish<MailReceive>(receive);
                // (b) ItemStore applies the granted delta — the manual bridge the localbackend path
                // needs (the online NetworkClientBase ItemDiff→ItemDiffEvent does not run in localbackend).
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // (b2) FacilityBuy/CrewHire bridge: a facility/crew attachment landed in the
                // facilities/crews table — mirror it into the facility/crew models + publish one
                // event per entity so FacilityStore/CrewStore update in-session (DD1 fan-out;
                // the localbackend analogue of NetworkClientBase synthesizing them from the response).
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

        // SERVER-PARITY: go/lobbyd/route/mail/mail_receive_all.go#handleReceiveAll — change both sides
        // ReceiveAllAsync — the localbackend mirror of go handleReceiveAll's PER-MAIL transaction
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
        // accumulated in its OWN tx (the R2 localbackend same-tx rule — Prepare before the per-mail tx,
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
                long nowSec = mailWorld.NowSec();

                // Collect eligible mails (model.EnumerateReceivable already filters Unread|Read
                // + has-attachment); additionally skip expired ones (the caller knows `now`).
                List<MailModelEntry> receivable = model.EnumerateReceivable();
                var eligible = new List<MailModelEntry>();
                foreach (MailModelEntry entry in receivable)
                {
                    if (entry.ExpireUnixSec != 0 && entry.ExpireUnixSec < nowSec)
                    {
                        continue;
                    }
                    eligible.Add(entry);
                }

                // Sort eligible by mail_id ascending BEFORE the cap cut, mirroring go
                // route/mail/mail_receive_all.go:91-97 (uint64 mail-id compare). The order is
                // doubly load-bearing: (1) it makes the mailbox-cap selection deterministic and
                // server-identical when eligible exceeds the cap (go's note: without the sort the
                // surviving set differs run-to-run), and (2) it fixes the SEQUENTIAL cumulative-
                // capacity processing order — each grant mutates the shared items model, so a
                // later mail's storage check sees earlier grants (see the header note above).
                // EnumerateReceivable yields model/insertion order, not guaranteed mail_id order.
                // mail_id is minted MAX+1 (always positive), so the ulong compare mirrors go's
                // uint64 exactly.
                eligible.Sort((a, b) => ((ulong)a.MailId).CompareTo((ulong)b.MailId));

                // Cap to mailbox size (bound the batch). MailboxSize is a CMS const; cap defensively.
                int cap = mailWorld.MailboxCap();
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
                    Dictionary<int, long> grants = mailWorld.ResolveAttachment(entry);
                    if (grants.Count == 0)
                    {
                        continue;
                    }

                    // Validate this mail's grant ALONE against the LIVE model (MaxAmount cap +
                    // storage capacity, in that order). On failure: skip this mail, leave it
                    // UNRECEIVED, continue (a single over-capacity mail must not block the batch).
                    if (itemWorld.ValidateOptionalDiff(grants, facilityModel) != null)
                    {
                        continue;
                    }

                    long? expireUnixSec = mailWorld.ComputeExpiry(entry, nowSec);

                    // GetItem 적립 (이 메일분만 — 성공-셋 적립): Prepare 는 현재 모델 스냅샷에서
                    // 델타를 계산하고, 같은 메일 tx 에 same-tx 로 들어간다 (R2 localbackend).
                    TrackUpsertData trackUpsert =
                        trackBackend.PrepareGetItemAccumulation(
                            grants, out TrackAccumulationResult trackResult);

                    // A facility/crew attachment routes into facilities/crews within THIS mail's
                    // tx; its minted ids / granted crew_nos collect in a FRESH per-mail sink (like
                    // the per-mail grant) for the post-commit publish.
                    var sink = new GrantSideEffects();

                    // Part D — users.level write-only shadow: detect a level change from THIS mail's
                    // Exp attachment PRE-tx against the LIVE Secure* item model (cumulative — each
                    // successful mail's ApplyGrantedRows updates the model, so a later mail sees the
                    // raised total). Threaded into this mail's receive tx.
                    int? newUserLevel = null;
                    int expItemNo = CmsEx.ExpItemNo;
                    if (expItemNo != 0 && grants.TryGetValue(expItemNo, out long expDelta) && expDelta != 0)
                    {
                        (int lvl, bool changed) =
                            LocalUserLevel.DeltaFromGrant(itemWorld.OwnedAmount(expItemNo), expDelta);
                        if (changed)
                        {
                            newUserLevel = lvl;
                        }
                    }

                    // Per-mail atomic tx (the single-receive shape): grant items + flip THIS mail
                    // to RewardReceived. A DB throw leaves the mail UNRECEIVED — skip and continue
                    // (the model is untouched for this mail; apply happens only after success).
                    List<ItemRow> granted;
                    try
                    {
                        granted = await db.SetMailReceivedAsync(
                            userId, entry.MailId, expireUnixSec, grants, cms, trackUpsert, sink,
                            newUserLevel);
                    }
                    catch
                    {
                        continue;
                    }

                    // After this mail's commit: mirror the grant + the mail flip into the models
                    // (so the NEXT mail's capacity check sees the goods just granted), and reflect
                    // the track accumulation. Aggregate this mail's granted DELTA into the combined
                    // item diff (sum by item_id).
                    itemWorld.ApplyGrantedRows(granted);
                    mailWorld.ApplyReceive(entry, expireUnixSec);
                    // FacilityBuy/CrewHire bridge for THIS mail's facility/crew attachments —
                    // published per-mail (post its own commit), mirroring the per-mail tx model.
                    LocalGrantSideEffectPublisher.ApplyAndPublish(sink, facilityModel, crewModel, eventBus);
                    trackBackend.ApplyAndPublish(trackResult);
                    anyGranted = true;

                    foreach (Item it in itemWorld.BuildGrantedItemDiff(granted, grants))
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

        // SERVER-PARITY: go/lobbyd/route/mail/mail_delete.go#handleDelete — change both sides
        // DeleteAsync — the localbackend mirror of go handleDelete: validate every mail first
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
                        if (state != EMailState.RewardReceived && mailWorld.HasAttachment(entry))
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
                            mailWorld.ApplyDelete(entry);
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
        // different save). go has no analogue — its genv is always live — but in the localbackend
        // a singleton can outlive a save switch.
        private bool IsModelFresh()
        {
            return model.LoadedForSaveId != null
                && model.LoadedForSaveId == backend.ActiveSaveId;
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per
        // L2C payload (NetworkResponse is generic on the payload). LocalReject resolves the
        // code's Handle and publishes the Proto on the bus so ServerErrorService toasts it,
        // matching the online HandleError path (localbackend Handle policy: see LocalReject).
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
