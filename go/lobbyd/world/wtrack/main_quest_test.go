package wtrack

// MainQuest/play track 순수 로직 테스트 — DB/HTTP 없이 fake CMS 행 + fake 세션으로
// 적립 매트릭스를 검증한다. CMS 전역을 교체하므로 t.Parallel 금지.

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"testing"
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

	// current-state(Production): 카운트 소스 미설계 — 항상 미완료.
	t.Run("Production always incomplete", func(t *testing.T) {
		s := withRow(cms.TrackingTypeProduction)
		s.store.Track.MainQuest.Count = 999
		if IsMainQuestCompleted(s) == nil {
			t.Fatal("Production should be incomplete (count source undesigned)")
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

// TestGetNonAccumulatingValueTypes — 비적립형 타입별 값. EnterInn 은 입장=완료 조건이라 항상 1,
// 그 외 미구현 이벤트성/Production 은 0 // TODO (Store 의존 없음).
func TestGetNonAccumulatingValueTypes(t *testing.T) {
	s := newFakeSession()
	if v := GetNonAccumulatingValue(s, cms.TrackingTypeEnterInn, 0, 0); v != 1 {
		t.Errorf("GetNonAccumulatingValue(EnterInn) = %d, want 1 (입장=완료)", v)
	}
	todo := []cms.ETrackingType{
		cms.TrackingTypeProduction,
		cms.TrackingTypeArrivePort,
		cms.TrackingTypeHasCargo,
		cms.TrackingTypeRecruitCrew,
	}
	for _, tt := range todo {
		if v := GetNonAccumulatingValue(s, tt, 0, 0); v != 0 {
			t.Errorf("GetNonAccumulatingValue(%v) = %d, want 0 (TODO)", tt, v)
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

// TestAutoFinishTodoTypeStaysIncomplete — 값 소스 미구현 타입(ArrivePort 등)의 auto-finish
// 퀘스트는 값 0 이라 미완료를 유지한다 (값 구현 전까지 완료 불가 — 의도된 동작).
func TestAutoFinishTodoTypeStaysIncomplete(t *testing.T) {
	rows := []*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeArrivePort, ConditionValue1: 1, QuestCount: 1, IsAutoFinishOnComplete: true},
	}
	withFakeMainQuestRows(t, rows, func() {
		s := newFakeSession()
		s.Store().Track.MainQuest.Row = rows[0]
		s.Store().Track.MainQuest.State = cms.QuestStateInProgress

		if err := IsMainQuestCompleted(s); err == nil {
			t.Fatal("ArrivePort auto-finish quest (value 0 < QuestCount 1) must be incomplete")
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
