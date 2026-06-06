package main

// Track/MainQuest 통합 테스트 (in-process kaiju + 로컬 dev DB).
//
// 현재 CMS 의 MainQuest 행: 1=Production(완료 불가/TODO), 2=HasItem.
// GetItem/UsePlayTrack 경로는 CMS 에 해당 행이 없어 fake CMS 행 주입으로 검증한다 —
// in-process 테스트는 서버와 cms 전역을 공유하므로 가능 (t.Parallel 금지, 전역 원복 필수).

import (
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

	// HasItem 조건 아이템 확보 + cheat goto 로 퀘스트 2 진입
	condItemNo := cms.FItemNo(row2.ConditionValue1)
	k.CheatItem(condItemNo, int(row2.QuestCount))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	k.ReqCheatMainQuestGoTo(2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mainQuestGoTo failed: %v"), k.GetLastErr())
	}

	// 같은 퀘스트로 재차 goto 는 거부 (invalid_param_ignored)
	k.ReqCheatMainQuestGoTo(2)
	if k.GetLastSerr() != serr.CodeInvalidParamIgnored {
		t.Fatalf(color.Red("same-quest goto expected invalid_param_ignored, got %v"), k.GetLastSerr())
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

	// upsert 왕복: insert → read → update → read
	if err := wdb.SaveMainQuestReward(userId, nil, 1, 3, false); err != nil {
		t.Fatalf(color.Red("SaveMainQuestReward insert failed: %v"), err)
	}
	myTrack = genv.NewTrack()
	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		t.Fatalf(color.Red("GetMainQuest failed: %v"), err)
	}
	if myTrack.MainQuest.Row == nil || myTrack.MainQuest.Row.No != 1 ||
		myTrack.MainQuest.Count != 3 || myTrack.MainQuest.Rewarded {
		t.Fatalf(color.Red("round trip expected {no:1 count:3 rewarded:false}, got %+v"),
			myTrack.MainQuest)
	}

	if err := wdb.SaveMainQuestReward(userId, nil, 2, 0, true); err != nil {
		t.Fatalf(color.Red("SaveMainQuestReward update failed: %v"), err)
	}
	myTrack = genv.NewTrack()
	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		t.Fatalf(color.Red("GetMainQuest failed: %v"), err)
	}
	if myTrack.MainQuest.Row == nil || myTrack.MainQuest.Row.No != 2 || !myTrack.MainQuest.Rewarded {
		t.Fatalf(color.Red("round trip expected {no:2 rewarded:true}, got %+v"), myTrack.MainQuest)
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
