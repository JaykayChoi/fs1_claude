#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Errors;

namespace FS1.Backend.Local.World
{
    // SERVER-PARITY: go/lobbyd/world/wtrack/main_quest.go#RefreshMainQuest — change both sides
    // SERVER-PARITY: go/lobbyd/world/wtrack/track.go#AccumulateToDiff — change both sides
    // SERVER-PARITY: go/lobbyd/world/wtrack/play_track.go#IsPlayTrackQuestCompleted — change both sides
    // The localbackend `world/wtrack` mirror — the consolidation point for the quest/track DOMAIN
    // logic the go server's `world/wtrack` package owns: completion judgment, the per-type
    // non-accumulating value compute, play-track keys/values, the GetItem accumulation +
    // apply, the reward/goto memory advance, and the status-time refresh/normalize. Method
    // names map 1:1 against go `wtrack` (IsMainQuestCompleted / GetNonAccumulatingValue /
    // IsPlayTrackQuestCompleted / GetPlayTrackKey / GetPlayTrackValue / AccumulateToDiff /
    // ApplyTrackDiff / RewardMainQuest / RefreshMainQuest) so the localbackend authority greps
    // against the same vocabulary as the go server it mirrors AND the online TrackStore.cs (the
    // three-mirror alignment, MAINQUEST_TRACKING.md): completion judgment is split into the go
    // pair IsMainQuestCompleted (outer dispatch) + GetNonAccumulatingValue (per-type value), so
    // one name greps across go wtrack / TrackStore / localbackend.
    //
    // What stays on the ROUTE (LocalTrackBackend), NOT here — exactly as go keeps the request
    // envelope in `route/track`, never `wtrack`: the SQLite transaction, the per-backend
    // mutationLock, the LoadedForSaveId freshness guard, every eventBus.Publish, the reward
    // item-economy (the LocalItemWorld FoldGrant/ValidateOptionalDiff/ApplyGrantedRows/
    // BuildGrantedItemDiff calls), and the GetItem accumulation tx hook
    // (PrepareGetItemAccumulation / ApplyAndPublish). This world is the pure domain-logic /
    // model-op layer those handlers call.
    //
    // A DI singleton over the SHARED Secure* models (the same instances the loaders fill and
    // every accumulation/reward path validates against — LocalTrackModel / LocalItemModel /
    // LocalFacilityModel / LocalFleetModel / LocalCrewModel / LocalUserModel). It reads/mutates the
    // track model (the runtime authority) and READS the other domain models for current-state
    // completion values (HasItem/PlaceFacility/Production/ArrivePort/HasCargo/ExpandTile —
    // ExpandTile = 공관 확장 횟수 from the shared LocalUserModel). RefreshMainQuest's R10
    // next-quest advance is the one path that PERSISTS (a DB upsert) — go's wtrack.RefreshMainQuest
    // writes the DB too, so it is go-faithful for this world to own the upsert via the injected
    // ILocalTrackDatabase + the active-save id (LocalBackend.ActiveSaveId).
    public sealed class LocalTrackWorld
    {
        private readonly LocalBackend backend;
        private readonly ILocalTrackDatabase db;
        private readonly ICmsProvider cms;

        // Track 의 in-memory 권위 모델 — 공유 DI 싱글턴. 로더가 채우고 적립/보상/refresh 가
        // 같은 인스턴스를 읽고 쓴다.
        private readonly LocalTrackModel model;

        // 공유 items 모델 — HasItem 완료 판정이 실 보유 수량을 READ 한다 (Item 로더가 채우는 싱글턴).
        private readonly LocalItemModel itemModel;

        // 공유 facility 모델 — HasItem(facility-type)/PlaceFacility/Production 완료 판정이 READ 한다.
        private readonly LocalFacilityModel facilityModel;

        // 공유 fleet/crew 모델 — ArrivePort/HasCargo 는 fleet, HasItem(crew-type) 은 crew 를 READ 한다.
        private readonly LocalFleetModel fleetModel;
        private readonly LocalCrewModel crewModel;

        // 공유 user 모델 (go s.Store().User 미러) — ExpandTile 완료 값(공관 확장 횟수)을 READ 한다.
        // LocalAuthBackend 가 로그인 시 seed, LocalUserBackend 가 expand 시 write-through 하는 그 인스턴스.
        private readonly LocalUserModel userModel;

        public LocalTrackWorld(
            LocalBackend backend, ILocalTrackDatabase db, ICmsProvider cms,
            LocalTrackModel model, LocalItemModel itemModel, LocalFacilityModel facilityModel,
            LocalFleetModel fleetModel, LocalCrewModel crewModel, LocalUserModel userModel)
        {
            this.backend = backend;
            this.db = db;
            this.cms = cms;
            this.model = model;
            this.itemModel = itemModel;
            this.facilityModel = facilityModel;
            this.fleetModel = fleetModel;
            this.crewModel = crewModel;
            this.userModel = userModel;
        }

        // 퀘스트 부여 시점의 state 규칙 (서버 genv.DeriveMainQuestState 미러):
        // 시작 대화가 없으면(PrevStartDialogueNo==0) 볼 연출이 없으므로 바로 in_progress.
        public static EQuestState DeriveState(CmsMainQuestRow row)
        {
            return row.PrevStartDialogueNo == 0 ? EQuestState.InProgress : EQuestState.Ready;
        }

        public static CmsMainQuestRow FindQuestRow(IReadOnlyList<CmsMainQuestRow> rows, int no)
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

        public static int FirstQuestNo(IReadOnlyList<CmsMainQuestRow> rows)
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
        public int EffectiveQuestNo(IReadOnlyList<CmsMainQuestRow> rows)
        {
            return model.MainQuestNo > 0 ? model.MainQuestNo : FirstQuestNo(rows);
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/main_quest.go#IsMainQuestCompleted — change both sides
        // 보상 가능 여부 판정의 OUTER 디스패치 (서버 wtrack.IsMainQuestCompleted 미러):
        // UsePlayTrack → 사전 적립된 play track 값(IsPlayTrackQuestCompleted); 적립형(GetItem)
        // → 저장된 누적 Count; 그 외(비적립형) → GetNonAccumulatingValue 의 실 상태 값.
        // null = 완료(보상 가능), 그 외 = reject 코드. (서버는 IsMainQuestCompleted +
        // GetNonAccumulatingValue 둘로 나뉘어 있어 같은 이름이 서버 wtrack / 온라인 TrackStore.cs /
        // localbackend 를 가로질러 grep 된다 — MAINQUEST_TRACKING.md 3-mirror 정렬.)
        public EErrorCode? IsMainQuestCompleted(CmsMainQuestRow row)
        {
            if (row.UsePlayTrack)
            {
                return IsPlayTrackQuestCompleted(
                    row.TrackingType, row.QuestCount, row.ConditionValue1, row.ConditionValue2);
            }

            if (row.TrackingType == ETrackingType.GetItem)
            {
                // 적립형: 누적 카운트로 판정.
                return model.Count >= row.QuestCount
                    ? (EErrorCode?)null
                    : EErrorCode.QuestIncomplete;
            }

            // 비적립형: 완료 값은 GetNonAccumulatingValue 가 실 상태(인벤/시설 등)에서 직접 계산.
            return GetNonAccumulatingValue(row.TrackingType, row.ConditionValue1, row.ConditionValue2)
                    >= row.QuestCount
                ? (EErrorCode?)null
                : EErrorCode.QuestIncomplete;
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/play_track.go#IsPlayTrackQuestCompleted — change both sides
        // UsePlayTrack 퀘스트의 완료 판정 (서버 wtrack.IsPlayTrackQuestCompleted 미러) —
        // 적립형(GetItem) 분기만 사전 적립된 play track 값으로 판정한다. current-state +
        // UsePlayTrack 조합은 미설계 — 항상 미완료 (서버 TODO 미러).
        public EErrorCode? IsPlayTrackQuestCompleted(
            ETrackingType trackingType, int questCount, int cond1, int cond2)
        {
            if (trackingType == ETrackingType.GetItem)
            {
                string key = GetPlayTrackKey(ETrackingType.GetItem, cond1, cond2);
                return GetPlayTrackValue(key) >= questCount
                    ? (EErrorCode?)null
                    : EErrorCode.QuestIncomplete;
            }
            return EErrorCode.QuestIncomplete;
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/track.go#GetNonAccumulatingValue — change both sides
        // 비적립형 트래킹 타입의 현재 완료 값 (서버 wtrack.GetNonAccumulatingValue 미러 — 서버(Go)와
        // 클라(C# TrackStore.GetNonAccumulatingValue)가 같은 이름·switch 형태를 의도적으로 공유한다;
        // MAINQUEST_TRACKING.md: 한 타입의 값을 바꾸면 둘 다 바꿀 것). 적립형이 저장된 count 를 쓰는
        // 것과 달리 완료 시점의 실 상태(인벤/시설/선단)에서 값을 직접 읽는다 — 공유 모델만 READ
        // (절대 Store 불가). cond2 는 타입별 보조 파라미터 (HasCargo=fleet_idx; 그 외 미사용).
        //
        // 위치 divergence(의도적·임시): go 는 이 함수를 공유 프리미티브로 보고 track.go(패키지 최상위)
        // 로 분리했다. localbackend/온라인 미러는 아직 메인퀘 완료판정 옆에 둔다 — 이 트리에 2번째
        // 호출자(업적 등)가 생길 때 중립 위치로 함께 옮긴다 (go track.go 헤더 참조).
        public int GetNonAccumulatingValue(ETrackingType trackingType, int cond1, int cond2)
        {
            switch (trackingType)
            {
                case ETrackingType.HasItem:
                {
                    // current-state: 보유 수량. Default/Goods 아이템은 LocalItemModel; crew/facility-type
                    // 아이템은 cms 백참조(slot[0])로 각 도메인 모델로 라우팅 (서버 backref 미러 — 셈은
                    // facility=전체 보유 개수, crew=0/1 보유로 의미 정렬).
                    CmsItemRow itemRow = cms.GetItem(cond1);
                    if (itemRow != null && ItemTypeEx.IsFacilityType(itemRow.ItemType))
                    {
                        return (itemRow.FacilityNoRows != null && itemRow.FacilityNoRows.Count > 0)
                            ? facilityModel.CountByFacilityNo(itemRow.FacilityNoRows[0].No)
                            : 0;
                    }
                    if (itemRow != null && ItemTypeEx.IsCrewType(itemRow.ItemType))
                    {
                        return (itemRow.CrewNoRows != null && itemRow.CrewNoRows.Count > 0
                            && crewModel.TryGetEntry(itemRow.CrewNoRows[0].No, out _)) ? 1 : 0;
                    }
                    return (int)itemModel.OwnedAmount(cond1); // 기존 인벤토리 경로
                }

                case ETrackingType.PlaceFacility:
                    // current-state: 배치된(state>=Placed) 시설 중 facility_no==cond1 개수.
                    return facilityModel.CountPlacedByFacilityNo(cond1);

                case ETrackingType.Production:
                {
                    // count facilities running recipe cond1 with a crew assigned (서버 Production 미러).
                    int producing = 0;
                    foreach (FacilityModelEntry f in facilityModel.Entries)
                    {
                        if (f.ProductionNo == cond1 && f.AssignedCrewNo != 0)
                        {
                            producing++;
                        }
                    }
                    return producing;
                }

                case ETrackingType.ArrivePort:
                {
                    // 1 if FirstFleet is docked at cms port cond1, else 0. Delegated to LocalFleetModel
                    // (same client FleetDockStatus the online mirror uses — identical verdict).
                    CmsPortRow port = cms.GetPort(cond1);
                    if (port == null)
                    {
                        return 0;
                    }
                    return fleetModel.IsFirstEntryDockedAtPort(port.PosX, port.PosY) ? 1 : 0;
                }

                case ETrackingType.HasCargo:
                {
                    // amount of item cond1 in the cargo of the fleet at INDEX cond2 (NOT FirstFleet).
                    if (!fleetModel.TryGetEntry(cond2, out FleetModelEntry fleet))
                    {
                        return 0;
                    }
                    long amount = fleetModel.CargoAmountByNo(fleet, cond1);
                    return amount > int.MaxValue ? int.MaxValue : (int)amount;
                }

                case ETrackingType.ExpandTile:
                    // current-state: 공관 소유지 확장 횟수 (users.homestead_expansion_count). 서버
                    // wtrack.GetNonAccumulatingValue 가 s.Store().User.HomesteadExpansionCount 를 읽는
                    // 것의 미러 — 공유 LocalUserModel(로그인 seed / expand write-through) 을 READ 한다.
                    // cond1/cond2 미사용; 목표치는 QuestCount. 미seed(0)면 미완료로 처리(방어적 default).
                    return userModel.HomesteadExpansionCount;

                case ETrackingType.EnterInn:
                case ETrackingType.EnterAuction:
                    // 여관/거래소 입장은 입장(뷰 오픈) 자체가 완료 조건인 이벤트성 — 서버(go +
                    // localbackend)는 클라가 보낸 complete 요청을 항상 1 로 완료 처리한다.
                    return 1;

                default:
                    // 향후 추가될 미구현 비적립형 타입 — 값 소스가 없으므로 0 (미완료).
                    return 0;
            }
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/play_track.go#GetPlayTrackKey — change both sides
        // play track 스토어 키 "trackingType:cond1:cond2" (서버 wtrack.GetPlayTrackKey 미러).
        public string GetPlayTrackKey(ETrackingType trackingType, int cond1, int cond2)
        {
            return TrackAccumulator.PlayTrackKey(trackingType, cond1, cond2);
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/play_track.go#GetPlayTrackValue — change both sides
        // 키의 현재 누적 play track 값 (서버 wtrack.GetPlayTrackValue 미러; 없으면 0).
        public int GetPlayTrackValue(string key)
        {
            return (int)model.PlayTrackValue(key);
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/track.go#AccumulateToDiff — change both sides
        // GetItem 적립 — 지급될 아이템(itemNo -> amount)으로부터 적립 변경분을 계산한다
        // (서버 wtrack.AccumulateToDiff 미러; pure 계산기 TrackAccumulator 로 위임). 적립이
        // 없으면 null. 라우트(LocalTrackBackend.PrepareGetItemAccumulation)가 이 결과로 같은 tx
        // 에 끼울 데이터를 만들고, 커밋 후 ApplyTrackDiff 로 모델에 미러한다.
        public TrackAccumulationResult AccumulateToDiff(
            IReadOnlyList<CmsMainQuestRow> questRows, IReadOnlyDictionary<int, long> grants)
        {
            return TrackAccumulator.AccumulateGetItems(
                questRows, model.MainQuestNo, model.Count, model.Rewarded,
                model.ToPlainPlayTracks(), grants);
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/track.go#ApplyTrackDiff — change both sides
        // 적립 결과를 in-memory 모델에 미러 (서버 wtrack.ApplyTrackDiff 미러). 라우트가 도메인 tx
        // 커밋 후 호출한다 — eventBus.Publish 는 라우트가 소유 (mutate-after-commit, Store 불변 규칙).
        public void ApplyTrackDiff(TrackAccumulationResult result)
        {
            if (result == null || !result.HasAny)
            {
                return;
            }
            model.ApplyAccumulation(result);
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/main_quest.go#RewardMainQuest — change both sides
        // 보상/complete 후 다음 퀘스트 진행 값 계산 (서버 wtrack.RewardMainQuest 의 메모리 advance
        // 미러): No+1 행이 있으면 진행(count 0, 부여 규칙 state, rewarded false), 없으면(마지막
        // 퀘스트) 현재 행에 머물며 rewarded=true + 현재 count/state 유지. 순수 계산 — 라우트가 이
        // 값으로 tx 영속화 후 model.ApplyReward 로 미러한다.
        public void RewardMainQuest(
            IReadOnlyList<CmsMainQuestRow> rows, int currentNo,
            out int newNo, out long newCount, out EQuestState newState, out bool newRewarded)
        {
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
        }

        // SERVER-PARITY: go/lobbyd/world/wtrack/main_quest.go#RefreshMainQuest — change both sides
        // status 시점의 정규화/보정 (서버 wtrack.RefreshMainQuest 미러). model.LoadFrom 직후에
        // 라우트가 호출한다 — 세 보정을 적용한다:
        //   (a) 저장된 quest no 가 CMS 에서 사라진 경우(행 삭제) 첫 퀘스트로 메모리 보정
        //       (서버 nil-Row → MainQuestArr[0]; 영속화 없음).
        //   (b) R10: 전체 완료(rewarded) 후 CMS 행이 추가됐으면 완료한 퀘스트의 다음 순번부터
        //       재개 — 서버 RefreshMainQuest 가 DB 를 쓰므로 여기서도 영속화한다 (go-faithful;
        //       주입된 ILocalTrackDatabase + 활성 세이브 id 로 upsert).
        //   (c) 불변식 정규화: PrevStartDialogueNo==0 퀘스트는 ready 일 수 없다 — 메모리 보정만
        //       (다음 upsert 가 자연 영속화; 컬럼 백필·CMS Prev 변경 자가 치유).
        // rows.Count == 0 이면 no-op.
        public async UniTask RefreshMainQuest(
            IReadOnlyList<CmsMainQuestRow> rows, EQuestState rowlessDerived)
        {
            if (rows.Count == 0)
            {
                return;
            }

            // (a) stale-quest heal.
            if (model.MainQuestNo > 0 && FindQuestRow(rows, model.MainQuestNo) == null)
            {
                model.HealStaleQuestNo(FirstQuestNo(rows), rowlessDerived);
            }

            // (b) R10 next-quest advance (PERSISTS — 서버 RefreshMainQuest 의 DB write 미러).
            if (model.Rewarded)
            {
                int current = EffectiveQuestNo(rows);
                CmsMainQuestRow next = FindQuestRow(rows, current + 1);
                if (next == null)
                {
                    // 순번 불변식 방어 — current 보다 큰 첫 행 (서버 Arr-fallback 미러).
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

            // (c) ready→in_progress 정규화 (메모리 보정만).
            if (!model.Rewarded && model.State == EQuestState.Ready)
            {
                CmsMainQuestRow currentRow = FindQuestRow(rows, EffectiveQuestNo(rows));
                if (currentRow != null && currentRow.PrevStartDialogueNo == 0)
                {
                    model.ApplyAccept();
                }
            }
        }
    }
}
#endif
