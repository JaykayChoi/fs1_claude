package wtrack

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#LocalTrackWorld — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/TrackAccumulator.cs#TrackAccumulator — change both sides

import (
	"math"

	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
)

// 서버 기동 시 1회 호출 (lobbyd.go) — play track 키 집합을 CMS 에서 빌드한다.
// 누락 시 모든 play track 적립이 조용히 no-op 이 된다.
func Init() {
	// cms.MainQuestArr[0] is dereferenced at request time in several main-quest
	// paths; an empty main_quest sheet would 500 every user. cms.Init runs before
	// wtrack.Init in lobbyd.go, so fail boot loudly here instead.
	if len(cms.MainQuestArr) == 0 {
		zapper.Fatal("main_quest sheet is empty — at least one main quest is required")
	}

	buildPlayTrackKeys()

	zapper.Info("Initialized track")
}

func GetTrack(userId cms.FUserId, s *session.FSession) (*genv.FTrack, error) {
	myTrack := genv.NewTrack()

	// FS1: festival/event/pass/quest/day mission/hunt/achievement 로드 미복원. 복원 시 주석 해제.

	if err := wdb.GetPlayTracks(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		return nil, err
	}

	return myTrack, nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#AccumulateToDiff — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/TrackAccumulator.cs#TrackAccumulator — change both sides
// 적립형 트래킹의 단일 진입점. 행동(아이템 획득 등) 발생 시 각 적립 대상에 diff 를 쌓는다.
// 호출 측 계약: 적립을 호출하는 모든 mutation 은 ValidateStoreComplete 게이트라
// (IsComplete = track/status 가 Track 을 로드한 뒤 latch) Track 이 항상 로드돼 있다.
func AccumulateToDiff(s genv.ISession, trackingType cms.ETrackingType, addCnt int,
	cond1Target, cond2Target int, trackDiff *genv.FTrackDiff) {

	if !cms.IsAccumulatingTrackingType(trackingType) {
		// 구현 실수 — abort. 계속 진행하면 현재 퀘스트가 우연히 같은 current-state
		// 타입일 때 TrackingType 일치 체크를 통과해 카운트가 잘못 적립된다
		// (current-state 타입의 진행도는 보상 시점에 현재 상태로 판정하는 것이지
		// 적립이 아니다).
		zapper.Error("Attempted to accumulate a non-accumulating trackingType",
			"TrackingType", trackingType.String())
		return
	}

	// FS1: job quest/festival/pass/quest group/hunt/achievement 적립 미복원

	accumulateToPlayTrackDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)

	accumulateToMainQuestDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#ApplyTrackDiff — change both sides
func ApplyTrackDiff(s *session.FSession, diff *genv.FTrackDiff) {
	// FS1: festival/quest/pass/quest group/hunt/achievement apply 미복원
	applyPlayTrackDiff(s, diff)
	applyMainQuestDiff(s, diff)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#GetNonAccumulatingValue — change both sides
// GetNonAccumulatingValue — 비적립형(current-state) 트래킹 타입의 현재 완료 값을 계산하는 track
// 도메인 공유 프리미티브. 메인퀘 전용이 아니다: 오늘은 IsMainQuestCompleted(main_quest.go)만
// 호출하지만, 향후 업적/다른 퀘스트 시스템도 (trackingType, cond1, cond2) 로 현재 상태 완료값을
// 얻기 위해 호출한다 — 그래서 특정 서브도메인(main_quest/play_track)이 아닌 track 패키지 최상위
// (track.go)에 둔다. 적립형(GetItem)이 저장된 count 를 쓰는 것과 달리, 완료 시점의 실 상태
// (인벤/시설 등)에서 값을 직접 읽는다. japchae UTrackStore::GetNonAccumulatingValue 포팅 —
// 서버(Go)와 클라(C# TrackStore.GetNonAccumulatingValue)가 같은 이름·switch 형태를 의도적으로
// 공유한다(언어가 달라 코드 공유는 불가, 형태만 일치). 서버는 ValidateStoreComplete 이후
// 호출되므로 Store 는 로드돼 있다(방어적으로 nil→0).
//
// 미러 위치 divergence(의도적·임시): C# 두 미러(LocalTrackWorld.cs / TrackStore.cs)는 아직 이
// 함수를 메인퀘 완료 판정 옆에 둔다 — 각 트리에 2번째 호출자가 아직 없어서다. go 만 먼저 이
// track.go 로 분리했다. 각 미러도 자기 트리에 2번째 호출자(업적 등)가 생기면 중립 위치로 함께
// 옮긴다. serverparity CI 는 파일-쌍 단위라 이 divergence 를 잡지 않으므로 여기에 명시한다.
//
// HasItem/PlaceFacility/Production/ArrivePort/HasCargo/ExpandTile 은 현재 상태에서 값을 계산한다.
// (ExpandTile = 공관 확장 횟수 users.homestead_expansion_count.) EnterInn/EnterAuction 은
// 입장(뷰 오픈) 이벤트성이라 서버는 항상 1(아래 주석 참고). 값을 새로 구현하면 여기에만 추가하면
// IsMainQuestCompleted 와 클라 진행도 표시가 함께 동작한다. cond2 는 타입별 보조 파라미터다
// (HasCargo=fleet_idx; 그 외 미사용, 향후 범위/등급 판정용으로 유지).
func GetNonAccumulatingValue(s genv.ISession, trackingType cms.ETrackingType,
	cond1, cond2 int32) int {

	switch trackingType {
	case cms.TrackingTypeHasItem:
		// current-state: owned amount of item cond1. Default/Goods/Material items live in
		// the inventory (MapByItemNo). Crew-type and Facility-type items do NOT — the grant
		// pipeline (witem.finalizeFacilityOrCrewActionInc) routes them to Store().Crew /
		// Store().Facility, so resolve those via the cms item backref (always slot [0]; a
		// backref is a slice but a crew/facility item maps to exactly one crew/facility no).
		// Mirrors the ownership count the cap base uses at witem/item.go.
		//
		// Mirror-alignment note: the SERVER reads the RAW backref slices row.FacilityNo /
		// row.CrewNo; BOTH clients read the RESOLVED row lists CmsItemRow.FacilityNoRows[0].No
		// / .CrewNoRows[0].No (the client has no raw int backref). Keep the three mirrors
		// aligned by SEMANTICS (facility = all-owned count; crew = 0/1 ownership), not field shape.
		row, rowOk := cms.Item[cms.FItemNo(cond1)]
		switch {
		case rowOk && cms.IsFacilityType(row.ItemType):
			// owned facilities of FacilityNo[0] (ANY state — ownership, not placement; that
			// is PlaceFacility's job). Empty backref slice ⇒ 0 (unmapped CMS data, G-12).
			myFacility := s.Store().Facility
			if myFacility == nil || len(row.FacilityNo) == 0 {
				return 0
			}
			return len(myFacility.MapByFacilityNo[row.FacilityNo[0]])
		case rowOk && cms.IsCrewType(row.ItemType):
			// 1 if crew CrewNo[0] is owned (existence in the crew map), else 0.
			myCrew := s.Store().Crew
			if myCrew == nil || len(row.CrewNo) == 0 {
				return 0
			}
			if _, owned := myCrew.Map[row.CrewNo[0]]; owned {
				return 1
			}
			return 0
		default:
			// Default/Goods/Material/etc. — and any item with no CMS row — use the existing
			// inventory path (unchanged behavior; mirrors the client's `row != null &&
			// IsXxxType` fall-through to the inventory amount).
			myInven := s.Store().Inven
			if myInven == nil {
				return 0
			}
			if ig, ok := myInven.MapByItemNo[cms.FItemNo(cond1)]; ok {
				return ig.GetAmount()
			}
			return 0
		}

	case cms.TrackingTypePlaceFacility:
		// current-state: 배치된(state>=Placed) 시설 중 facility_no==ConditionValue1 개수.
		myFacility := s.Store().Facility
		if myFacility == nil {
			return 0
		}
		placed := 0
		for _, f := range myFacility.MapByFacilityNo[cms.FFacilityNo(cond1)] {
			if f.State >= cms.FacilityStatePlaced {
				placed++
			}
		}
		return placed

	case cms.TrackingTypeProduction:
		// current-state: count facilities running recipe cond1 with a crew assigned.
		// ProductionNo == cond1 already implies a valid running recipe; AssignedCrewNo != 0
		// is the "has a crew" half of the producing definition. No extra State/ProducingStartTime
		// check. AssignedCrewNo is DERIVED in memory by wfacility.DeriveAssignedCrew (never
		// persisted) — callers are behind ValidateStoreComplete so it is populated. Iterate the
		// FLAT MapByFacilityId (all facilities), not the per-no bucket map.
		myFacility := s.Store().Facility
		if myFacility == nil {
			return 0
		}
		producing := 0
		for _, f := range myFacility.MapByFacilityId {
			if f.ProductionNo == cms.FProductionNo(cond1) && f.AssignedCrewNo != 0 {
				producing++
			}
		}
		return producing

	case cms.TrackingTypeArrivePort:
		// current-state: 1 if FirstFleet is docked at cms port cond1 (stationary + within
		// enter distance), else 0. Reuses the SAME dock gate trade/buy applies
		// (wfleet.IsFleetDockedAtPort). Port lookup is the cms.Port map (CmsEx rule: no raw
		// XxxArr scan). FirstFleet nil or unknown port → 0 (incomplete).
		port, ok := cms.Port[cms.FPortNo(cond1)]
		if !ok {
			return 0
		}
		if wfleet.IsFleetDockedAtPort(wfleet.FirstFleet(s.Store()), port) {
			return 1
		}
		return 0

	case cms.TrackingTypeHasCargo:
		// current-state: amount of item cond1 in the cargo of the fleet at INDEX cond2 (NOT
		// FirstFleet). Missing fleet index → 0. int64 cargo amount is clamped to int (QuestCount
		// is int; a >MaxInt holding would wrap negative and misread as incomplete) — mirrors the
		// HasItem clamp.
		myFleet := s.Store().Fleet
		if myFleet == nil {
			return 0
		}
		fleet, ok := myFleet.MapByIdx[cms.FDefaultFleetNo(cond2)]
		if !ok {
			return 0
		}
		amount := genv.CargoAmountByNo(fleet.Cargo, cms.FItemNo(cond1))
		if amount > int64(math.MaxInt) {
			return math.MaxInt
		}
		return int(amount)

	case cms.TrackingTypeExpandTile:
		// current-state: 공관 소유지 확장 횟수 (rdb users.homestead_expansion_count). 상태형이므로
		// 저장된 quest count 가 아니라 유저 store 의 현재 확장 횟수를 그대로 완료 값으로 돌려준다.
		// cond1/cond2 는 미사용(EnterInn 과 동일) — 목표치는 QuestCount 가 담는다. User store 는
		// ValidateStoreComplete 게이트 이후라 로드돼 있으나, 다른 케이스와 같은 방어(nil→0)를 둔다.
		myUser := s.Store().User
		if myUser == nil {
			return 0
		}
		return myUser.HomesteadExpansionCount

	case cms.TrackingTypeEnterInn, cms.TrackingTypeEnterAuction:
		// 여관/거래소 입장은 "입장"(뷰 오픈) 자체가 완료 조건인 이벤트성 — 영속 카운트가 없으므로
		// 서버는 항상 충족(1)으로 본다. 보상이 없는 auto-finish 퀘스트라 악용 여지가 없고,
		// complete 를 호출하는 시점(입장 이벤트)은 클라가 판단한다. 클라 TrackStore.
		// GetNonAccumulatingValue 는 뷰 오픈 여부(Inn/Auction HUD)를 pull 해 1/0 을 돌려주므로,
		// 서버는 클라가 보낸 complete 요청을 항상 1 로 완료 처리하면 된다.
		return 1
	}
	return 0
}

// GetItem 적립은 더 이상 별도 함수(AccumulateGetItems)가 아니다 — 단일 트랜잭션 규칙(GO_RULE.md)에
// 따라 각 획득 write API 가 직접 trackDiff 를 만들어(genv.NewTrackDiff + AccumulateToDiff 루프)
// 자신의 wdb.Save* 동일 tx 에 동봉(saveTrackDiffBatch)하고, tx 성공 후 ApplyTrackDiff 로 메모리에
// 반영한 뒤 응답에 TrackDiff 를 싣는다. 예전의 "본 tx 커밋 후 별도 tx 로 적립" 방식은 제거됐다.
//
// 호출부(획득 mutation)는 전부 ValidateStoreComplete 게이트라 Track 이 항상 로드돼 있다.
// play track 은 여전히 tx 에 쓰지 않고 지연 flush(FTrack.FlushDirty) 된다 — main_quests 만 tx 동봉.

// FS1: 이하 미복원 japchae 코드 (quest group/acc reward/day mission 등).
// 복원 시 reference/old_japchae/go/lobbyd/world/wtrack/track.go 참조.
