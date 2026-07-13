package wtrack

// MainQuest/play track 순수 로직 테스트 — DB/HTTP 없이 fake CMS 행 + fake 세션으로
// 적립 매트릭스를 검증한다. CMS 전역을 교체하므로 t.Parallel 금지.

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"testing"
	"time"
)

// fakeSession — 순수 로직 경로는 genv.ISession 중 Store() 만 사용한다.
// 그 외 메서드가 호출되면 embedded nil 인터페이스가 패닉해 즉시 드러난다.
type fakeSession struct {
	genv.ISession
	store *genv.FStore
}

func (this *fakeSession) Store() *genv.FStore { return this.store }

func newFakeSession() *fakeSession {
	store := genv.NewStore()
	store.Track = genv.NewTrack()
	return &fakeSession{store: store}
}

// withFakeMainQuestRows — cms.MainQuest/MainQuestArr 전역과 play track 키 집합을
// 테스트 행으로 교체하고 종료 시 원복한다.
func withFakeMainQuestRows(t *testing.T, rows []*cms.FMainQuestRow, fn func()) {
	t.Helper()

	oldMap, oldArr, oldKeys := cms.MainQuest, cms.MainQuestArr, gPlayTrackKeys

	newMap := make(cms.FMainQuestTable, len(rows))
	for _, row := range rows {
		newMap[row.No] = row
	}
	cms.MainQuest = newMap
	cms.MainQuestArr = rows
	buildPlayTrackKeys()

	defer func() {
		cms.MainQuest = oldMap
		cms.MainQuestArr = oldArr
		gPlayTrackKeys = oldKeys
	}()

	fn()
}

func getItemRow(no int, cond1 int32, questCount int32, usePlayTrack bool) *cms.FMainQuestRow {
	return &cms.FMainQuestRow{
		No:              cms.FMainQuestNo(no),
		TrackingType:    cms.TrackingTypeGetItem,
		ConditionValue1: cond1,
		QuestCount:      questCount,
		UsePlayTrack:    usePlayTrack,
	}
}

func TestIsConditionMet(t *testing.T) {
	// GetItem: cond1(ItemNo) 정확 일치
	if !genv.IsConditionMet(cms.TrackingTypeGetItem, 100, 0, 100, 0) {
		t.Fatal("GetItem exact match should be true")
	}
	if genv.IsConditionMet(cms.TrackingTypeGetItem, 100, 0, 101, 0) {
		t.Fatal("GetItem mismatch should be false")
	}
	// GetItem 은 cond2 를 무시한다
	if !genv.IsConditionMet(cms.TrackingTypeGetItem, 100, 999, 100, 0) {
		t.Fatal("GetItem should ignore cond2")
	}

	// min/max 형태 (current-state 타입의 범용 분기)
	if !genv.IsConditionMet(cms.TrackingTypeHasItem, 5, 0, 10, 0) {
		t.Fatal("min-form: 10 >= 5 should be true")
	}
	if genv.IsConditionMet(cms.TrackingTypeHasItem, 5, 0, 3, 0) {
		t.Fatal("min-form: 3 < 5 should be false")
	}
	if genv.IsConditionMet(cms.TrackingTypeProduction, 5, 8, 9, 0) {
		t.Fatal("min/max-form: 9 > max 8 should be false")
	}
}

func TestAccumulateToMainQuestDiff(t *testing.T) {
	const goldNo = int32(100)

	row1 := getItemRow(1, goldNo, 5, false)
	withFakeMainQuestRows(t, []*cms.FMainQuestRow{row1}, func() {
		// 기본 적립: cond 일치 → diff 에 Row + 누적 카운트
		s := newFakeSession()
		diff := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff)
		if diff.MainQuest.Row != row1 || diff.MainQuest.Count != 3 {
			t.Fatalf("expected diff count 3 on row1, got row=%v count=%d",
				diff.MainQuest.Row, diff.MainQuest.Count)
		}

		// 같은 diff 에 추가 적립: diff 의 oldCount 에서 이어서 + QuestCount 캡
		accumulateToMainQuestDiff(s, cms.TrackingTypeGetItem, 10, int(goldNo), 0, diff)
		if diff.MainQuest.Count != 5 {
			t.Fatalf("expected cap at QuestCount 5, got %d", diff.MainQuest.Count)
		}

		// 조건 불일치(다른 아이템) → 적립 없음
		s2 := newFakeSession()
		diff2 := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s2, cms.TrackingTypeGetItem, 3, int(goldNo)+1, 0, diff2)
		if diff2.MainQuest.Row != nil {
			t.Fatal("condition mismatch should not accumulate")
		}

		// Rewarded 상태 → 적립 없음
		s3 := newFakeSession()
		s3.store.Track.MainQuest.Rewarded = true
		diff3 := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s3, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff3)
		if diff3.MainQuest.Row != nil {
			t.Fatal("rewarded quest should not accumulate")
		}

		// 스토어에 이미 진행도가 있으면 그 값에서 이어서
		s4 := newFakeSession()
		s4.store.Track.MainQuest.Row = row1
		s4.store.Track.MainQuest.Count = 4
		diff4 := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s4, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff4)
		if diff4.MainQuest.Count != 5 {
			t.Fatalf("expected store count 4 + 3 capped to 5, got %d", diff4.MainQuest.Count)
		}
	})

	// 타입 불일치: 현재 퀘스트가 current-state(Production) 면 GetItem 훅은 적립하지 않음
	prodRow := &cms.FMainQuestRow{
		No: 1, TrackingType: cms.TrackingTypeProduction, ConditionValue1: goldNo, QuestCount: 5,
	}
	withFakeMainQuestRows(t, []*cms.FMainQuestRow{prodRow}, func() {
		s := newFakeSession()
		diff := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff)
		if diff.MainQuest.Row != nil {
			t.Fatal("tracking-type mismatch should not accumulate")
		}
	})

	// UsePlayTrack 퀘스트는 자체 카운트를 적립하지 않음 (play track 에서 읽음)
	uptRow := getItemRow(1, goldNo, 5, true)
	withFakeMainQuestRows(t, []*cms.FMainQuestRow{uptRow}, func() {
		s := newFakeSession()
		diff := genv.NewTrackDiff()
		accumulateToMainQuestDiff(s, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff)
		if diff.MainQuest.Row != nil {
			t.Fatal("UsePlayTrack quest should not accumulate own count")
		}
	})
}

// IsMainQuestCompleted 의 타입별 완료 판정 분기를 fake session 으로 직접 검증한다.
// (IsMainQuestCompleted 는 Store() 만 쓰므로 genv.ISession 으로 받아 단위 테스트 가능.)
func TestIsMainQuestCompleted(t *testing.T) {
	const cond1 = int32(100)
	const questCount = int32(2)

	withRow := func(tt cms.ETrackingType) *fakeSession {
		s := newFakeSession()
		s.store.Track.MainQuest.Row = &cms.FMainQuestRow{
			No: 1, TrackingType: tt, ConditionValue1: cond1, QuestCount: questCount,
		}
		return s
	}

	// 적립형(GetItem): 저장 count 로 판정.
	t.Run("GetItem by count", func(t *testing.T) {
		s := withRow(cms.TrackingTypeGetItem)
		s.store.Track.MainQuest.Count = 1
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("count 1 < 2 should be incomplete")
		}
		s.store.Track.MainQuest.Count = 2
		if IsMainQuestCompleted(s) != nil {
			t.Fatal("count 2 >= 2 should be complete")
		}
	})

	// current-state(HasItem): 실 인벤토리 수량으로 판정 — 저장 count 는 무시.
	t.Run("HasItem by live inventory, count ignored", func(t *testing.T) {
		s := withRow(cms.TrackingTypeHasItem)
		s.store.Track.MainQuest.Count = 999 // current-state 는 count 무시
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("nil inventory should reject (InvalidState)")
		}
		s.store.Inven = genv.NewInventory()
		s.store.Inven.MapByItemNo[cms.FItemNo(cond1)] = &genv.FStackItem{Amount: 1}
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("inventory 1 < 2 should be incomplete (count 999 must be ignored)")
		}
		s.store.Inven.MapByItemNo[cms.FItemNo(cond1)] = &genv.FStackItem{Amount: 2}
		if IsMainQuestCompleted(s) != nil {
			t.Fatal("inventory 2 >= 2 should be complete")
		}
	})

	// current-state(PlaceFacility): facility_no==cond1 && state>=Placed 인 시설 수로 판정.
	t.Run("PlaceFacility counts placed facilities of the type", func(t *testing.T) {
		s := withRow(cms.TrackingTypePlaceFacility)
		s.store.Track.MainQuest.Count = 999 // 무시
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("nil facility store should reject (InvalidState)")
		}
		s.store.Facility = genv.NewFacility()
		// 대상 타입 1개 배치(count) + 대상 타입 인벤토리(제외) + 다른 타입 배치(제외).
		s.store.Facility.Add(&genv.FFacilityItem{Id: 1, No: cms.FFacilityNo(cond1), State: cms.FacilityStatePlaced})
		s.store.Facility.Add(&genv.FFacilityItem{Id: 2, No: cms.FFacilityNo(cond1), State: cms.FacilityStateInventory})
		s.store.Facility.Add(&genv.FFacilityItem{Id: 3, No: cms.FFacilityNo(cond1 + 1), State: cms.FacilityStatePlaced})
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("1 placed of type < 2 should be incomplete (inventory + other-type excluded)")
		}
		s.store.Facility.Add(&genv.FFacilityItem{Id: 4, No: cms.FFacilityNo(cond1), State: cms.FacilityStatePlaced})
		if IsMainQuestCompleted(s) != nil {
			t.Fatal("2 placed of type >= 2 should be complete")
		}
	})

	// current-state(Production): producing_no==cond1 && assigned_crew_no!=0 인 시설 수로 판정.
	t.Run("Production counts crewed facilities of the recipe", func(t *testing.T) {
		s := withRow(cms.TrackingTypeProduction)
		s.store.Track.MainQuest.Count = 999 // current-state 는 count 무시
		s.store.Facility = genv.NewFacility()
		// 대상 레시피 + 크루 배정(count) ×1.
		s.store.Facility.Add(&genv.FFacilityItem{Id: 1, ProductionNo: cms.FProductionNo(cond1), AssignedCrewNo: 7})
		// 대상 레시피지만 크루 미배정(제외).
		s.store.Facility.Add(&genv.FFacilityItem{Id: 2, ProductionNo: cms.FProductionNo(cond1), AssignedCrewNo: 0})
		// 다른 레시피 + 크루 배정(제외).
		s.store.Facility.Add(&genv.FFacilityItem{Id: 3, ProductionNo: cms.FProductionNo(cond1 + 1), AssignedCrewNo: 8})
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("1 crewed of recipe < 2 should be incomplete (uncrewed + other-recipe excluded)")
		}
		s.store.Facility.Add(&genv.FFacilityItem{Id: 4, ProductionNo: cms.FProductionNo(cond1), AssignedCrewNo: 9})
		if IsMainQuestCompleted(s) != nil {
			t.Fatal("2 crewed of recipe >= 2 should be complete")
		}
	})

	// 이미 보상받은 퀘스트는 완료 판정 이전에 거부.
	t.Run("rewarded quest rejects", func(t *testing.T) {
		s := withRow(cms.TrackingTypeGetItem)
		s.store.Track.MainQuest.Count = 999
		s.store.Track.MainQuest.Rewarded = true
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("rewarded quest should reject")
		}
	})
}

func TestBuildPlayTrackKeys(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		getItemRow(1, 100, 5, true),  // 대상: GetItem(적립형) + UsePlayTrack
		getItemRow(2, 150, 5, false), // 제외: UsePlayTrack=false
		{No: 3, TrackingType: cms.TrackingTypeHasItem, ConditionValue1: 170,
			QuestCount: 5, UsePlayTrack: true}, // 제외: current-state 타입
		getItemRow(4, 200, 5, true), // 대상: 미래 퀘스트도 포함 (사전 적립)
	}
	withFakeMainQuestRows(t, rows, func() {
		keys := GetPlayTrackKeys(cms.TrackingTypeGetItem)
		if len(keys) != 2 {
			t.Fatalf("expected 2 GetItem play track keys, got %v", keys)
		}
		found := map[string]bool{}
		for _, k := range keys {
			found[k] = true
		}
		if !found["100:0"] || !found["200:0"] {
			t.Fatalf("expected cond keys 100:0 and 200:0, got %v", keys)
		}

		if GetPlayTrackKeys(cms.TrackingTypeHasItem) != nil {
			t.Fatal("current-state type should have no play track keys")
		}
	})
}

func TestAccumulateToPlayTrackDiff(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		getItemRow(1, 100, 5, true),
		getItemRow(2, 200, 5, true), // 미래 퀘스트 — 사전 적립 대상
	}
	withFakeMainQuestRows(t, rows, func() {
		s := newFakeSession()

		// 아이템 100 획득 → 키 "2:100:0" 만 적립 (200 키는 조건 불일치)
		diff := genv.NewTrackDiff()
		accumulateToPlayTrackDiff(s, cms.TrackingTypeGetItem, 2, 100, 0, diff)
		key100 := GetPlayTrackKey(cms.TrackingTypeGetItem, 100, 0)
		if diff.PlayTracks[key100] != 2 {
			t.Fatalf("expected play track %s = 2, got %v", key100, diff.PlayTracks)
		}
		if len(diff.PlayTracks) != 1 {
			t.Fatalf("expected exactly 1 key accumulated, got %v", diff.PlayTracks)
		}

		// 같은 diff 에 추가 적립 → 누적
		accumulateToPlayTrackDiff(s, cms.TrackingTypeGetItem, 3, 100, 0, diff)
		if diff.PlayTracks[key100] != 5 {
			t.Fatalf("expected accumulated 5, got %d", diff.PlayTracks[key100])
		}

		// 미래 퀘스트의 아이템 200 → 키 "2:200:0" 사전 적립
		accumulateToPlayTrackDiff(s, cms.TrackingTypeGetItem, 7, 200, 0, diff)
		key200 := GetPlayTrackKey(cms.TrackingTypeGetItem, 200, 0)
		if diff.PlayTracks[key200] != 7 {
			t.Fatalf("expected future-quest pre-accumulation 7, got %d", diff.PlayTracks[key200])
		}

		// apply → 스토어 반영 + dirty flag
		applyPlayTrackDiff(s, diff)
		if !s.store.Track.PlayTrackDirtyFlag {
			t.Fatal("apply should set dirty flag")
		}
		if s.store.Track.PlayTracks[key100] != 5 || s.store.Track.PlayTracks[key200] != 7 {
			t.Fatalf("apply mismatch: %v", s.store.Track.PlayTracks)
		}

		// 스토어에 값이 있는 상태에서 새 diff 적립 → 스토어 값에서 이어서
		diff2 := genv.NewTrackDiff()
		accumulateToPlayTrackDiff(s, cms.TrackingTypeGetItem, 1, 100, 0, diff2)
		if diff2.PlayTracks[key100] != 6 {
			t.Fatalf("expected store 5 + 1 = 6, got %d", diff2.PlayTracks[key100])
		}
	})
}

// TestAccumulateToDiffArgOrder — R4 회귀 가드.
//
// AccumulateToDiff(s, trackingType, addCnt, cond1Target, cond2Target, diff) 의 인자
// 순서를 가드한다. japchae 는 이 매핑이 어긋나(addCnt←Cond1, cond1←Cond2, cond2←Added)
// 항상 잘못된 값을 적립했다. addCnt(=3) 가 적립 카운트로, cond1Target(=ItemNo) 이 조건으로
// 매핑되는지 검증한다.
func TestAccumulateToDiffArgOrder(t *testing.T) {
	const goldNo = int32(100)
	row1 := getItemRow(1, goldNo, 5, false)
	withFakeMainQuestRows(t, []*cms.FMainQuestRow{row1}, func() {
		s := newFakeSession()

		diff := genv.NewTrackDiff()
		// addCnt=3 (지급량), cond1Target=goldNo (조건 ItemNo).
		AccumulateToDiff(s, cms.TrackingTypeGetItem, 3, int(goldNo), 0, diff)

		// addCnt 가 올바르게 매핑되면 count == 3, 조건(cond1) 일치로 row1 적립.
		if diff.MainQuest.Row != row1 || diff.MainQuest.Count != 3 {
			t.Fatalf("R4: expected addCnt→count 3 on row1, got row=%v count=%d",
				diff.MainQuest.Row, diff.MainQuest.Count)
		}

		// 조건이 다른 아이템(Cond1 불일치)이면 적립되지 않아야 한다 — Cond1 이 정말
		// 조건 인자로 쓰였는지 교차 확인.
		s2 := newFakeSession()
		diff2 := genv.NewTrackDiff()
		AccumulateToDiff(s2, cms.TrackingTypeGetItem, 3, int(goldNo)+1, 0, diff2)
		if diff2.MainQuest.Row != nil {
			t.Fatal("R4: Cond1 mismatch must not accumulate (cond1 used as condition)")
		}
	})
}

// TestGetNonAccumulatingValueDefensiveEmpty — 빈 스토어(시설/함대/크루/인벤 nil)에서 각
// current-state 타입은 방어적으로 0 을 반환해야 한다(패닉 금지). EnterInn 은 입장=완료라 항상 1.
// 실데이터 기반 양성 판정은 TestGetNonAccumulatingValue{Production,ArrivePort,HasCargo,HasItem*}.
func TestGetNonAccumulatingValueDefensiveEmpty(t *testing.T) {
	s := newFakeSession()
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeEnterInn, 0, 0); v != 1 {
		t.Errorf("GetNonAccumulatingValue(EnterInn) = %d, want 1 (입장=완료)", v)
	}
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeEnterAuction, 0, 0); v != 1 {
		t.Errorf("GetNonAccumulatingValue(EnterAuction) = %d, want 1 (입장=완료)", v)
	}
	emptyZero := []cms.ETrackingType{
		cms.TrackingTypeProduction,
		cms.TrackingTypeArrivePort,
		cms.TrackingTypeHasCargo,
		cms.TrackingTypeHasItem,
	}
	for _, tt := range emptyZero {
		if v := GetNonAccumulatingValue(s, tt, 0, 0); v != 0 {
			t.Errorf("GetNonAccumulatingValue(%v) on empty store = %d, want 0 (nil-guard)", tt, v)
		}
	}
}

// TestAutoFinishEnterInnCompletes — auto-finish EnterInn 퀘스트(QuestCount=1)는 서버에서 즉시
// 완료된다(value 1 >= 1). 재분류(EnterInn=비적립형)로 IsMainQuestCompleted 가 적립형 Count
// 분기가 아니라 GetNonAccumulatingValue 분기로 가는지도 함께 가드한다.
func TestAutoFinishEnterInnCompletes(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeEnterInn, QuestCount: 1, IsAutoFinishOnComplete: true},
	}
	withFakeMainQuestRows(t, rows, func() {
		s := newFakeSession()
		s.Store().Track.MainQuest.Row = rows[0]
		s.Store().Track.MainQuest.State = cms.QuestStateInProgress

		if cms.IsAccumulatingTrackingType(cms.TrackingTypeEnterInn) {
			t.Fatal("EnterInn must be non-accumulating after reclassification")
		}
		if err := IsMainQuestCompleted(s); err != nil {
			t.Fatalf("EnterInn auto-finish quest must be complete (value 1 >= QuestCount 1), got %v", err)
		}
	})
}

// TestAutoFinishEnterAuctionCompletes — auto-finish EnterAuction 퀘스트(QuestCount=1)는 서버에서
// 즉시 완료된다(value 1 >= 1). EnterInn 과 동형(입장=완료 이벤트성, 비적립형) — 거래소 HUD 를
// 연 클라가 complete 요청을 보내면 서버는 항상 1 로 완료 처리한다.
func TestAutoFinishEnterAuctionCompletes(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeEnterAuction, QuestCount: 1, IsAutoFinishOnComplete: true},
	}
	withFakeMainQuestRows(t, rows, func() {
		s := newFakeSession()
		s.Store().Track.MainQuest.Row = rows[0]
		s.Store().Track.MainQuest.State = cms.QuestStateInProgress

		if cms.IsAccumulatingTrackingType(cms.TrackingTypeEnterAuction) {
			t.Fatal("EnterAuction must be non-accumulating")
		}
		if err := IsMainQuestCompleted(s); err != nil {
			t.Fatalf("EnterAuction auto-finish quest must be complete (value 1 >= QuestCount 1), got %v", err)
		}
	})
}

// TestAutoFinishArrivePortNoFleetStaysIncomplete — auto-finish ArrivePort 퀘스트는 정박한
// FirstFleet 이 없으면(값 0) 미완료를 유지한다. 정박 시 완료되는 양성 경로는
// TestGetNonAccumulatingValueArrivePort 가 가드한다.
func TestAutoFinishArrivePortNoFleetStaysIncomplete(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeArrivePort, ConditionValue1: 1, QuestCount: 1, IsAutoFinishOnComplete: true},
	}
	withFakeMainQuestRows(t, rows, func() {
		s := newFakeSession()
		s.Store().Track.MainQuest.Row = rows[0]
		s.Store().Track.MainQuest.State = cms.QuestStateInProgress

		if err := IsMainQuestCompleted(s); err == nil {
			t.Fatal("ArrivePort auto-finish quest with no docked fleet (value 0 < QuestCount 1) must be incomplete")
		}
	})
}

// withCmsTables — cms.Item/Port/DefaultFleetArr 전역을 테스트 값으로 교체하고 복원한다.
// nil 인자는 해당 전역을 건드리지 않는다. CMS 전역을 만지므로 t.Parallel 금지(파일 상단 주석).
func withCmsTables(t *testing.T, items cms.FItemTable, ports cms.FPortTable,
	fleets cms.FDefaultFleetArr, fn func()) {
	t.Helper()
	oldItem, oldPort, oldFleet := cms.Item, cms.Port, cms.DefaultFleetArr
	if items != nil {
		cms.Item = items
	}
	if ports != nil {
		cms.Port = ports
	}
	if fleets != nil {
		cms.DefaultFleetArr = fleets
	}
	defer func() {
		cms.Item = oldItem
		cms.Port = oldPort
		cms.DefaultFleetArr = oldFleet
	}()
	fn()
}

// TestGetNonAccumulatingValueProduction — producing_no==cond1 AND assigned_crew_no!=0 인
// 시설 수. 크루 미배정/다른 레시피는 제외. nil 시설 스토어는 0.
func TestGetNonAccumulatingValueProduction(t *testing.T) {
	const recipe = int32(500)

	// nil 시설 스토어 → 0 (방어).
	s0 := newFakeSession()
	if v := GetNonAccumulatingValue(s0, cms.TrackingTypeProduction, recipe, 0); v != 0 {
		t.Fatalf("nil facility store: got %d, want 0", v)
	}

	s := newFakeSession()
	s.store.Facility = genv.NewFacility()
	s.store.Facility.Add(&genv.FFacilityItem{Id: 1, ProductionNo: cms.FProductionNo(recipe), AssignedCrewNo: 7}) // count
	s.store.Facility.Add(&genv.FFacilityItem{Id: 2, ProductionNo: cms.FProductionNo(recipe), AssignedCrewNo: 8}) // count
	s.store.Facility.Add(&genv.FFacilityItem{Id: 3, ProductionNo: cms.FProductionNo(recipe), AssignedCrewNo: 0}) // 크루 미배정 제외
	s.store.Facility.Add(&genv.FFacilityItem{Id: 4, ProductionNo: cms.FProductionNo(recipe + 1), AssignedCrewNo: 9}) // 다른 레시피 제외

	if v := GetNonAccumulatingValue(s, cms.TrackingTypeProduction, recipe, 0); v != 2 {
		t.Fatalf("Production count: got %d, want 2 (2 crewed of recipe; uncrewed+other excluded)", v)
	}
	// 일치 시설 없음 → 0.
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeProduction, recipe+99, 0); v != 0 {
		t.Fatalf("Production no-match: got %d, want 0", v)
	}
}

// TestGetNonAccumulatingValueArrivePort — FirstFleet 이 cms port cond1 에 정박이면 1, 아니면 0.
// trade/buy 와 동일 게이트(정지+정박거리). 이동/원거리/없는포트/함대없음은 0.
func TestGetNonAccumulatingValueArrivePort(t *testing.T) {
	const portNo = int32(11)
	const fleetIdx = cms.FDefaultFleetNo(1)
	ports := cms.FPortTable{cms.FPortNo(portNo): &cms.FPortRow{No: cms.FPortNo(portNo), PosX: 100, PosY: 100}}
	fleets := cms.FDefaultFleetArr{&cms.FDefaultFleetRow{No: fleetIdx}}

	withCmsTables(t, nil, ports, fleets, func() {
		// 정박(정지 + 마커 위치) → 1.
		s := newFakeSession()
		s.store.Fleet = genv.NewFleet()
		s.store.Fleet.Add(&genv.FFleetItem{Idx: fleetIdx, PosX: 100, PosY: 100, TargetPosX: 100, TargetPosY: 100})
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeArrivePort, portNo, 0); v != 1 {
			t.Fatalf("docked FirstFleet: got %d, want 1", v)
		}

		// 이동 중(MoveStartTime set, pos!=target) → 0.
		s.store.Fleet.MapByIdx[fleetIdx] = &genv.FFleetItem{Idx: fleetIdx, PosX: 100, PosY: 100,
			TargetPosX: 200, TargetPosY: 200, MoveStartTime: time.Now()}
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeArrivePort, portNo, 0); v != 0 {
			t.Fatalf("moving FirstFleet: got %d, want 0", v)
		}

		// 정지지만 원거리 → 0.
		s.store.Fleet.MapByIdx[fleetIdx] = &genv.FFleetItem{Idx: fleetIdx, PosX: 200, PosY: 200,
			TargetPosX: 200, TargetPosY: 200}
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeArrivePort, portNo, 0); v != 0 {
			t.Fatalf("far FirstFleet: got %d, want 0", v)
		}

		// 없는 포트 번호 → 0.
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeArrivePort, portNo+999, 0); v != 0 {
			t.Fatalf("unknown port: got %d, want 0", v)
		}

		// 함대 미존재(FirstFleet nil) → 0.
		s.store.Fleet = genv.NewFleet()
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeArrivePort, portNo, 0); v != 0 {
			t.Fatalf("no fleet: got %d, want 0", v)
		}
	})
}

// TestGetNonAccumulatingValueHasCargo — cond2 fleet_idx 의 cargo 에서 cms item cond1 수량.
// cond2 가 함대를 정확히 선택하는지, 없는 함대/없는 아이템은 0 인지 가드.
func TestGetNonAccumulatingValueHasCargo(t *testing.T) {
	const itemNo = int32(300)
	const otherItem = int32(301)

	s := newFakeSession()
	s.store.Fleet = genv.NewFleet()
	// fleet idx 1: item 300 ×5, item 301 ×2.
	s.store.Fleet.Add(&genv.FFleetItem{Idx: 1, Cargo: []genv.FFleetCargo{
		{ItemNo: cms.FItemNo(itemNo), Amount: 5},
		{ItemNo: cms.FItemNo(otherItem), Amount: 2},
	}})
	// fleet idx 2: item 300 ×9 — cond2 가 1 이면 이 함대는 무시돼야 한다.
	s.store.Fleet.Add(&genv.FFleetItem{Idx: 2, Cargo: []genv.FFleetCargo{
		{ItemNo: cms.FItemNo(itemNo), Amount: 9},
	}})

	if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasCargo, itemNo, 1); v != 5 {
		t.Fatalf("cargo of fleet 1: got %d, want 5", v)
	}
	// cond2 가 다른 함대(2)를 선택.
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasCargo, itemNo, 2); v != 9 {
		t.Fatalf("cargo of fleet 2: got %d, want 9 (cond2 selects fleet)", v)
	}
	// 해당 함대에 없는 아이템 → 0.
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasCargo, itemNo+50, 1); v != 0 {
		t.Fatalf("missing item in cargo: got %d, want 0", v)
	}
	// 없는 함대 인덱스 → 0.
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasCargo, itemNo, 99); v != 0 {
		t.Fatalf("missing fleet idx: got %d, want 0", v)
	}
	// nil 함대 스토어 → 0.
	s2 := newFakeSession()
	if v := GetNonAccumulatingValue(s2, cms.TrackingTypeHasCargo, itemNo, 1); v != 0 {
		t.Fatalf("nil fleet store: got %d, want 0", v)
	}
}

// TestGetNonAccumulatingValueHasItemFacility — facility-type 아이템의 HasItem 은 cms 백레퍼런스
// FacilityNo[0] 의 보유 시설 수(모든 상태). 빈 백레퍼런스 슬라이스는 0.
func TestGetNonAccumulatingValueHasItemFacility(t *testing.T) {
	const facItemNo = int32(700)
	const emptyFacItemNo = int32(701)
	const facNo = cms.FFacilityNo(7000)
	items := cms.FItemTable{
		cms.FItemNo(facItemNo): {No: cms.FItemNo(facItemNo), ItemType: cms.ItemTypeFacility,
			FacilityNo: []cms.FFacilityNo{facNo}},
		cms.FItemNo(emptyFacItemNo): {No: cms.FItemNo(emptyFacItemNo), ItemType: cms.ItemTypeFacility,
			FacilityNo: []cms.FFacilityNo{}}, // 빈 백레퍼런스 (G-12)
	}
	withCmsTables(t, items, nil, nil, func() {
		s := newFakeSession()
		s.store.Facility = genv.NewFacility()
		// 모든 상태 카운트: 배치 1 + 인벤토리 1 = 2 (PlaceFacility 와 달리 state 무관).
		s.store.Facility.Add(&genv.FFacilityItem{Id: 1, No: facNo, State: cms.FacilityStatePlaced})
		s.store.Facility.Add(&genv.FFacilityItem{Id: 2, No: facNo, State: cms.FacilityStateInventory})
		s.store.Facility.Add(&genv.FFacilityItem{Id: 3, No: facNo + 1, State: cms.FacilityStatePlaced}) // 다른 시설 제외

		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, facItemNo, 0); v != 2 {
			t.Fatalf("facility HasItem: got %d, want 2 (all states of facility_no; other excluded)", v)
		}
		// 빈 백레퍼런스 슬라이스 → 0.
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, emptyFacItemNo, 0); v != 0 {
			t.Fatalf("empty FacilityNo backref: got %d, want 0", v)
		}
	})
}

// TestGetNonAccumulatingValueHasItemCrew — crew-type 아이템의 HasItem 은 cms 백레퍼런스
// CrewNo[0] 소유 시 1, 아니면 0. 빈 백레퍼런스는 0.
func TestGetNonAccumulatingValueHasItemCrew(t *testing.T) {
	const crewItemNo = int32(800)
	const emptyCrewItemNo = int32(801)
	const crewNo = cms.FCrewNo(8000)
	items := cms.FItemTable{
		cms.FItemNo(crewItemNo): {No: cms.FItemNo(crewItemNo), ItemType: cms.ItemTypeCrew,
			CrewNo: []cms.FCrewNo{crewNo}},
		cms.FItemNo(emptyCrewItemNo): {No: cms.FItemNo(emptyCrewItemNo), ItemType: cms.ItemTypeCrew,
			CrewNo: []cms.FCrewNo{}},
	}
	withCmsTables(t, items, nil, nil, func() {
		s := newFakeSession()
		s.store.Crew = genv.NewCrew()

		// 미소유 → 0.
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, crewItemNo, 0); v != 0 {
			t.Fatalf("crew not owned: got %d, want 0", v)
		}
		// 소유 → 1.
		s.store.Crew.Add(&genv.FCrewItem{No: crewNo})
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, crewItemNo, 0); v != 1 {
			t.Fatalf("crew owned: got %d, want 1", v)
		}
		// 빈 백레퍼런스 → 0.
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, emptyCrewItemNo, 0); v != 0 {
			t.Fatalf("empty CrewNo backref: got %d, want 0", v)
		}
	})
}

// TestGetNonAccumulatingValueHasItemDefaultInventory — default/goods 타입(또는 CMS 행 없음)
// HasItem 은 기존 인벤토리 경로를 유지한다. crew/facility 분기가 인벤토리 경로를 깨지 않는지 가드.
func TestGetNonAccumulatingValueHasItemDefaultInventory(t *testing.T) {
	const goodsItemNo = int32(900)
	const noRowItemNo = int32(901) // cms.Item 에 없음 → 기본 인벤토리 경로로 폴백

	items := cms.FItemTable{
		cms.FItemNo(goodsItemNo): {No: cms.FItemNo(goodsItemNo), ItemType: cms.ItemTypeGoods},
	}
	withCmsTables(t, items, nil, nil, func() {
		s := newFakeSession()
		s.store.Inven = genv.NewInventory()
		s.store.Inven.MapByItemNo[cms.FItemNo(goodsItemNo)] = &genv.FStackItem{Amount: 4}
		s.store.Inven.MapByItemNo[cms.FItemNo(noRowItemNo)] = &genv.FStackItem{Amount: 6}

		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, goodsItemNo, 0); v != 4 {
			t.Fatalf("goods HasItem: got %d, want 4 (inventory path)", v)
		}
		// CMS 행이 없어도 인벤토리 경로로 폴백(early-return 0 회귀 가드).
		if v := GetNonAccumulatingValue(s, cms.TrackingTypeHasItem, noRowItemNo, 0); v != 6 {
			t.Fatalf("no-CMS-row HasItem: got %d, want 6 (must fall through to inventory, not early 0)", v)
		}
	})
}

func TestIsPlayTrackQuestCompleted(t *testing.T) {
	rows := []*cms.FMainQuestRow{getItemRow(1, 100, 5, true)}
	withFakeMainQuestRows(t, rows, func() {
		// IsPlayTrackQuestCompleted 는 *session.FSession 를 받지만 내부적으로
		// GetPlayTrackValue(genv.ISession) 만 사용 — nil session 으로는 호출 불가하므로
		// 값 판정 로직(GetPlayTrackValue)을 직접 검증한다
		s := newFakeSession()
		key := GetPlayTrackKey(cms.TrackingTypeGetItem, 100, 0)
		s.store.Track.PlayTracks[key] = 4
		if got := GetPlayTrackValue(s, cms.TrackingTypeGetItem, 100, 0); got != 4 {
			t.Fatalf("expected play track value 4, got %d", got)
		}
		if got := GetPlayTrackValue(s, cms.TrackingTypeGetItem, 999, 0); got != 0 {
			t.Fatalf("expected missing key value 0, got %d", got)
		}
	})
}
