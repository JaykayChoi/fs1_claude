#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using Newtonsoft.Json;
using UnityEngine;

namespace FS1.Backend.Local
{
    // Track 도메인 오프라인 백엔드 — 세 역할을 한 인스턴스가 담당한다:
    //   1. 로그인 status 로더 (ILocalStatusLoader, Order 5) — 서버 RefreshMainQuest 의
    //      미러(스테일 quest no 보정 + R10 advance)까지 로드 시 수행.
    //   2. GetItem 적립 진입점 — Mail receive/receiveAll, Cheat item, Facility buy 가
    //      주입받아 Prepare(같은 tx 기록용 데이터) / ApplyAndPublish(커밋 후 미러) 호출.
    //   3. ITrackBackend mutation 권위 — 메인 퀘스트 보상(RewardMainQuestAsync)과
    //      cheat goto(GoToMainQuestAsync; LocalCheatBackend 가 위임) — 서버
    //      handleMainQuestReward / handleMainQuestGoTo 의 오프라인 미러.
    //
    // 적립 흐름 (R2 오프라인 변형 — same-tx):
    //   1. (tx 전) PrepareGetItemAccumulation: 모델 스냅샷 + CMS 로 적립 변경분 계산
    //      → TrackUpsertData (도메인 DB tx 가 LocalTrackDatabase.UpsertInTransaction 으로
    //      자기 tx 의 마지막에 기록).
    //   2. (커밋 후) ApplyAndPublish: 모델 미러 + TrackStatus publish — TrackStore 는
    //      서버 응답과 동일한 L2C 이벤트로만 갱신된다 (Store 불변 규칙).
    //
    // 보상 self-grant 는 GetItem 적립을 하지 않는다 — 서버와 동일한 의도적 면제
    // (GO_RULE.md GetItem 훅 standing rule 의 면제 조항).
    public sealed class LocalTrackBackend : ITrackBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ILocalTrackDatabase db;
        private readonly ICmsProvider cms;

        // Track 의 in-memory 권위 모델 — 공유 DI 싱글턴 (LocalItemModel 패턴). 로더가
        // 채우고 mutation backend 의 적립이 같은 인스턴스를 읽는다.
        private readonly LocalTrackModel model;

        // 공유 items 모델 — HasItem 보상 검증(실 보유 수량)과 보상 grant 의 캡 검증/
        // 커밋 후 미러가 이 인스턴스를 읽고 쓴다 (Item 로더가 채우는 그 싱글턴).
        private readonly LocalItemModel itemModel;

        // 공유 facility 모델 (DI 싱글턴 — Facility 로더/뮤테이션이 유지하는 그 인스턴스).
        // 보상 grant 의 스토리지 용량 게이트(LocalStorageGuard)가 배치된 스토리지 용량을
        // READ 한다 — 서버의 tx 전 CheckStorageCapacity 미러 (track reward 도
        // ValidateOptionalDiff 게이트를 통과한다). 여기선 읽기 전용.
        private readonly LocalFacilityModel facilityModel;

        // 공유 fleet/crew 모델 (DI 싱글턴 — 각 로더/뮤테이션이 유지하는 그 인스턴스). ArrivePort/
        // HasCargo 는 fleet 모델을, HasItem(crew-type) 은 crew 모델을 READ 전용으로 본다 (CheckCompletion).
        private readonly LocalFleetModel fleetModel;
        private readonly LocalCrewModel crewModel;

        // 보상/goto mutation 직렬화 — validate -> tx -> mutate -> publish 전체를 잠가
        // 동시 호출이 같은 모델을 pre-mutation 상태로 중복 검증하지 못하게 한다
        // (LocalFacilityBackend.mutationLock 패턴).
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalTrackBackend(
            LocalBackend backend, NetworkEventBus eventBus, ILocalTrackDatabase db,
            ICmsProvider cms, LocalTrackModel model, LocalItemModel itemModel,
            LocalFacilityModel facilityModel, LocalFleetModel fleetModel, LocalCrewModel crewModel)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.db = db;
            this.cms = cms;
            this.model = model;
            this.itemModel = itemModel;
            this.facilityModel = facilityModel;
            this.fleetModel = fleetModel;
            this.crewModel = crewModel;
        }

        // Item 0 -> Crew 1 -> Facility 2 -> Fleet 3 -> Mail 4 -> Port 5 -> Track 6
        // (RemotePostLoginGameStateLoader 미러 — crew 는 facility+fleet 앞에 로드되어
        // 각 도메인이 derived assigned_crew_no 를 채우고, port 는 track 바로 앞(서버가
        // port.Route 를 track.Route 앞에 등록한 것과 동일), track 은 마지막에 실행되어
        // store 완료 래치를 담당한다).
        public int Order => 6;

        // 테스트 seam (Editor 러너 전용 — 런타임 코드는 절대 설정하지 말 것): 현재 CMS 에
        // GetItem/UsePlayTrack 행이 없어 실데이터만으로는 적립 경로를 검증할 수 없다 —
        // 러너가 fake CmsMainQuestRow 목록을 주입해 end-to-end(같은 tx 영속화 포함)를
        // 검증한다. null = 실 CMS 사용. Editor 어셈블리에 InternalsVisibleTo 가 없어
        // internal 대신 public (다른 LocalXBackend 의 internal Model 노출과 같은 의도).
        public IReadOnlyList<CmsMainQuestRow> QuestRowsOverride { get; set; }

        private IReadOnlyList<CmsMainQuestRow> GetQuestRows()
        {
            if (QuestRowsOverride != null)
            {
                return QuestRowsOverride;
            }
            return new List<CmsMainQuestRow>(cms.GetAllMainQuestRows());
        }

        // 모델이 활성 세이브로 로드됐는지 (mutation freshness guard — LocalFacilityBackend
        // 의 LoadedForSaveId 게이트 미러). 보상은 itemModel 도 함께 게이트한다 (HasItem
        // 검증/캡 검증/grant 미러가 그 모델을 읽고 쓰므로).
        private bool IsModelFresh()
        {
            return model.LoadedForSaveId != null &&
                model.LoadedForSaveId == backend.ActiveSaveId &&
                itemModel.LoadedForSaveId != null &&
                itemModel.LoadedForSaveId == backend.ActiveSaveId;
        }

        // 퀘스트 부여 시점의 state 규칙 (서버 genv.DeriveMainQuestState 미러):
        // 시작 대화가 없으면(PrevStartDialogueNo==0) 볼 연출이 없으므로 바로 in_progress.
        private static EQuestState DeriveState(CmsMainQuestRow row)
        {
            return row.PrevStartDialogueNo == 0 ? EQuestState.InProgress : EQuestState.Ready;
        }

        private static CmsMainQuestRow FindQuestRow(IReadOnlyList<CmsMainQuestRow> rows, int no)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].No == no)
                {
                    return rows[i];
                }
            }
            return null;
        }

        private static int FirstQuestNo(IReadOnlyList<CmsMainQuestRow> rows)
        {
            int first = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (first == 0 || rows[i].No < first)
                {
                    first = rows[i].No;
                }
            }
            return first;
        }

        // 모델의 유효 현재 퀘스트 no — rowless(0) 면 첫 퀘스트 (서버 MainQuestArr[0]
        // lazy 기본값의 미러).
        private int EffectiveQuestNo(IReadOnlyList<CmsMainQuestRow> rows)
        {
            return model.MainQuestNo > 0 ? model.MainQuestNo : FirstQuestNo(rows);
        }

        // 타입별 보상 완료 판정 (서버 wtrack.IsMainQuestCompleted 미러).
        // null = 완료(보상 가능), 그 외 = reject 코드.
        private EErrorCode? CheckCompletion(CmsMainQuestRow row)
        {
            if (row.UsePlayTrack)
            {
                if (row.TrackingType == ETrackingType.GetItem)
                {
                    // 적립형 + UsePlayTrack: 사전 적립된 play track 값으로 판정.
                    string key = TrackAccumulator.PlayTrackKey(
                        ETrackingType.GetItem, row.ConditionValue1, row.ConditionValue2);
                    return model.PlayTrackValue(key) >= row.QuestCount
                        ? (EErrorCode?)null
                        : EErrorCode.QuestIncomplete;
                }
                // current-state + UsePlayTrack 조합은 미설계 — 항상 미완료 (서버 TODO 미러).
                return EErrorCode.QuestIncomplete;
            }

            switch (row.TrackingType)
            {
                case ETrackingType.GetItem:
                    // 적립형: 누적 카운트로 판정.
                    return model.Count >= row.QuestCount
                        ? (EErrorCode?)null
                        : EErrorCode.QuestIncomplete;

                case ETrackingType.HasItem:
                {
                    // current-state: 보상 시점의 실 보유 수량(공유 모델 — 절대 Store 불가).
                    // Default/Goods 아이템은 LocalItemModel; crew/facility-type 아이템은
                    // cms 백참조(slot[0])로 각 도메인 모델로 라우팅.
                    CmsItemRow itemRow = cms.GetItem(row.ConditionValue1);
                    int owned;
                    if (itemRow != null && ItemTypeEx.IsFacilityType(itemRow.ItemType))
                    {
                        owned = (itemRow.FacilityNoRows != null && itemRow.FacilityNoRows.Count > 0)
                            ? facilityModel.CountByFacilityNo(itemRow.FacilityNoRows[0].No)
                            : 0;
                    }
                    else if (itemRow != null && ItemTypeEx.IsCrewType(itemRow.ItemType))
                    {
                        owned = (itemRow.CrewNoRows != null && itemRow.CrewNoRows.Count > 0
                            && crewModel.TryGetEntry(itemRow.CrewNoRows[0].No, out _)) ? 1 : 0;
                    }
                    else
                    {
                        owned = (int)itemModel.OwnedAmount(row.ConditionValue1); // 기존 인벤토리 경로
                    }
                    return owned >= row.QuestCount ? (EErrorCode?)null : EErrorCode.QuestIncomplete;
                }

                case ETrackingType.PlaceFacility:
                    // current-state: 보상 시점에 배치된(state>=Placed) 시설 중
                    // facility_no==ConditionValue1 개수로 판정 (서버 IsMainQuestCompleted 미러).
                    return facilityModel.CountPlacedByFacilityNo(row.ConditionValue1) >= row.QuestCount
                        ? (EErrorCode?)null
                        : EErrorCode.QuestIncomplete;

                case ETrackingType.Production:
                {
                    // count facilities running recipe cond1 with a crew assigned (서버 Production 미러).
                    int producing = 0;
                    foreach (FacilityModelEntry f in facilityModel.Entries)
                    {
                        if (f.ProductionNo == row.ConditionValue1 && f.AssignedCrewNo != 0)
                        {
                            producing++;
                        }
                    }
                    return producing >= row.QuestCount ? (EErrorCode?)null : EErrorCode.QuestIncomplete;
                }

                case ETrackingType.ArrivePort:
                {
                    // complete iff FirstFleet is docked at cms port cond1. Delegated to LocalFleetModel
                    // (same client FleetDockStatus the online mirror uses — identical verdict).
                    CmsPortRow port = cms.GetPort(row.ConditionValue1);
                    if (port == null)
                    {
                        return EErrorCode.QuestIncomplete;
                    }
                    return fleetModel.IsFirstEntryDockedAtPort(port.PosX, port.PosY)
                        ? (EErrorCode?)null
                        : EErrorCode.QuestIncomplete;
                }

                case ETrackingType.HasCargo:
                {
                    // amount of item cond1 in the cargo of the fleet at INDEX cond2 (NOT FirstFleet).
                    if (!fleetModel.TryGetEntry(row.ConditionValue2, out FleetModelEntry fleet))
                    {
                        return EErrorCode.QuestIncomplete;
                    }
                    long amount = fleetModel.CargoAmountByNo(fleet, row.ConditionValue1);
                    return amount >= row.QuestCount ? (EErrorCode?)null : EErrorCode.QuestIncomplete;
                }

                case ETrackingType.EnterInn:
                    return (EErrorCode?)null;

                default:
                    // 향후 추가될 미구현 비적립형 타입 — 값 소스가 없으므로 항상 미완료 (서버 미러).
                    return EErrorCode.QuestIncomplete;
            }
        }

        public async UniTask LoadAndPublishAsync()
        {
            MainQuestStateRow row = await db.GetActiveSaveMainQuestRowAsync();
            string playTracksJson = await db.GetActiveSavePlayTracksJsonAsync();

            Dictionary<string, long> tracks = null;
            if (!string.IsNullOrEmpty(playTracksJson))
            {
                tracks = JsonConvert.DeserializeObject<Dictionary<string, long>>(playTracksJson);
            }

            // rowless → 모델이 lazy 기본값(CMS 첫 퀘스트)으로 동작 (서버 R1 미러 —
            // 여기서 행을 INSERT 하지 않는다). state 는 첫 퀘스트의 부여 규칙으로 파생.
            IReadOnlyList<CmsMainQuestRow> rows = GetQuestRows();
            CmsMainQuestRow firstRow = rows.Count > 0 ? FindQuestRow(rows, FirstQuestNo(rows)) : null;
            EQuestState rowlessDerived = firstRow != null ? DeriveState(firstRow) : EQuestState.Ready;
            model.LoadFrom(row, tracks, rowlessDerived, backend.ActiveSaveId.GetValueOrDefault());

            // 서버 RefreshMainQuest 미러 — status 시점의 보정들:
            if (rows.Count > 0)
            {
                // (a) 저장된 quest no 가 CMS 에서 사라진 경우(행 삭제) 첫 퀘스트로 메모리
                //     보정 — 영속화는 하지 않는다 (서버의 nil-Row → MainQuestArr[0] 미러).
                //     state 는 새 퀘스트의 부여 규칙으로 재파생.
                if (model.MainQuestNo > 0 && FindQuestRow(rows, model.MainQuestNo) == null)
                {
                    model.HealStaleQuestNo(FirstQuestNo(rows), rowlessDerived);
                }

                // (b) R10: 전체 완료(rewarded) 후 CMS 행이 추가됐으면 완료한 퀘스트의
                //     다음 순번부터 재개 — 서버처럼 진행 상태를 영속화한다.
                if (model.Rewarded)
                {
                    int current = EffectiveQuestNo(rows);
                    CmsMainQuestRow next = FindQuestRow(rows, current + 1);
                    if (next == null)
                    {
                        // 순번 불변식 방어 — current 보다 큰 첫 행 (서버 Arr-fallback 미러)
                        foreach (CmsMainQuestRow r in rows)
                        {
                            if (r.No > current && (next == null || r.No < next.No))
                            {
                                next = r;
                            }
                        }
                    }
                    if (next != null)
                    {
                        EQuestState nextState = DeriveState(next);
                        await db.UpsertAsync(backend.ActiveSaveId.GetValueOrDefault().Value,
                            new TrackUpsertData
                            {
                                HasMainQuest = true,
                                MainQuestNo = next.No,
                                MainQuestCount = 0,
                                State = (int)nextState,
                                Rewarded = false,
                            });
                        model.ApplyReward(next.No, 0, nextState, false);
                    }
                }

                // (c) 불변식 정규화 (서버 RefreshMainQuest 미러): PrevStartDialogueNo==0
                //     퀘스트는 ready 일 수 없다 — 메모리 보정만, DB 는 다음 upsert 가
                //     자연 영속화. 컬럼 백필(DEFAULT 0)·CMS Prev 값 변경을 자가 치유.
                if (!model.Rewarded && model.State == EQuestState.Ready)
                {
                    CmsMainQuestRow currentRow = FindQuestRow(rows, EffectiveQuestNo(rows));
                    if (currentRow != null && currentRow.PrevStartDialogueNo == 0)
                    {
                        model.ApplyAccept();
                    }
                }
            }

            eventBus.Publish<TrackStatus>(BuildStatus());
        }

        // 서버 /track/mainquest/accept 의 오프라인 권위 미러: ready(시작 대화 미시청) →
        // in_progress 전이. 멱등 — 이미 in_progress 면 DB 를 건드리지 않고 현재 스냅샷으로
        // 성공 응답한다. ready 인 rowless 유저의 최초 main_quests upsert 가 될 수 있다.
        public async UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return LocalReject.Create<TrackMainQuestAccept>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                IReadOnlyList<CmsMainQuestRow> rows = GetQuestRows();
                if (rows.Count == 0)
                {
                    return LocalReject.Create<TrackMainQuestAccept>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 전체 완료 후에는 수락할 퀘스트가 없다 (서버 미러).
                if (model.Rewarded)
                {
                    return LocalReject.Create<TrackMainQuestAccept>(
                        eventBus, EErrorCode.AlreadyRewarded, onError);
                }

                // Stale quest-no 가드 (서버 handleMainQuestAccept 미러): Rewarded 체크 후,
                // state 체크 전에 배치. 클라가 앞서나간 경우 현재 활성 퀘스트와 다른 no 를
                // 보낼 수 있다 — 멱등 no-op (현재 스냅샷, DB write 없음).
                // default(MainQuestNo) 는 미지정 — 서버도 0 이면 건너뜀.
                if (mainQuestNo != default)
                {
                    MainQuestNo effective = (MainQuestNo)EffectiveQuestNo(rows);
                    if (mainQuestNo != effective)
                    {
                        var snapshot = new TrackMainQuestAccept { MainQuest = model.ToMainQuestDto(rows) };
                        onSuccess?.Invoke(snapshot);
                        return new NetworkResponse<TrackMainQuestAccept> { IsSuccess = true, Data = snapshot };
                    }
                }

                // 멱등: 이미 in_progress — no-op 성공 (가드 로직의 중복 호출 안전).
                if (model.State != EQuestState.Ready)
                {
                    var snapshot = new TrackMainQuestAccept
                    {
                        MainQuest = model.ToMainQuestDto(rows),
                    };
                    onSuccess?.Invoke(snapshot);
                    return new NetworkResponse<TrackMainQuestAccept>
                    {
                        IsSuccess = true,
                        Data = snapshot,
                    };
                }

                // 영속화 — upsert (rowless 유저의 최초 기록 가능; 적립된 count 보존).
                int questNo = EffectiveQuestNo(rows);
                try
                {
                    await db.UpsertAsync(backend.ActiveSaveId.GetValueOrDefault().Value,
                        new TrackUpsertData
                        {
                            HasMainQuest = true,
                            MainQuestNo = questNo,
                            MainQuestCount = model.Count,
                            State = (int)EQuestState.InProgress,
                            Rewarded = false,
                        });
                }
                catch
                {
                    return LocalReject.Create<TrackMainQuestAccept>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 커밋 후 미러 → 백업 → publish.
                model.ApplyAccept();

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new TrackMainQuestAccept
                {
                    MainQuest = model.ToMainQuestDto(rows),
                };
                // NOTE: 오프라인은 TrackMainQuestAccept/Reward 를 버스에 publish 하지 않고
                // 전체 TrackStatus 스냅샷으로 TrackStore 를 갱신한다 (온라인의 개별 응답
                // 핸들러 경로와 의도적으로 다름 — TrackStore 의 NOTE 참조).
                eventBus.Publish<TrackStatus>(BuildStatus());
                onSuccess?.Invoke(ack);
                return new NetworkResponse<TrackMainQuestAccept> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // 서버 /track/mainquest/reward 의 오프라인 권위 미러 (GO_RULE 6-step 순서):
        // validate(모델 신선도/rewarded/타입별 완료 판정/그랜트 캡 — quest state 는 보상
        // 게이트가 아니다: ready 여도 완료 판정만 통과하면 보상 가능, 서버 미러) → 다음 퀘스트 계산 →
        // 한 tx 영속화(보상 아이템 + main_quests upsert) → 커밋 후 모델 미러 →
        // TrackStatus + ItemDiffEvent publish (online bridge 가 ack.ItemDiff 로 하는 것의
        // 오프라인 수동 미러) → ack 반환.
        public async UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                IReadOnlyList<CmsMainQuestRow> rows = GetQuestRows();
                if (rows.Count == 0)
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                if (model.Rewarded)
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.AlreadyRewarded, onError);
                }

                int currentNo = EffectiveQuestNo(rows);
                CmsMainQuestRow questRow = FindQuestRow(rows, currentNo);
                if (questRow == null)
                {
                    // 로더의 stale-heal 이 선행하므로 도달 불가 — 방어.
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 가드: auto-finish 퀘스트는 보상이 없으므로 reward 가 아니라 complete 로 완료해야
                // 한다 (서버 main_quest_reward 가드 미러).
                if (questRow.IsAutoFinishOnComplete)
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.QuestAutoFinishOnly, onError);
                }

                // 타입별 완료 판정 (서버 IsMainQuestCompleted 미러).
                EErrorCode? incomplete = CheckCompletion(questRow);
                if (incomplete != null)
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, incomplete.Value, onError);
                }

                // 보상 (ItemNo, Amount) 쌍을 item_no 별로 fold (서버의 diff 누적 미러).
                var grants = new Dictionary<int, long>();
                List<int> rewardNos = questRow.RewardItemNos;
                List<int> rewardAmounts = questRow.RewardItemAmounts;
                int rewardCount = rewardNos != null ? rewardNos.Count : 0;
                for (int i = 0; i < rewardCount; i++)
                {
                    long amount = (rewardAmounts != null && i < rewardAmounts.Count)
                        ? rewardAmounts[i]
                        : 0L;
                    if (amount <= 0)
                    {
                        continue;
                    }
                    grants.TryGetValue(rewardNos[i], out long running);
                    grants[rewardNos[i]] = running + amount;
                }

                // 캡 검증 (서버 witem.ValidateDiff 미러 — LocalMailBackend 의 캡 게이트와
                // 동일 규칙): MaxAmount 0 = 무제한.
                foreach (KeyValuePair<int, long> g in grants)
                {
                    CmsItemRow ir = cms.GetItem(g.Key);
                    if (ir == null || ir.IsInvalid())
                    {
                        continue; // GrantAttachments 도 동일하게 스킵 — 알 수 없는 보상은 미지급
                    }
                    if (ir.MaxAmount != 0 && itemModel.OwnedAmount(g.Key) + g.Value > ir.MaxAmount)
                    {
                        return LocalReject.Create<TrackMainQuestReward>(
                            eventBus, EErrorCode.ItemLimitExceeded, onError);
                    }
                }

                // 스토리지 용량 게이트 (서버의 tx 전 CheckStorageCapacity 미러 —
                // ValidateOptionalDiff 의 스토리지 절): 보상이 Goods 라면 배치된 스토리지
                // 용량을 넘기지 않아야 한다. net Goods delta <= 0 은 grandfathering,
                // used+net == capacity 는 경계 통과. MaxAmount 캡 뒤에 실행 (go 순서 미러).
                // 인메모리 Secure* 모델(items-Goods used + placed-storage capacity)로만 검증.
                long storageNet = LocalStorageGuard.NetGoodsDelta(grants, cms);
                long storageUsed = LocalStorageGuard.UsedGoods(itemModel, cms);
                long storageCapacity = facilityModel.PlacedStorageCapacity(cms);
                if (!LocalStorageGuard.Check(storageUsed, storageNet, storageCapacity))
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.StorageCapacityExceeded, onError);
                }

                // 다음 퀘스트 계산 — 서버 validateMainQuestReward 미러: No+1 행이 있으면
                // 진행(state 는 부여 규칙 파생), 없으면(마지막 퀘스트) 현재 행에 머물며
                // rewarded=true + 현재 state 유지.
                int newNo;
                long newCount;
                EQuestState newState;
                bool newRewarded;
                CmsMainQuestRow next = FindQuestRow(rows, currentNo + 1);
                if (next == null)
                {
                    newNo = currentNo;
                    newCount = model.Count;
                    newState = model.State;
                    newRewarded = true;
                }
                else
                {
                    newNo = next.No;
                    newCount = 0;
                    newState = DeriveState(next);
                    newRewarded = false;
                }

                // 영속화 (첫 await 지점 이후 reject 없음): 보상 grant + 퀘스트 진행을
                // ONE tx 로 (items < main_quests 락 순서 미러).
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveRewardAsync(
                        backend.ActiveSaveId.GetValueOrDefault().Value,
                        grants,
                        new TrackUpsertData
                        {
                            HasMainQuest = true,
                            MainQuestNo = newNo,
                            MainQuestCount = newCount,
                            State = (int)newState,
                            Rewarded = newRewarded,
                        },
                        cms);
                }
                catch
                {
                    return LocalReject.Create<TrackMainQuestReward>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 커밋 후: 두 모델 미러 → 백업 1회 → publish.
                // ItemDiff 는 DELTA (online bridge 가 ack.ItemDiff 를 ItemDiffEvent 로
                // publish 하는 것과 동일 의미론 — LocalFacilityBackend.Buy 의 음수 delta 와
                // 짝을 이루는 양수 delta): stack 행은 fold 된 지급량, unique 행은 +1.
                var itemDiff = new List<Item>(granted.Count);
                foreach (ItemRow post in granted)
                {
                    itemModel.ApplyGrant(post.ItemId, post.ItemNo, post.Amount, post.Lv, post.Opt);

                    CmsItemRow ir = cms.GetItem(post.ItemNo);
                    long delta = (ir != null && ItemTypeEx.IsUniqueType(ir.ItemType))
                        ? 1L
                        : grants[post.ItemNo];
                    itemDiff.Add(new Item
                    {
                        Id = (ItemId)(ulong)post.ItemId,
                        No = (ItemNo)post.ItemNo,
                        Amount = (I64Id)delta,
                        Lv = post.Lv,
                        Opt = post.Opt,
                    });
                }

                model.ApplyReward(newNo, newCount, newState, newRewarded);

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new TrackMainQuestReward
                {
                    NewMainQuestNo = (MainQuestNo)newNo,
                    Rewarded = newRewarded,
                    State = newState,
                    ItemDiff = itemDiff,
                };
                // (a) TrackStore — 퀘스트 진행 반영.
                eventBus.Publish<TrackStatus>(BuildStatus());
                // (b) ItemStore — 보상 아이템 delta 반영 (오프라인 수동 브리지).
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(ack);
                return new NetworkResponse<TrackMainQuestReward> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // 서버 /track/mainquest/complete 의 오프라인 권위 미러: auto-finish(IsAutoFinishOnComplete)
        // 퀘스트를 보상 없이 다음 퀘스트로 전진시킨다 — RewardMainQuestAsync 에서 grant/cap/storage
        // 단계만 제거하고 auto-finish 가드를 추가한 형태. complete 는 reward 의 대체이므로 동일
        // 완료 판정(CheckCompletion)·다음 퀘스트 계산·전진(ApplyReward)을 재사용한다. 보상이 없으니
        // items tx/ItemDiff 없이 main_quests 만 upsert 한다(accept 의 quest-only upsert 와 동일).
        // 오프라인은 accept/reward 와 같이 전체 TrackStatus 스냅샷으로 TrackStore 를 갱신한다
        // (온라인의 개별 응답 핸들러 경로와 의도적으로 다름 — TrackStore NOTE).
        public async UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                IReadOnlyList<CmsMainQuestRow> rows = GetQuestRows();
                if (rows.Count == 0)
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                if (model.Rewarded)
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.AlreadyRewarded, onError);
                }

                int currentNo = EffectiveQuestNo(rows);
                CmsMainQuestRow questRow = FindQuestRow(rows, currentNo);
                if (questRow == null)
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 가드: complete 는 auto-finish 퀘스트 전용 (서버 미러). 일반 퀘스트는 reward.
                if (!questRow.IsAutoFinishOnComplete)
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.QuestNotAutoFinish, onError);
                }

                // Stale quest-no 가드 (accept 미러): 클라가 앞서나간 경우 멱등 no-op(현재 스냅샷).
                if (mainQuestNo != default && mainQuestNo != (MainQuestNo)currentNo)
                {
                    var snapshot = new TrackMainQuestComplete
                    {
                        NewMainQuestNo = (MainQuestNo)currentNo,
                        Rewarded = model.Rewarded,
                        State = model.State,
                    };
                    onSuccess?.Invoke(snapshot);
                    return new NetworkResponse<TrackMainQuestComplete> { IsSuccess = true, Data = snapshot };
                }

                // 완료 판정 (reward 와 동일). auto-finish 이벤트 타입은 CheckCompletion 의
                // default→QuestIncomplete 라 값 구현 전까지 미완료로 거부된다.
                EErrorCode? incomplete = CheckCompletion(questRow);
                if (incomplete != null)
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, incomplete.Value, onError);
                }

                // 다음 퀘스트 계산 (reward 미러): No+1 행이 있으면 진행, 없으면(마지막) 머물며 rewarded=true.
                int newNo;
                long newCount;
                EQuestState newState;
                bool newRewarded;
                CmsMainQuestRow next = FindQuestRow(rows, currentNo + 1);
                if (next == null)
                {
                    newNo = currentNo;
                    newCount = model.Count;
                    newState = model.State;
                    newRewarded = true;
                }
                else
                {
                    newNo = next.No;
                    newCount = 0;
                    newState = DeriveState(next);
                    newRewarded = false;
                }

                // 영속화 — main_quests 만 (보상 아이템 없음), quest-only upsert 한 tx.
                try
                {
                    await db.UpsertAsync(backend.ActiveSaveId.GetValueOrDefault().Value,
                        new TrackUpsertData
                        {
                            HasMainQuest = true,
                            MainQuestNo = newNo,
                            MainQuestCount = newCount,
                            State = (int)newState,
                            Rewarded = newRewarded,
                        });
                }
                catch
                {
                    return LocalReject.Create<TrackMainQuestComplete>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                // 커밋 후: 모델 미러 → 백업 → publish (보상 없음 → ItemDiff 없음).
                model.ApplyReward(newNo, newCount, newState, newRewarded);

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new TrackMainQuestComplete
                {
                    NewMainQuestNo = (MainQuestNo)newNo,
                    Rewarded = newRewarded,
                    State = newState,
                };
                eventBus.Publish<TrackStatus>(BuildStatus());
                onSuccess?.Invoke(ack);
                return new NetworkResponse<TrackMainQuestComplete> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // cheat goto 의 오프라인 권위 (서버 handleMainQuestGoTo 미러) — LocalCheatBackend 가
        // 위임 호출한다 (cheat 백엔드는 모델/DB 를 소유하지 않는 thin delegate; cheat mail 이
        // LocalMailBackend 로 위임하는 것과 같은 구도).
        public async UniTask<NetworkResponse<CheatMainQuestGoTo>> GoToMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<CheatMainQuestGoTo> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                if (!IsModelFresh())
                {
                    return LocalReject.Create<CheatMainQuestGoTo>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                int targetNo = mainQuestNo.Value;
                IReadOnlyList<CmsMainQuestRow> rows = GetQuestRows();

                CmsMainQuestRow targetRow = FindQuestRow(rows, targetNo);
                if (targetRow == null)
                {
                    return LocalReject.Create<CheatMainQuestGoTo>(
                        eventBus, EErrorCode.InvalidParamIgnored, onError);
                }

                if (rows.Count > 0 && EffectiveQuestNo(rows) == targetNo)
                {
                    return LocalReject.Create<CheatMainQuestGoTo>(
                        eventBus, EErrorCode.InvalidParamIgnored, onError);
                }

                // state 는 일반 부여와 동일한 규칙으로 파생 (서버 cheat 핸들러 미러).
                EQuestState targetState = DeriveState(targetRow);
                try
                {
                    await db.UpsertAsync(backend.ActiveSaveId.GetValueOrDefault().Value,
                        new TrackUpsertData
                        {
                            HasMainQuest = true,
                            MainQuestNo = targetNo,
                            MainQuestCount = 0,
                            State = (int)targetState,
                            Rewarded = false,
                        });
                }
                catch
                {
                    return LocalReject.Create<CheatMainQuestGoTo>(
                        eventBus, EErrorCode.InvalidState, onError);
                }

                model.ApplyGoTo(targetNo, targetState);

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var ack = new CheatMainQuestGoTo { NewMainQuestNo = (MainQuestNo)targetNo };
                eventBus.Publish<TrackStatus>(BuildStatus());
                onSuccess?.Invoke(ack);
                return new NetworkResponse<CheatMainQuestGoTo> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // 지급될 아이템(itemNo -> amount)으로부터 적립 변경분을 계산하고, 도메인 DB tx 에
        // 끼워 넣을 TrackUpsertData 를 만든다. 적립이 없거나 모델이 활성 세이브로 로드되지
        // 않았으면 null (도메인 DB 는 null 을 no-op 처리; 지급 자체는 막지 않는다 — 적립은
        // 부수 효과지 지급의 전제조건이 아니다. 로그인 로더가 항상 선행하므로 스테일은
        // 세이브 전환 직후의 좁은 창에서만 가능).
        public TrackUpsertData PrepareGetItemAccumulation(
            IReadOnlyDictionary<int, long> grants, out TrackAccumulationResult result)
        {
            result = null;

            if (grants == null || grants.Count == 0)
            {
                return null;
            }

            if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
            {
                Debug.LogWarning("[LocalTrackBackend] track model is stale — accumulation skipped");
                return null;
            }

            result = TrackAccumulator.AccumulateGetItems(
                GetQuestRows(), model.MainQuestNo, model.Count, model.Rewarded,
                model.ToPlainPlayTracks(), grants);

            if (!result.HasAny)
            {
                result = null;
                return null;
            }

            var data = new TrackUpsertData();
            if (result.MainQuestChanged)
            {
                data.HasMainQuest = true;
                data.MainQuestNo = result.MainQuestNo;
                data.MainQuestCount = result.NewMainQuestCount;
                // state 는 현재 메모리 값 그대로 — 적립은 state 를 바꾸지 않으며(R2),
                // rowless 유저의 최초 INSERT 가 이 경로일 때 파생 state 가 함께 기록된다.
                data.State = (int)model.State;
                data.Rewarded = model.Rewarded;
            }
            if (result.PlayTrackNewValues.Count > 0)
            {
                // 적립 반영 후의 전체 dict 를 직렬화 (서버의 단일 JSON 컬럼 교체와 동일)
                Dictionary<string, long> merged = model.ToPlainPlayTracks();
                foreach (KeyValuePair<string, long> kv in result.PlayTrackNewValues)
                {
                    merged[kv.Key] = kv.Value;
                }
                data.PlayTracksJson = JsonConvert.SerializeObject(merged);
            }
            return data;
        }

        // 도메인 tx 커밋 후 호출: 모델 미러 + TrackDiff publish. result == null 은 no-op
        // (PrepareGetItemAccumulation 이 null 을 돌려준 호출과 짝).
        //
        // 온라인 패리티: 서버는 6개 획득 응답에 변경된 TrackDiff(PlayTracks+MainQuest)만
        // 실어 보내고, NetworkClientBase 가 그것을 TrackDiffEvent 로 publish → TrackStore
        // .HandleTrackDiff 가 병합한다. 오프라인도 동일하게 적립 결과(result)로부터 TrackDiff
        // 를 만들어 TrackDiffEvent 로 publish 한다 — 그래서 HandleTrackDiff 가 온라인/오프라인
        // 단일 경로가 된다 (이전엔 전체 TrackStatus 스냅샷을 publish 해 HandleTrackStatus 로
        // 들어갔다). 적립은 quest 정체성/State 를 바꾸지 않으므로 diff 의 MainQuest 는 현재
        // quest no + 새 누적 Count 만 담는다 (HandleTrackDiff 가 No 일치 시 Count 만 갱신).
        public void ApplyAndPublish(TrackAccumulationResult result)
        {
            if (result == null || !result.HasAny)
            {
                return;
            }

            model.ApplyAccumulation(result);
            eventBus.Publish(new TrackDiffEvent(BuildDiff(result)));
        }

        // 적립 결과 → co.TrackDiff (TrackDiffEvent 페이로드). 서버 genv.ToProtoTrackDiff 의
        // 오프라인 미러: 변경된 play track 키(적립 후 절대값)와, 누적 카운트가 바뀐 경우의
        // 현재 메인 퀘스트(No + 새 Count)만 담는다. State/Rewarded 는 적립으로 바뀌지 않으므로
        // DTO 에 의미를 싣지 않는다 (HandleTrackDiff 는 어차피 Count 만 본다).
        private TrackDiff BuildDiff(TrackAccumulationResult result)
        {
            var playTracks = new List<PlayTrack>(result.PlayTrackNewValues.Count);
            foreach (KeyValuePair<string, long> kv in result.PlayTrackNewValues)
            {
                playTracks.Add(new PlayTrack { Key = kv.Key, Value = (int)kv.Value });
            }

            MainQuest mainQuest = null;
            if (result.MainQuestChanged)
            {
                mainQuest = new MainQuest
                {
                    No = (FS1.Cms.MainQuestNo)result.MainQuestNo,
                    Count = (int)result.NewMainQuestCount,
                    Rewarded = model.Rewarded,
                    State = model.State,
                };
            }

            return new TrackDiff
            {
                PlayTracks = playTracks,
                MainQuest = mainQuest,
            };
        }

        private TrackStatus BuildStatus()
        {
            return new TrackStatus
            {
                MainQuest = model.ToMainQuestDto(GetQuestRows()),
                PlayTracks = model.ToPlayTrackDtos(),
                // TODO: 오프라인 데일리 리셋 타이머는 이번 세션 미사용(소비 UI 없음) — 0.
                DailyResetTimer = 0,
                // 오프라인엔 서버 개념이 없다 — 기본값 (소비처 없음).
                RegServer = new RegServer(),
            };
        }
    }
}
#endif
