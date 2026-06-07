package main

// Track/MainQuest 통합 테스트 (in-process kaiju + 로컬 dev DB).
//
// 현재 CMS 의 MainQuest 행: 1=Production(완료 불가/TODO), 2=HasItem.
// GetItem/UsePlayTrack 경로는 CMS 에 해당 행이 없어 fake CMS 행 주입으로 검증한다 —
// in-process 테스트는 서버와 cms 전역을 공유하므로 가능 (t.Parallel 금지, 전역 원복 필수).

import (
	"fmt"
	"testing"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/l2c"
	"fs1/serr"
)

func countTrackRows(t *testing.T, table string, userId cms.FUserId) int {
	t.Helper()
	var cnt int
	query := "SELECT COUNT(*) FROM " + table + " WHERE user_id = ?"
	if err := wdb.GetDbe().QueryRow(query, userId).Scan(&cnt); err != nil {
		t.Fatalf(color.Red("count %s failed: %v"), table, err)
	}
	return cnt
}

// swapMainQuestCms — cms.MainQuest/MainQuestArr 전역을 교체하고 play track 키를
// 재빌드한다. 반환된 함수로 원복한다 (defer).
func swapMainQuestCms(rows []*cms.FMainQuestRow) (restore func()) {
	oldMap, oldArr := cms.MainQuest, cms.MainQuestArr

	newMap := make(cms.FMainQuestTable, len(rows))
	for _, row := range rows {
		newMap[row.No] = row
	}
	cms.MainQuest = newMap
	cms.MainQuestArr = rows
	wtrack.Init()

	return func() {
		cms.MainQuest = oldMap
		cms.MainQuestArr = oldArr
		wtrack.Init()
	}
}

// TestTrackStatusFreshUser — 신규 유저의 첫 track/status:
// 메모리 기본값(첫 퀘스트, count 0)으로 응답하고 main_quests 행은 INSERT 하지 않는다 (lazy, R1).
func TestTrackStatusFreshUser(t *testing.T) {
	k, err := prepareDevToPlay() // ReqStatus 가 ReqTrackStatus 를 포함
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}

	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	firstNo := cms.MainQuestArr[0].No
	if packet.MainQuest.No != firstNo || packet.MainQuest.Count != 0 || packet.MainQuest.Rewarded {
		t.Fatalf(color.Red("fresh user main quest expected {no:%d count:0 rewarded:false}, got %+v"),
			firstNo, packet.MainQuest)
	}
	// 행 없는 유저의 state 는 부여 규칙으로 파생되어 wire 로 노출된다
	// (규칙 자체는 TestMainQuestReadyAcceptFlow 류의 fake CMS 테스트가 검증)
	if want := genv.DeriveMainQuestState(cms.MainQuestArr[0]); packet.MainQuest.State != want {
		t.Fatalf(color.Red("fresh user state expected %v, got %v"), want, packet.MainQuest.State)
	}
	if len(packet.PlayTracks) != 0 {
		t.Fatalf(color.Red("fresh user play tracks should be empty, got %v"), packet.PlayTracks)
	}
	if packet.DailyResetTimer <= 0 {
		t.Fatalf(color.Red("daily reset timer should be positive, got %d"), packet.DailyResetTimer)
	}

	// lazy: status 만으로는 행이 생기지 않는다
	if cnt := countTrackRows(t, "main_quests", k.UserId()); cnt != 0 {
		t.Fatalf(color.Red("status must not insert main_quests row, found %d"), cnt)
	}
	if cnt := countTrackRows(t, "play_tracks", k.UserId()); cnt != 0 {
		t.Fatalf(color.Red("status must not insert play_tracks row, found %d"), cnt)
	}

	// 봇 스토어 미러 확인
	if k.Store().Track == nil || k.Store().Track.MainQuest.Row == nil ||
		k.Store().Track.MainQuest.Row.No != firstNo {
		t.Fatal(color.Red("kaiju store track mirror not populated"))
	}
}

// TestTrackGetItemPendingAndAccumulation — fake GetItem 퀘스트로 전체 적립 파이프라인 검증:
//  1. Track 미로드 상태의 치트 지급 → PendingTrackDiffs 보관 (DB 무접근)
//  2. 다음 track/status 에서 resolve — japchae 의 인자 순서 버그가 고쳐졌는지(R4)
//     count 가 실제 지급량과 일치하는 것으로 검증
//  3. Track 로드 후 지급 → 즉시 적립 + QuestCount 캡
func TestTrackGetItemPendingAndAccumulation(t *testing.T) {
	const questCount = int32(5)
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: questCount},
	})
	defer restore()

	// prepareDevToPlay 는 ReqStatus(=track/status 포함)까지 해버리므로
	// Track 미로드 상태를 만들기 위해 저수준 로그인만 수행한다
	config := &kaiju.FConfig{HttpClient: newTestHttpClient()}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("dev login failed: %v"), k.GetLastErr())
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// cheat/item 은 인벤토리 로드가 선행되어야 한다 (Track 은 여전히 미로드)
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("item/status failed: %v"), k.GetLastErr())
	}

	// 1) Track 미로드 지급 → pending 보관, DB 행 없음
	k.CheatItem(cms.ItemNoGold, 3)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}
	if cnt := countTrackRows(t, "main_quests", k.UserId()); cnt != 0 {
		t.Fatalf(color.Red("pending grant must not write main_quests, found %d rows"), cnt)
	}

	// 2) track/status 에서 pending resolve — 올바른 인자 순서면 count == 3
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.Count != 3 {
		t.Fatalf(color.Red("pending resolve expected count 3 (R4 arg-order fix), got %d"),
			packet.MainQuest.Count)
	}
	if cnt := countTrackRows(t, "main_quests", k.UserId()); cnt != 1 {
		t.Fatalf(color.Red("pending resolve should upsert exactly 1 row, found %d"), cnt)
	}
	// 행 없는 유저의 최초 INSERT 가 pending resolve 경로일 때도 파생 state 가 함께
	// 기록된다 (fake 퀘스트 PrevStartDialogueNo==0 → in_progress)
	if state := queryMainQuestState(t, k.UserId()); state != int(cms.QuestStateInProgress) {
		t.Fatalf(color.Red("pending-resolve INSERT must carry derived in_progress(1), got %d"),
			state)
	}

	// 3) Track 로드 후 지급 → 즉시 적립, QuestCount 캡
	k.CheatItem(cms.ItemNoGold, 10)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.Count != int32(questCount) {
		t.Fatalf(color.Red("expected count capped at %d, got %d"), questCount, packet.MainQuest.Count)
	}
}

// TestTrackPlayTrackPreAccumulation — fake UsePlayTrack 퀘스트(미래 퀘스트 포함)의
// 사전 적립이 status 응답 play_tracks 로 노출되는지 검증.
func TestTrackPlayTrackPreAccumulation(t *testing.T) {
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 5},
		// 미래 퀘스트 (현재 퀘스트 아님) — UsePlayTrack 이므로 지금부터 사전 적립된다
		{No: 2, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 7, UsePlayTrack: true},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.CheatItem(cms.ItemNoGold, 4)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)

	// 현재 퀘스트(1, 비 UsePlayTrack) 카운트도 적립
	if packet.MainQuest.Count != 4 {
		t.Fatalf(color.Red("current quest count expected 4, got %d"), packet.MainQuest.Count)
	}

	// 미래 퀘스트(2)의 play track 키에 사전 적립
	wantKey := wtrack.GetPlayTrackKey(cms.TrackingTypeGetItem, int32(cms.ItemNoGold), 0)
	found := false
	for _, pt := range packet.PlayTracks {
		if pt.Key == wantKey {
			found = true
			if pt.Value != 4 {
				t.Fatalf(color.Red("play track %s expected 4, got %d"), wantKey, pt.Value)
			}
		}
	}
	if !found {
		t.Fatalf(color.Red("play track key %s not found in %v"), wantKey, packet.PlayTracks)
	}
}

// TestTrackMainQuestRewardFlow — 실 CMS(1=Production, 2=HasItem) 기반 보상 시나리오:
// 미완료 거부 → cheat goto → HasItem 충족 → 보상(아이템 지급 + 마지막 퀘스트 rewarded) →
// 중복 보상 거부 → R10 CMS 확장 시 다음 순번 재개.
func TestTrackMainQuestRewardFlow(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	row2 := cms.MainQuest[2]
	if row2 == nil || row2.TrackingType != cms.TrackingTypeHasItem {
		t.Skipf("CMS changed: MainQuest 2 is not HasItem — update this test (got %+v)", row2)
	}

	// 퀘스트 1(Production)은 카운트 소스 미설계 — 보상 시도는 quest_incomplete
	k.ReqTrackMainQuestReward()
	if k.GetLastSerr() != serr.CodeQuestIncomplete {
		t.Fatalf(color.Red("Production quest reward expected quest_incomplete, got %v (err %v)"),
			k.GetLastSerr(), k.GetLastErr())
	}

	// HasItem 조건 아이템 확보 + cheat goto 로 퀘스트 2 진입.
	// 조건 아이템이 Goods 타입이면 cheat/item 은 창고 용량 게이트(Phase 1-5)에
	// 걸린다(창고 미배치 시 용량 0). 타입과 무관하게 안전하도록 DB 에 직접 시드한 뒤
	// 세션을 리로드한다(load 경로는 검증하지 않음 → grandfathered).
	condItemNo := cms.FItemNo(row2.ConditionValue1)
	seedItemRow(t, k.UserId(), condItemNo, int64(row2.QuestCount))
	k = reloadFromDb(t, k)

	k.ReqCheatMainQuestGoTo(2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mainQuestGoTo failed: %v"), k.GetLastErr())
	}

	// 같은 퀘스트로 재차 goto 는 거부 (invalid_param_ignored)
	k.ReqCheatMainQuestGoTo(2)
	if k.GetLastSerr() != serr.CodeInvalidParamIgnored {
		t.Fatalf(color.Red("same-quest goto expected invalid_param_ignored, got %v"), k.GetLastSerr())
	}

	// goto 도 일반 부여와 같은 규칙으로 state 를 기록한다
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status after goto failed: %v"), k.GetLastErr())
	}
	gotoStatus := k.LastL2cPacket().(*l2c.FTrackStatus)
	if want := genv.DeriveMainQuestState(row2); gotoStatus.MainQuest.State != want {
		t.Fatalf(color.Red("goto state expected %v, got %v"), want, gotoStatus.MainQuest.State)
	}

	// 보상: 마지막 퀘스트이므로 rewarded=true 로 머무름 + 보상 아이템 지급
	rewardCounts := make(map[cms.FItemNo]int)
	for _, itemNo := range row2.RewardItemNos {
		rewardCounts[itemNo] = k.CountItem(itemNo)
	}

	k.ReqTrackMainQuestReward()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mainquest/reward failed: %v"), k.GetLastErr())
	}
	rewardPacket := k.LastL2cPacket().(*l2c.FTrackMainQuestReward)
	if !rewardPacket.Rewarded || rewardPacket.NewMainQuestNo != row2.No {
		t.Fatalf(color.Red("last-quest reward expected {no:%d rewarded:true}, got %+v"),
			row2.No, rewardPacket)
	}
	// 마지막 퀘스트(머무름) 분기는 현재 state 를 유지한다 — goto 가 부여 규칙으로
	// 파생해 둔 값 그대로
	if want := genv.DeriveMainQuestState(row2); rewardPacket.State != want {
		t.Fatalf(color.Red("last-quest reward state expected %v (kept), got %v"),
			want, rewardPacket.State)
	}

	// 보상 아이템 인벤토리 반영 검증 (메모리 미러는 ItemDiff 적용을 status 재조회에 위임하므로
	// item/status 재조회 후 비교)
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("item/status failed: %v"), k.GetLastErr())
	}
	for i, itemNo := range row2.RewardItemNos {
		amount := 0
		if i < len(row2.RewardItemAmounts) {
			amount = int(row2.RewardItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		got := k.CountItem(itemNo)
		want := rewardCounts[itemNo] + amount
		if got != want {
			t.Fatalf(color.Red("reward item %d expected %d, got %d"), itemNo, want, got)
		}
	}

	// DB: main_quest_no=2, rewarded=1
	var dbNo, dbRewarded int
	if err := wdb.GetDbe().QueryRow(
		"SELECT main_quest_no, rewarded FROM main_quests WHERE user_id = ?",
		k.UserId()).Scan(&dbNo, &dbRewarded); err != nil {
		t.Fatalf(color.Red("query main_quests failed: %v"), err)
	}
	if dbNo != 2 || dbRewarded != 1 {
		t.Fatalf(color.Red("db expected (2, rewarded=1), got (%d, %d)"), dbNo, dbRewarded)
	}

	// 중복 보상 → already_rewarded
	k.ReqTrackMainQuestReward()
	if k.GetLastSerr() != serr.CodeAlreadyRewarded {
		t.Fatalf(color.Red("double reward expected already_rewarded, got %v"), k.GetLastSerr())
	}

	// 전체 완료 후 accept → already_rewarded (수락할 퀘스트가 없다)
	k.ReqTrackMainQuestAccept()
	if k.GetLastSerr() != serr.CodeAlreadyRewarded {
		t.Fatalf(color.Red("accept after all rewarded expected already_rewarded, got %v"),
			k.GetLastSerr())
	}

	// R10: 전체 완료 후 CMS 행 추가 → 다음 순번(No+1=3)부터 재개 (japchae 의 jump-to-last 미답습)
	row3 := &cms.FMainQuestRow{No: 3, TrackingType: cms.TrackingTypeHasItem,
		ConditionValue1: row2.ConditionValue1, QuestCount: 99}
	row4 := &cms.FMainQuestRow{No: 4, TrackingType: cms.TrackingTypeHasItem,
		ConditionValue1: row2.ConditionValue1, QuestCount: 99}
	restore := swapMainQuestCms([]*cms.FMainQuestRow{cms.MainQuest[1], row2, row3, row4})
	defer restore()

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status after CMS extension failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FTrackStatus)
	if statusPacket.MainQuest.No != 3 || statusPacket.MainQuest.Count != 0 ||
		statusPacket.MainQuest.Rewarded {
		t.Fatalf(color.Red("CMS extension expected resume at {no:3 count:0 rewarded:false} (R10), got %+v"),
			statusPacket.MainQuest)
	}
	// 확장 전진도 부여 규칙으로 state 파생 (row3 은 PrevStartDialogueNo==0 → in_progress)
	if statusPacket.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("CMS extension state expected in_progress, got %v"),
			statusPacket.MainQuest.State)
	}

	// 진행 상태가 DB 에도 영속화 (RefreshMainQuest 의 upsert)
	if err := wdb.GetDbe().QueryRow(
		"SELECT main_quest_no, rewarded FROM main_quests WHERE user_id = ?",
		k.UserId()).Scan(&dbNo, &dbRewarded); err != nil {
		t.Fatalf(color.Red("query main_quests failed: %v"), err)
	}
	if dbNo != 3 || dbRewarded != 0 {
		t.Fatalf(color.Red("db after extension expected (3, rewarded=0), got (%d, %d)"), dbNo, dbRewarded)
	}
}

// TestTrackWdbRoundTripAndFlush — wdb 왕복 + play track 지연 flush + cleanup 검증.
func TestTrackWdbRoundTripAndFlush(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	userId := k.UserId()

	// GetMainQuest: 행 없음 → Row nil 유지 (lazy)
	myTrack := genv.NewTrack()
	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		t.Fatalf(color.Red("GetMainQuest failed: %v"), err)
	}
	if myTrack.MainQuest.Row != nil {
		t.Fatal(color.Red("missing row should leave MainQuest.Row nil"))
	}

	// upsert 왕복: insert → read → update → read (state 컬럼 포함)
	if err := wdb.SaveMainQuestReward(userId, nil, 1, 3, cms.QuestStateReady, false); err != nil {
		t.Fatalf(color.Red("SaveMainQuestReward insert failed: %v"), err)
	}
	myTrack = genv.NewTrack()
	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		t.Fatalf(color.Red("GetMainQuest failed: %v"), err)
	}
	if myTrack.MainQuest.Row == nil || myTrack.MainQuest.Row.No != 1 ||
		myTrack.MainQuest.Count != 3 || myTrack.MainQuest.Rewarded ||
		myTrack.MainQuest.State != cms.QuestStateReady {
		t.Fatalf(color.Red("round trip expected {no:1 count:3 state:ready rewarded:false}, got %+v"),
			myTrack.MainQuest)
	}

	if err := wdb.SaveMainQuestReward(userId, nil, 2, 0, cms.QuestStateInProgress, true); err != nil {
		t.Fatalf(color.Red("SaveMainQuestReward update failed: %v"), err)
	}
	myTrack = genv.NewTrack()
	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		t.Fatalf(color.Red("GetMainQuest failed: %v"), err)
	}
	if myTrack.MainQuest.Row == nil || myTrack.MainQuest.Row.No != 2 ||
		!myTrack.MainQuest.Rewarded || myTrack.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("round trip expected {no:2 state:in_progress rewarded:true}, got %+v"),
			myTrack.MainQuest)
	}

	// play track 지연 flush: dirty → FlushDirty → DB 행 + JSON 왕복
	flushTrack := genv.NewTrack()
	flushTrack.PlayTracks["2:100:0"] = 7
	flushTrack.PlayTrackDirtyFlag = true
	flushTrack.FlushDirty(userId) // GWdbUpdatePlayTrack 는 world.Init 에서 주입됨
	if flushTrack.PlayTrackDirtyFlag {
		t.Fatal(color.Red("FlushDirty should clear dirty flag on success"))
	}

	loaded := genv.NewTrack()
	if err := wdb.GetPlayTracks(userId, loaded); err != nil {
		t.Fatalf(color.Red("GetPlayTracks failed: %v"), err)
	}
	if loaded.PlayTracks["2:100:0"] != 7 {
		t.Fatalf(color.Red("play track JSON round trip expected 7, got %v"), loaded.PlayTracks)
	}

	// cleanup 이 두 테이블 모두 비우는지 (FS1-CLEANUP 검증)
	removeKaijuFromDb(k)
	if cnt := countTrackRows(t, "main_quests", userId); cnt != 0 {
		t.Fatalf(color.Red("cleanup left %d main_quests rows"), cnt)
	}
	if cnt := countTrackRows(t, "play_tracks", userId); cnt != 0 {
		t.Fatalf(color.Red("cleanup left %d play_tracks rows"), cnt)
	}
}

// TestMainQuestAcceptWithoutTrack — Track 미로드 상태의 accept 는 invalid_state 로
// 거부된다 (클라이언트는 track/status 선행 필수). invalid_state 는 handle=close 라
// 서버가 세션을 로그아웃시키므로(session.safeAuthRequired → serr.ShouldClose →
// LockedLogout) 전용 kaiju 로 검증하고 테스트를 끝낸다.
func TestMainQuestAcceptWithoutTrack(t *testing.T) {
	config := &kaiju.FConfig{HttpClient: newTestHttpClient()}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("dev login failed: %v"), k.GetLastErr())
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqTrackMainQuestAccept()
	if k.GetLastSerr() != serr.CodeInvalidState {
		t.Fatalf(color.Red("accept without track load expected invalid_state, got %v"),
			k.GetLastSerr())
	}
}

func queryMainQuestState(t *testing.T, userId cms.FUserId) int {
	t.Helper()
	var state int
	if err := wdb.GetDbe().QueryRow(
		"SELECT state FROM main_quests WHERE user_id = ?", userId).Scan(&state); err != nil {
		t.Fatalf(color.Red("query main_quests state failed: %v"), err)
	}
	return state
}

// TestMainQuestReadyAcceptFlow — ready(시작 대화 미시청) 상태 도입 검증:
//  1. PrevStartDialogueNo!=0 첫 퀘스트 → status 가 ready 파생 (lazy, DB 무기록)
//  2. ready 에서도 GetItem 적립 (state 는 보상/적립 게이트가 아니다, R2) —
//     적립 경로의 최초 INSERT 가 ready 를 그대로 보존 (state 를 멋대로 바꾸지 않음)
//  3. accept → in_progress 전이 + DB 기록 (적립된 count 보존)
//  4. accept 멱등 — in_progress 재호출 no-op 성공 (R3)
func TestMainQuestReadyAcceptFlow(t *testing.T) {
	const questCount = int32(5)
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: questCount,
			PrevStartDialogueNo: 5},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 1) fresh status → ready + lazy (행 없음)
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.State != cms.QuestStateReady {
		t.Fatalf(color.Red("dialogue quest expected ready, got %v"), packet.MainQuest.State)
	}
	if cnt := countTrackRows(t, "main_quests", k.UserId()); cnt != 0 {
		t.Fatalf(color.Red("status must not insert main_quests row, found %d"), cnt)
	}

	// 2) ready 적립 + 최초 INSERT 의 state 보존
	k.CheatItem(cms.ItemNoGold, 2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.Count != 2 || packet.MainQuest.State != cms.QuestStateReady {
		t.Fatalf(color.Red("ready accumulation expected {count:2 state:ready}, got %+v"),
			packet.MainQuest)
	}
	if state := queryMainQuestState(t, k.UserId()); state != int(cms.QuestStateReady) {
		t.Fatalf(color.Red("first INSERT must preserve ready(0), got %d"), state)
	}

	// 3) accept → in_progress (count 보존)
	k.ReqTrackMainQuestAccept()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mainquest/accept failed: %v"), k.GetLastErr())
	}
	acceptPacket := k.LastL2cPacket().(*l2c.FTrackMainQuestAccept)
	if acceptPacket.MainQuest.State != cms.QuestStateInProgress ||
		acceptPacket.MainQuest.Count != 2 {
		t.Fatalf(color.Red("accept expected {state:in_progress count:2}, got %+v"),
			acceptPacket.MainQuest)
	}
	if state := queryMainQuestState(t, k.UserId()); state != int(cms.QuestStateInProgress) {
		t.Fatalf(color.Red("accept must persist in_progress(1), got %d"), state)
	}

	// 4) 멱등 재호출 — no-op 성공, 같은 스냅샷
	k.ReqTrackMainQuestAccept()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("idempotent accept failed: %v"), k.GetLastErr())
	}
	acceptPacket = k.LastL2cPacket().(*l2c.FTrackMainQuestAccept)
	if acceptPacket.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("idempotent accept expected in_progress, got %v"),
			acceptPacket.MainQuest.State)
	}
}

// TestMainQuestNoDialogueInProgressDerive — PrevStartDialogueNo==0 퀘스트:
//  1. status 가 in_progress 로 파생 (lazy, DB 무기록) — accept 가 애초에 불필요
//  2. 적립 경로의 최초 INSERT 가 파생 in_progress 를 기록
//     (diff 에 state 누락 시 ready(0)로 오기록되는 모순 방지 — spec hazard)
//  3. in_progress 에서 accept 호출(클라 가드의 잔여 호출) → 멱등 no-op 성공
func TestMainQuestNoDialogueInProgressDerive(t *testing.T) {
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 5}, // PrevStartDialogueNo==0
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 1) status → in_progress 파생, 행 없음
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("no-dialogue quest expected in_progress, got %v"),
			packet.MainQuest.State)
	}
	if cnt := countTrackRows(t, "main_quests", k.UserId()); cnt != 0 {
		t.Fatalf(color.Red("derive must not insert main_quests row, found %d"), cnt)
	}

	// 2) 적립이 최초 INSERT — 파생 in_progress 가 기록되어야 한다
	k.CheatItem(cms.ItemNoGold, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}
	if state := queryMainQuestState(t, k.UserId()); state != int(cms.QuestStateInProgress) {
		t.Fatalf(color.Red("first INSERT must carry derived in_progress(1), got %d"), state)
	}

	// 3) 가드의 잔여 accept 호출 — 멱등 성공
	k.ReqTrackMainQuestAccept()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("idempotent accept on in_progress failed: %v"), k.GetLastErr())
	}

	// 4) 불변식 정규화: prev==0 퀘스트의 행이 어떤 경로로든 ready(0)로 기록돼 있어도
	//    (컬럼 백필 DEFAULT 0, CMS 의 Prev 값 사후 변경 등) status 가 in_progress 로
	//    메모리 보정해 응답한다 (RefreshMainQuest 자가 치유)
	if err := wdb.SaveMainQuestReward(k.UserId(), nil, 1, 1, cms.QuestStateReady, false); err != nil {
		t.Fatalf(color.Red("force ready row failed: %v"), err)
	}
	k.Logout() // Track 캐시 비우고 재로그인 → DB 의 ready 행을 다시 로드하게 한다
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("re-login failed: %v"), k.GetLastErr())
	}
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("normalize expected in_progress for prev==0 ready row, got %v"),
			packet.MainQuest.State)
	}
}

// TestMainQuestRewardInReadyAndAdvanceState — ready 는 보상 게이트가 아니다 (R2):
// ready 상태에서 HasItem 조건 충족 시 보상 허용, 전진한 다음 퀘스트의 state 는
// 부여 규칙으로 파생되어 reward 응답(State)과 DB 에 반영된다.
func TestMainQuestRewardInReadyAndAdvanceState(t *testing.T) {
	// 보상 핸들러는 빈 item diff 를 거부하므로 fake 행에도 보상 아이템이 필요하다
	goldRow := cms.Item[cms.ItemNoGold]
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeHasItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 1,
			PrevStartDialogueNo: 5, // ready 로 시작
			RewardItemNos:       []cms.FItemNo{cms.ItemNoGold},
			RewardItemNosRows:   []*cms.FItemRow{goldRow},
			RewardItemAmounts:   []int32{1}},
		{No: 2, TrackingType: cms.TrackingTypeHasItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 99}, // Prev==0 → 전진 시 in_progress
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.CheatItem(cms.ItemNoGold, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.State != cms.QuestStateReady {
		t.Fatalf(color.Red("quest 1 expected ready, got %v"), packet.MainQuest.State)
	}

	// ready 인 채로 보상 — 허용되어야 한다
	k.ReqTrackMainQuestReward()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("reward in ready must be allowed (R2), failed: %v"), k.GetLastErr())
	}
	rewardPacket := k.LastL2cPacket().(*l2c.FTrackMainQuestReward)
	if rewardPacket.NewMainQuestNo != 2 || rewardPacket.Rewarded ||
		rewardPacket.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("advance expected {no:2 rewarded:false state:in_progress}, got %+v"),
			rewardPacket)
	}
	if state := queryMainQuestState(t, k.UserId()); state != int(cms.QuestStateInProgress) {
		t.Fatalf(color.Red("advanced quest state expected in_progress(1) in db, got %d"), state)
	}

	// 봇 스토어 미러도 응답 State 를 반영
	if k.Store().Track.MainQuest.State != cms.QuestStateInProgress {
		t.Fatalf(color.Red("kaiju mirror state expected in_progress, got %v"),
			k.Store().Track.MainQuest.State)
	}
}

// TestMainQuestFacilityBuyHook — facility buy 의 GetItem 훅이 시설의 backing
// ItemNo(FacilityNo 아님)로 적립하는지 검증 (GO_RULE D4 규칙).
func TestMainQuestFacilityBuyHook(t *testing.T) {
	// 구매 가능한 시설 선택 — fresh user 는 보유 0 에서 시작하므로 currentCount=0 기준
	var targetRow *cms.FFacilityRow
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil {
			continue
		}
		if err := cms.CanIncItemAmount(0, 1, cms.GetItemMaxAmount(row.ItemNoRow)); err == nil {
			targetRow = row
			break
		}
	}
	if targetRow == nil {
		t.Skip("no buyable facility found in CMS")
	}

	// fake 퀘스트: 조건 = 시설의 backing ItemNo (swap 은 로그인 전 — lazy 부여가
	// fake 행을 집도록)
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(targetRow.ItemNoRow.No), QuestCount: 99},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 재료 치트 지급 — 재료가 우연히 backing item 과 같으면 여기서도 적립되므로
	// 구매 직전 카운트를 기준점으로 삼는다
	for i, matItemNo := range targetRow.MaterialItemNos {
		if i >= len(targetRow.MaterialItemAmounts) {
			break
		}
		amount := int(targetRow.MaterialItemAmounts[i])
		if amount <= 0 {
			continue
		}
		k.CheatItem(matItemNo, amount)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat material item %d failed: %v"), matItemNo, k.GetLastErr())
		}
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	base := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	k.ReqFacilityBuy(targetRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy failed: %v"), k.GetLastErr())
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	packet := k.LastL2cPacket().(*l2c.FTrackStatus)
	if packet.MainQuest.Count != base+1 {
		t.Fatalf(color.Red("facility buy should accumulate +1 on backing item %d: %d -> %d"),
			targetRow.ItemNoRow.No, base, packet.MainQuest.Count)
	}
}

// TestMainQuestMailReceiveHooks — mail receive / receiveAll 의 GetItem 훅 적립 검증
// (GO_RULE D1/D2 규칙). 첨부 골드가 현재 GetItem 퀘스트 카운트로 적립된다.
func TestMainQuestMailReceiveHooks(t *testing.T) {
	// QuestCount 는 기본 메일 드레인으로 적립될 수 있는 양보다 충분히 크게 —
	// 캡에 닿으면 +7/+5 증분 검증이 불가능해진다
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 1000000},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 기본 메일(가입 지급)을 먼저 드레인 — 그 첨부가 적립되더라도 이후 기준점으로
	// 흡수한다. 수령할 메일이 없으면 에러일 수 있으므로 결과는 무시.
	k.ReqMailReceiveAll()

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	base := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// (1) receive: 골드 x7 첨부 메일
	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"7"}]`, cms.ItemNoGold)
	k.ReqCheatMail(mailNo, "Hook Test", "Body", attachment, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}
	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)

	k.ReqMailReceive(cms.FMailId(cheatPacket.Mail.MailId))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive failed: %v"), k.GetLastErr())
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	count := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count
	if count != base+7 {
		t.Fatalf(color.Red("mail receive should accumulate +7: %d -> %d"), base, count)
	}

	// (2) receiveAll: 골드 x5 첨부 메일 추가 후 일괄 수령
	attachment2 := fmt.Sprintf(`[{"No":"%d","Amount":"5"}]`, cms.ItemNoGold)
	k.ReqCheatMail(mailNo, "Hook Test 2", "Body", attachment2, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	count = k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count
	if count != base+12 {
		t.Fatalf(color.Red("mail receiveAll should accumulate +5 more: %d -> %d (want %d)"),
			base, count, base+12)
	}
}
