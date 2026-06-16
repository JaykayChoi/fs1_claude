package wtrack

// FS1: japchae guide_quest.go 포팅 (guide quest → main quest).
// japchae 는 TrackingType→QuestType 매핑을 거쳤으나 fs1 은 TrackingType 단일 enum 을 직접 사용한다.
// TrackingType 의미:
//   - Production(0)/HasItem(1)/PlaceFacility(3) = current-state (보상 시점에 현재 상태 검사)
//   - GetItem(2) = 적립형 (획득 훅으로 카운트 누적; japchae 포팅 경로)
//   - PlaceFacility = 배치된(state>=Placed) 시설 중 facility_no==ConditionValue1 개수로 판정

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/serr"
)

func accumulateToMainQuestDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1, cond2 int, trackDiff *genv.FTrackDiff) {

	trackStore := s.Store().Track
	if trackStore.MainQuest.Rewarded {
		return
	}

	// 행이 없으면(lazy) 메모리 기본값 = 첫 번째 퀘스트
	mainQuestRow := trackStore.MainQuest.Row
	if mainQuestRow == nil {
		mainQuestRow = cms.MainQuestArr[0]
	}

	// state 는 적립으로 절대 바뀌지 않는다(ready 에서도 누적, R2) — 현재 메모리 state 를
	// diff 에 그대로 운반한다. 행 없는(lazy) 유저의 최초 INSERT 가 이 적립 경로일 수 있어
	// state 누락 시 in_progress 파생 퀘스트가 ready(0)로 기록되는 모순이 생긴다 (spec hazard).
	mainQuestState := trackStore.MainQuest.State
	if trackStore.MainQuest.Row == nil {
		mainQuestState = genv.DeriveMainQuestState(mainQuestRow)
	}

	// 같은 diff 에 이미 적립분이 있으면 그 값에서 이어서 누적한다
	oldCount := trackStore.MainQuest.Count
	if trackDiff.MainQuest != nil && trackDiff.MainQuest.Row != nil {
		oldCount = trackDiff.MainQuest.Count
	}

	if mainQuestRow.TrackingType != trackingType {
		return
	}

	// UsePlayTrack 퀘스트는 진행도를 play track 에서 읽는다 — 자체 카운트는 적립하지 않음
	if mainQuestRow.UsePlayTrack {
		return
	}

	if oldCount >= int(mainQuestRow.QuestCount) {
		return
	}

	if !genv.IsConditionMet(trackingType, mainQuestRow.ConditionValue1,
		mainQuestRow.ConditionValue2, cond1, cond2) {
		return
	}

	// QuestCount 에서 캡
	newCount := min(oldCount+added, int(mainQuestRow.QuestCount))

	trackDiff.MainQuest.Row = mainQuestRow
	trackDiff.MainQuest.Count = newCount
	trackDiff.MainQuest.State = mainQuestState
}

func applyMainQuestDiff(s genv.ISession, diff *genv.FTrackDiff) {
	if diff.MainQuest == nil || diff.MainQuest.Row == nil {
		return
	}

	s.Store().Track.MainQuest = diff.MainQuest
}

// 보상 가능 여부 판정. 타입별 진행도 소스가 다르다 (파일 상단 주석 참조).
// s 는 genv.ISession — Store() 만 사용하므로 인터페이스로 받아 단위 테스트(fake session)가
// 모든 타입별 완료 분기를 직접 검증할 수 있다. 실 호출부는 *session.FSession 을 넘긴다.
func IsMainQuestCompleted(s genv.ISession) *serr.FError {
	mainQuest := s.Store().Track.MainQuest
	if mainQuest.Row == nil {
		mainQuest.Row = cms.MainQuestArr[0]
	}

	if mainQuest.Rewarded {
		return serr.New(serr.CodeAlreadyRewarded, fmt.Errorf("main quest already rewarded (mainQuestNo: %d)",
			mainQuest.Row.No))
	}

	mainQuestRow := mainQuest.Row
	err := fmt.Errorf("main quest is incomplete (mainQuestNo: %d, count: %d)",
		mainQuestRow.No, mainQuest.Count)

	// UsePlayTrack 퀘스트는 사전 적립된 play track 값으로 판정
	if mainQuestRow.UsePlayTrack {
		return IsPlayTrackQuestCompleted(s, mainQuestRow.TrackingType, mainQuestRow.QuestCount,
			mainQuestRow.ConditionValue1, mainQuestRow.ConditionValue2)
	}

	if cms.IsAccumulatingTrackingType(mainQuestRow.TrackingType) {
		// 적립형(GetItem): 누적 카운트로 판정
		if mainQuest.Count >= int(mainQuestRow.QuestCount) {
			return nil // ok
		}
		return serr.New(serr.CodeQuestIncomplete, err)
	}

	// 비적립형(non-accumulating): 완료 값은 GetNonAccumulatingValue 가 실 상태(인벤/시설 등)에서
	// 직접 계산한다 — 저장된 count 는 쓰지 않는다. Store 미로드는 따로 방어하지 않는다: 호출 전
	// ValidateStoreComplete 가 모든 도메인 Store 로드를 보장하며, 설령 nil 이어도
	// GetNonAccumulatingValue 가 0 을 돌려줘 미완료(QuestIncomplete)로 처리되므로 패닉이 없고,
	// 앱을 닫는 InvalidState 보다 안전하다 (타입별 Store 매핑을 여기서 중복하지 않는다).
	if GetNonAccumulatingValue(s, mainQuestRow.TrackingType,
		mainQuestRow.ConditionValue1, mainQuestRow.ConditionValue2) >= int(mainQuestRow.QuestCount) {
		return nil // ok
	}
	return serr.New(serr.CodeQuestIncomplete, err)
}

// GetNonAccumulatingValue — 비적립형 트래킹 타입의 현재 완료 값을 계산한다.
// 적립형(GetItem)이 저장된 count 를 쓰는 것과 달리, 완료 시점의 실 상태(인벤/시설 등)에서 값을
// 직접 읽는다. japchae UTrackStore::GetNonAccumulatingValue 포팅 — 서버(Go)와 클라(C#
// TrackStore.GetNonAccumulatingValue)가 같은 이름·switch 형태를 의도적으로 공유한다(언어가 달라
// 코드 공유는 불가, 형태만 일치). 서버는 ValidateStoreComplete 이후 호출되므로 Store 는 로드돼
// 있다(방어적으로 nil→0).
//
// 미구현 타입(EnterInn/ArrivePort/HasCargo/RecruitCrew/Production)은 0 // TODO 다 — 분류상
// 비적립형이지만 값 계산이 아직 없어 항상 미완료(0 < QuestCount)가 된다. 값을 구현하면 여기에만
// 추가하면 IsMainQuestCompleted 와 클라 진행도 표시가 함께 동작한다. cond2 는 향후 타입(범위/등급
// 판정 등)용 시그니처 파라미터로 유지한다.
func GetNonAccumulatingValue(s genv.ISession, trackingType cms.ETrackingType,
	cond1, cond2 int32) int {

	switch trackingType {
	case cms.TrackingTypeHasItem:
		// current-state: ConditionValue1 = ItemNo 의 실 인벤토리 수량.
		myInven := s.Store().Inven
		if myInven == nil {
			return 0
		}
		if ig, ok := myInven.MapByItemNo[cms.FItemNo(cond1)]; ok {
			return ig.GetAmount()
		}
		return 0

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
		return 0 // TODO: Production 진행값(생산 횟수?) 미설계
	case cms.TrackingTypeArrivePort:
		return 0 // TODO: ArrivePort 진행값 미구현
	case cms.TrackingTypeHasCargo:
		return 0 // TODO: HasCargo 진행값 미구현
	case cms.TrackingTypeRecruitCrew:
		return 0 // TODO: RecruitCrew 진행값 미구현
	case cms.TrackingTypeEnterInn:
		// 여관 입장은 "입장" 자체가 완료 조건인 이벤트성 — 영속 카운트가 없으므로 서버는 항상
		// 충족(1)으로 본다. 보상이 없는 auto-finish 퀘스트라 악용 여지가 없고, complete 를
		// 호출하는 시점(입장 이벤트)은 클라가 판단한다. 클라 TrackStore.GetNonAccumulatingValue
		// 는 의도적으로 0(// TODO) 으로 남는다 — 진행도 임계 기반 자동완료 서비스가 아니라
		// 별도의 입장 트리거가 complete 를 보내야 하기 때문(그 트리거는 차후 구현).
		return 1
	}
	return 0
}

// 보상 후 메모리 갱신: rewarded=true 는 마지막 퀘스트 완료(머무름),
// false 는 다음 퀘스트로 진행(Row 교체 + Count 리셋 + 부여 규칙으로 state 파생)
func RewardMainQuest(s genv.ISession, mainQuestNo cms.FMainQuestNo, rewarded bool) {
	trackStore := s.Store().Track
	if rewarded {
		trackStore.MainQuest.Rewarded = rewarded
	} else {
		trackStore.MainQuest.Row = cms.MainQuest[mainQuestNo]
		trackStore.MainQuest.Count = 0
		trackStore.MainQuest.State = genv.DeriveMainQuestState(trackStore.MainQuest.Row)
	}
}

func RefreshMainQuest(userId cms.FUserId, store *genv.FStore) error {
	if store.Track.MainQuest.Row == nil {
		// lazy: DB 행 없음 — 메모리에서만 부여 (INSERT 하지 않는다, R1).
		// state 도 부여 규칙으로 파생: 시작 대화 없으면 바로 in_progress (사용자 결정).
		store.Track.MainQuest.Row = cms.MainQuestArr[0]
		store.Track.MainQuest.State = genv.DeriveMainQuestState(store.Track.MainQuest.Row)
	}

	// 불변식 정규화: PrevStartDialogueNo==0 퀘스트는 ready 일 수 없다 — 볼 연출이 없다.
	// DB 는 건드리지 않는 메모리 보정 (다음 upsert 가 자연 영속화). 컬럼 추가 백필(DEFAULT
	// 0=ready)·CMS 의 Prev 값 사후 변경(5→0)·모순 기록을 status 마다 자가 치유한다.
	if !store.Track.MainQuest.Rewarded &&
		store.Track.MainQuest.State == cms.QuestStateReady &&
		store.Track.MainQuest.Row.PrevStartDialogueNo == 0 {
		store.Track.MainQuest.State = cms.QuestStateInProgress
	}

	// 전체 완료 후 기획 데이터가 새로 추가된 경우 대응.
	// japchae 는 마지막 행으로 점프해 중간 퀘스트를 건너뛰었으나(quirk),
	// fs1 은 완료한 퀘스트의 다음 순번(No+1)부터 재개한다 (R10)
	if store.Track.MainQuest.Rewarded {
		lastMainQuestRow := cms.MainQuestArr[len(cms.MainQuestArr)-1]
		if lastMainQuestRow.No > store.Track.MainQuest.Row.No {
			nextRow := cms.MainQuest[store.Track.MainQuest.Row.No+1]
			if nextRow == nil {
				// MainQuestArr 순번 불변식(1부터 연속 오름차순; cms_test 가드) 위반 방어 —
				// 현재 No 보다 큰 첫 행으로 진행
				for _, row := range cms.MainQuestArr {
					if row.No > store.Track.MainQuest.Row.No {
						nextRow = row
						break
					}
				}
			}
			if nextRow == nil {
				return nil
			}
			store.Track.MainQuest.Row = nextRow
			store.Track.MainQuest.Count = 0
			store.Track.MainQuest.Rewarded = false
			store.Track.MainQuest.State = genv.DeriveMainQuestState(nextRow)
			if err := wdb.SaveMainQuestReward(userId, nil, nextRow.No, 0,
				store.Track.MainQuest.State, false); err != nil {
				return err
			}
		}
	}

	return nil
}
