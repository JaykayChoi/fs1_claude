#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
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
    // SERVER-PARITY: go/lobbyd/route/crew/port_status.go#handleCrewPortStatus — change both sides
    // SERVER-PARITY: go/lobbyd/route/crew/hire.go#handleCrewHire — change both sides
    // SERVER-PARITY: go/lobbyd/route/port/port.go#handleStatus — change both sides
    // Port domain localbackend (the API/business half; LocalPortDatabase = DB queries). The
    // localbackend authority for the 여관(inn) crew-hire feature — the go server's route/port +
    // route/crew port handlers. Implements BOTH:
    //   - ILocalStatusLoader (Order 5: port/status load before track at Order 6) — loads the
    //     ports rows into the in-memory LocalPortModel and publishes the (empty) PortStatus.
    //   - IPortBackend (crew/port_status inn refresh + crew/hire) — validates against the
    //     in-memory models (Secure* LocalItemModel for the cost), persists, publishes the L2C
    //     events the Stores already ingest.
    //
    // SINGLE shared instance (the cheat-defense invariant): the loader populates LocalPortModel,
    // the mutations validate against it — both roles on one object (one DI registration As<
    // ILocalStatusLoader>().AsSelf(), injected into PortBackendResolverForDev). The hire cost is
    // validated/spent against the SHARED Secure* LocalItemModel; the granted crew is added to the
    // SHARED LocalCrewModel — the same singletons the Item/Crew loaders fill.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): inn expiry uses WALL-CLOCK seconds, not the go
    // server's IGameClock — an accepted casual-cheat hole (a clock rollback while offline can
    // defeat inn expiry). The independent-RNG inn-gen + wall-clock inn time live on
    // LocalPortModel/LocalPortDatabase (OUT OF SCOPE for the crew/port parity pass).
    // Inn time is WALL-CLOCK seconds (STEAM_BUILD_MODE — offline expiry from wall-clock, an
    // accepted casual-cheat hole). The inn-gen algorithm lives in LocalPortModel and is
    // algorithm-identical to genv createPortInn (not output-identical — independent RNG).
    public sealed class LocalPortBackend : IPortBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly ILocalPortDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;
        private readonly LocalPortModel model;
        private readonly LocalCrewModel crewModel;

        // The SHARED Secure* items model — held ONLY for the freshness guard (LoadedForSaveId). The
        // hire cost affordability check + the spend route through itemWorld (the single door), never a
        // bare LocalItemModel HasStack/SpendStack (RunCargoFallbackGuardTests).
        private readonly LocalItemModel itemModel;

        // The localbackend witem mirror — the hire cost (골드, a Money currency; Crew.csv HireItemNo is
        // 0 or 골드) routes its affordability gate (CheckCost) + the post-commit spend
        // (SpendCurrency — Money-guarded, so a future Goods-material hire cost would throw loudly rather
        // than silently skip the cargo door) through it.
        private readonly LocalItemWorld itemWorld;

        // GetItem 적립 진입점 (단일 LocalTrackBackend) — hire 의 backing crew-type ItemNo GetItem
        // 적립을 같은 hire tx 에 끼워 넣는다 (Facility buy / Mail receive 와 동일 패턴).
        private readonly LocalTrackBackend trackBackend;

        // Serializes the whole hire (validate → tx → mutate → publish) on this instance — the
        // localbackend analog of the go server serializing requests per session. Without it two rapid
        // hires could both validate the cost pre-spend and both commit, overspending.
        private readonly SemaphoreSlim mutationLock = new SemaphoreSlim(1, 1);

        public LocalPortBackend(
            LocalBackend backend, ILocalPortDatabase db, NetworkEventBus eventBus,
            ICmsProvider cms, LocalPortModel model, LocalCrewModel crewModel, LocalItemModel itemModel,
            LocalItemWorld itemWorld, LocalTrackBackend trackBackend)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.model = model;
            this.crewModel = crewModel;
            this.itemModel = itemModel;
            this.itemWorld = itemWorld;
            this.trackBackend = trackBackend;
        }

        // Order 5 — port/status loads immediately before track (renumbered to 6), mirroring the
        // go server registering port.Route before track.Route. (item 0, crew 1, facility 2, fleet 3,
        // mail 4, PORT 5, track 6.)
        public int Order => 6;

        // Exposed so RunBootDiSmoke / tests can assert the loader instance is the mutation authority.
        public LocalPortModel Model => model;

        // port/status load (ILocalStatusLoader): load the ports rows into the model, publish the
        // empty PortStatus (warms server-parity memory; nothing to display).
        public async UniTask LoadAndPublishAsync()
        {
            await LoadModelAsync();
            eventBus.Publish<PortStatus>(new PortStatus());
        }

        // IPortBackend.port/status — on-demand reload + publish (the localbackend RemotePortBackend
        // analog). Returns an empty PortStatus.
        public async UniTask<NetworkResponse<PortStatus>> ReqPortStatusAsync(
            Action<PortStatus> onSuccess = null, Action<Proto> onError = null)
        {
            await LoadModelAsync();
            var status = new PortStatus();
            eventBus.Publish<PortStatus>(status);
            onSuccess?.Invoke(status);
            return new NetworkResponse<PortStatus> { IsSuccess = true, Data = status };
        }

        // SERVER-PARITY: go/lobbyd/route/crew/port_status.go#handleCrewPortStatus — change both sides
        // crew/port_status — (re)generate + return one port's inn snapshot. The ONLY mutating
        // inn path; persists BEFORE returning when the snapshot changed.
        public async UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatusAsync(
            PortNo portNo, Action<CrewPortStatus> onSuccess = null, Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                await EnsureModelLoadedAsync();

                int portNoValue = (int)portNo;

                // Unknown / invalid port (no CMS port or region) — reject InvalidParam (mirror
                // the go server's RefreshInnCrews ok=false guard).
                CmsPortRow portRow = cms.GetPort(portNo);
                if (portRow == null || portRow.RegionNoRow == null)
                {
                    return LocalReject.Create<CrewPortStatus>(eventBus, EErrorCode.InvalidParam, onError);
                }

                // Tutorial: owned crew count == the default crew count (CmsEx.DefaultCrewCount, =
                // a fresh account that has hired no one) → force CrewNoTutorial with inn_updated 0
                // (mirror of the go server len(cms.DefaultCrewNos) gate). The client reads
                // inn_updated_sec==0 as the tutorial signal (hide countdown, skip confirm); 0 reads
                // as expired so it re-fetches.
                if (crewModel.Entries.Count == CmsEx.DefaultCrewCount)
                {
                    LocalPortModel.PortDataEntry tutData = model.ForceTutorialInn(portNoValue, out EPortDirty tutDirty);
                    if (tutDirty != EPortDirty.None)
                    {
                        try
                        {
                            await PersistPortInnAsync(portNoValue, tutData);
                        }
                        catch
                        {
                            return LocalReject.Create<CrewPortStatus>(eventBus, EErrorCode.PortSaveFailed, onError);
                        }
                        tutData = model.Get(portNoValue);
                        await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                    }
                    var tutDto = new CrewPortStatus
                    {
                        PortNo = portNo,
                        CrewUnhired = ToCrewUnhired(tutData),
                        InnUpdatedSec = (I64Id)tutData.InnUpdatedSec,
                    };
                    eventBus.Publish<CrewPortStatus>(tutDto);
                    onSuccess?.Invoke(tutDto);
                    return new NetworkResponse<CrewPortStatus> { IsSuccess = true, Data = tutDto };
                }

                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                IReadOnlyList<int> candidates = RegionCandidateCrewNos(portRow);
                LocalPortModel.PortDataEntry data =
                    model.RefreshInnCrews(portNoValue, nowSec, candidates, IsOwned, out EPortDirty dirty);

                // rdb-sync-before-return: persist the (re)generated snapshot BEFORE responding.
                if (dirty != EPortDirty.None)
                {
                    try
                    {
                        await PersistPortInnAsync(portNoValue, data);
                    }
                    catch
                    {
                        return LocalReject.Create<CrewPortStatus>(eventBus, EErrorCode.PortSaveFailed, onError);
                    }
                    // Re-read post-await (the model is the authority; data still valid).
                    data = model.Get(portNoValue);
                    await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                }

                var dto = new CrewPortStatus
                {
                    PortNo = portNo,
                    CrewUnhired = ToCrewUnhired(data),
                    InnUpdatedSec = (I64Id)data.InnUpdatedSec,
                };
                eventBus.Publish<CrewPortStatus>(dto);
                onSuccess?.Invoke(dto);
                return new NetworkResponse<CrewPortStatus> { IsSuccess = true, Data = dto };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/crew/hire.go#handleCrewHire — change both sides
        // crew/hire — hire one crew from the inn: validate (peek), consume the cost, grant the
        // crew, persist + publish. Mirror of the go crew/hire handler.
        public async UniTask<NetworkResponse<CrewHire>> ReqCrewHireAsync(
            PortNo portNo, CrewNo crewNo, Action<CrewHire> onSuccess = null, Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (the items model is the cheat-relevant one; reject a stale/
                // never-loaded port model too).
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId ||
                    itemModel.LoadedForSaveId == null || itemModel.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.InvalidState, onError);
                }

                int portNoValue = (int)portNo;
                int crewNoValue = (int)crewNo;
                long userId = backend.ActiveSaveId.Value.Value;

                // (2) CMS crew exists.
                CmsCrewRow crewRow = cms.GetCrew(crewNo);
                if (crewRow == null)
                {
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.InvalidParam, onError);
                }

                // The stored ports row — the forced tutorial inn or the normal inn. It is persisted by
                // the client's prior crew/port_status, so a null row means the inn was never opened
                // here: reject as expired. Validated once so the rest of the path uses portData
                // unconditionally (normal-mode validation, the inn_hired_flags write, the response inn).
                LocalPortModel.PortDataEntry portData = model.Get(portNoValue);
                if (portData == null)
                {
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.InnExpired, onError);
                }

                // (3) Tutorial (owned crew count == the default crew count): only CrewNoTutorial is
                // hireable (mirror go server len(cms.DefaultCrewNos)), bypassing the normal inn checks.
                // Normal: validate against the stored inn.
                bool isTutorial = crewModel.Entries.Count == CmsEx.DefaultCrewCount;
                if (isTutorial)
                {
                    if (crewNoValue != CrewNoTutorial.Value)
                    {
                        return LocalReject.Create<CrewHire>(eventBus, EErrorCode.CrewNotInInn, onError);
                    }
                }
                else
                {
                    // Validate against the CURRENT inn snapshot via a PURE peek (no regen).
                    long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    bool valid = model.PeekInnCrews(portNoValue, nowSec, out IReadOnlyList<int> innCrews, out _);
                    if (!valid)
                    {
                        return LocalReject.Create<CrewHire>(eventBus, EErrorCode.InnExpired, onError);
                    }
                    if (!Contains(innCrews, crewNoValue))
                    {
                        return LocalReject.Create<CrewHire>(eventBus, EErrorCode.CrewNotInInn, onError);
                    }
                    // Already CONSUMED by a failed hire → left the inn, not hireable until reset.
                    if (portData.IsCrewConsumed(crewNoValue))
                    {
                        return LocalReject.Create<CrewHire>(eventBus, EErrorCode.CrewNotInInn, onError);
                    }
                }

                // (4) Already owned → not hireable (common to both modes).
                if (crewModel.TryGetEntry(crewNoValue, out _))
                {
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.CrewNotInInn, onError);
                }

                // Placeholder: hire always succeeds today. The failure branch below is
                // scaffolding for the pending 친밀도-based hire-probability feature (TODO
                // LocalPortDatabase.cs:145) and is not reachable yet.
                // TODO hire: 친밀도에 따른 고용 확률 구현 — 지금은 항상 성공.
                bool hireSucceeded = true;
                if (!hireSucceeded)
                {
                    // 실패: 비용 미소모, crew 미지급. 일반 모드는 슬롯의 hired-flag 비트를 세팅해 해당
                    // 동료를 이 항구 여관에서 떠나게 한다(다른 항구에도 리셋 전까지 미등장). 튜토리얼은 강제
                    // inn(미영속)이라 플래그가 불필요 — portData 도 null 이라 건너뛴다.
                    if (!isTutorial)
                    {
                        // mutate-after-commit: 새 플래그로 먼저 persist 한 뒤 메모리 반영.
                        int slot = portData.CrewSlot(crewNoValue);
                        int newFlags = slot >= 0 ? (portData.HiredFlags | (1 << slot)) : portData.HiredFlags;
                        int f1 = portData.InnCrews.Count > 0 ? portData.InnCrews[0] : 0;
                        int f2 = portData.InnCrews.Count > 1 ? portData.InnCrews[1] : 0;
                        int f3 = portData.InnCrews.Count > 2 ? portData.InnCrews[2] : 0;
                        try
                        {
                            await db.SavePortInnAsync(
                                userId, portNoValue, portData.InnUpdatedSec, f1, f2, f3, newFlags);
                        }
                        catch
                        {
                            return LocalReject.Create<CrewHire>(eventBus, EErrorCode.PortSaveFailed, onError);
                        }
                        portData.HiredFlags = newFlags;
                        await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
                    }
                    // 실패 응답: crew/item_diff 없음, CrewHire 이벤트 미발행(지급 없음 — 온라인과 동일).
                    // 클라는 crew/port_status 재조회로 해당 동료가 사라진 inn 을 받는다.
                    var failHire = new CrewHire { ItemDiff = new List<Item>() };
                    onSuccess?.Invoke(failHire);
                    return new NetworkResponse<CrewHire> { IsSuccess = true, Data = failHire };
                }

                // (5) Validate the hire cost against the Secure* item model via the world affordability
                // read (CheckCost — no bare LocalItemModel probe, per RunCargoFallbackGuardTests). Skip
                // for a free crew. The cost is 골드 (Money), spent post-commit via SpendCurrency.
                int hireItemNo = crewRow.HireItemNo;
                long hireAmount = crewRow.HireItemAmount;
                bool hasCost = hireItemNo != 0 && hireAmount > 0;
                if (hasCost && !itemWorld.CheckCost(hireItemNo, hireAmount))
                {
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.InsufficientItem, onError);
                }

                // (5.5) Build the post-hire ports row to write IN THE SAME tx as the grant (the
                // single-write mirror of wdb.SaveCrewHire — no second DB call). mutate-after-commit:
                // portData stays unmutated until the tx commits.
                int newHiredFlags = portData.FlagsAfterConsume(crewNoValue);
                int c1 = portData.InnCrews.Count > 0 ? portData.InnCrews[0] : 0;
                int c2 = portData.InnCrews.Count > 1 ? portData.InnCrews[1] : 0;
                int c3 = portData.InnCrews.Count > 2 ? portData.InnCrews[2] : 0;

                // (5.6) GetItem accumulation — a hire grants the crew's backing crew-type item
                // (crewRow.ItemNoRow), so accumulate GetItem keyed on that ItemNo (the go server
                // wtrack.AccumulateToDiff mirror; the Facility-buy localbackend pattern). Prepare snapshots
                // the model + builds the track upsert BEFORE the tx; SaveCrewHireAsync threads it into
                // the SAME tx (quest progress commits atomically with the grant); ApplyAndPublish
                // mirrors the model + publishes the TrackDiff after commit. No backing item / no
                // matching quest ⇒ both null (DB upsert + ApplyAndPublish are no-ops). Mirrors the
                // go server GetItem standing rule so a crew-acquisition GetItem quest advances in localbackend too.
                TrackUpsertData trackUpsert = null;
                TrackAccumulationResult trackResult = null;
                CmsItemRow backingItem = crewRow.ItemNoRow;
                if (backingItem != null)
                {
                    trackUpsert = trackBackend.PrepareGetItemAccumulation(
                        new Dictionary<int, long> { { backingItem.No, 1L } }, out trackResult);
                }

                // (6) Persist (the FIRST await): deduct cost + insert crew + GetItem track upsert +
                // delete unhired record + ports inn_hired_flags, ONE tx. On a DB throw, leave the
                // models untouched.
                try
                {
                    await db.SaveCrewHireAsync(userId, hireItemNo, hireAmount, crewNoValue,
                        backingItem != null ? backingItem.No : 0, cms,
                        portNoValue, portData.InnUpdatedSec, c1, c2, c3, newHiredFlags, trackUpsert);
                }
                catch
                {
                    // DB write failure on the hire commit → CrewSaveFailed (mirror go
                    // route/crew/hire.go:156-159 serr.CodeCrewSaveFailed), the domain-specific save
                    // failure rather than the generic InvalidState. LocalReject clamps it to a
                    // recoverable Toast like every other reject.
                    return LocalReject.Create<CrewHire>(eventBus, EErrorCode.CrewSaveFailed, onError);
                }

                // (7) After commit: deduct the cost from the items model via the Money-guarded currency
                // door (SpendCurrency — the negative-delta Item list feeds the ItemDiffEvent bridge), add
                // the granted crew, reflect the now-durable inn flag, and build the post-hire inn for the
                // response (the client overwrites its cache from it). A free crew (hasCost false) yields
                // an empty diff.
                List<Item> itemDiff = hasCost
                    ? itemWorld.SpendCurrency(hireItemNo, hireAmount)
                    : new List<Item>();

                CrewModelEntry granted = crewModel.AddGranted(crewNoValue);

                portData.HiredFlags = newHiredFlags; // mutate-after-commit
                List<CrewUnhired> innCrewsDto = ToCrewUnhired(portData);
                long innUpdatedSec = portData.InnUpdatedSec;

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var hire = new CrewHire
                {
                    ItemDiff = itemDiff,
                    Crew = crewModel.ToDto(granted),
                    PortNo = portNo,
                    InnCrews = innCrewsDto ?? new List<CrewUnhired>(),
                    InnUpdatedSec = (I64Id)innUpdatedSec,
                };
                // CrewStore ingests .Crew (HandleCrewHire upsert-by-No), exactly like the online
                // NetworkClientBase fan-out. ItemStore needs the manual ItemDiffEvent bridge
                // (DispatchResponseEffects does not run in localbackend) to apply the cost deduction.
                eventBus.Publish<CrewHire>(hire);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // GetItem 적립 반영: track model mirror + TrackDiff publish (post-commit). null no-op.
                trackBackend.ApplyAndPublish(trackResult);

                onSuccess?.Invoke(hire);
                return new NetworkResponse<CrewHire> { IsSuccess = true, Data = hire };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Loads the active save's port rows into the model (clear-then-replace, stamped). Public
        // shape mirrors the other loaders.
        private async UniTask LoadModelAsync()
        {
            List<PortRow> rows = await db.GetActiveSavePortRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId);
        }

        // Reload only when the model is stale for the active save (the loader normally already
        // ran at login; this guards the on-demand call paths).
        private async UniTask EnsureModelLoadedAsync()
        {
            if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
            {
                await LoadModelAsync();
            }
        }

        private async UniTask PersistPortInnAsync(int portNo, LocalPortModel.PortDataEntry data)
        {
            int c1 = data.InnCrews.Count > 0 ? data.InnCrews[0] : 0;
            int c2 = data.InnCrews.Count > 1 ? data.InnCrews[1] : 0;
            int c3 = data.InnCrews.Count > 2 ? data.InnCrews[2] : 0;
            await db.SavePortInnAsync(
                backend.ActiveSaveId.Value.Value, portNo, data.InnUpdatedSec, c1, c2, c3, data.HiredFlags);
        }

        private bool IsOwned(int crewNo) => crewModel.TryGetEntry(crewNo, out _);

        private static IReadOnlyList<int> RegionCandidateCrewNos(CmsPortRow portRow)
        {
            List<CmsCrewRow> rows = portRow.RegionNoRow.CrewNoRows;
            if (rows == null || rows.Count == 0)
            {
                return Array.Empty<int>();
            }
            var nos = new List<int>(rows.Count);
            foreach (CmsCrewRow r in rows)
            {
                nos.Add(r.No);
            }
            return nos;
        }

        // Maps the inn to the wire type, HIDING crews the player can no longer hire here until
        // reset: a crew already HIRED (success → owned) and a crew that LEFT after a FAILED hire
        // (its slot's hired-flag bit). Both stay in InnCrews so cross-port dedup keeps them out of
        // OTHER ports until this inn resets. Mirrors the go server toProtoCrewUnhired.
        private List<CrewUnhired> ToCrewUnhired(LocalPortModel.PortDataEntry data)
        {
            var list = new List<CrewUnhired>(data.InnCrews.Count);
            for (int i = 0; i < data.InnCrews.Count; i++)
            {
                int no = data.InnCrews[i];
                if (IsOwned(no))
                {
                    continue;
                }
                if ((data.HiredFlags & (1 << i)) != 0)
                {
                    continue;
                }
                list.Add(new CrewUnhired { CrewNo = (CrewNo)no, Intimacy = 0 });
            }
            return list;
        }

        private static bool Contains(IReadOnlyList<int> crews, int crewNo)
        {
            for (int i = 0; i < crews.Count; i++)
            {
                if (crews[i] == crewNo)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
#endif
