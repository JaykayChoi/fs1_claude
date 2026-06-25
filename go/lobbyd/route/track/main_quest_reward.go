package track

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTrackBackend.cs#LocalTrackBackend — change both sides
// FS1: japchae guide_quest_reward.go 포팅 (guide quest → main quest).
// japchae 는 보상이 단일 (ItemNo, Amount) 였으나 fs1 은 (RewardItemNos, RewardItemAmounts) 배열.

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fMainQuestRewardYard struct {
	s              *session.FSession
	newMainQuestNo cms.FMainQuestNo
	newCount       int
	newState       cms.EQuestState
	newRewarded    bool
	itemDiff       *genv.FItemDiff
}

func handleMainQuestReward(c *gin.Context) {
	packet := &c2l.FTrackMainQuestReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateMainQuestReward(c)
	if yard == nil {
		return
	}

	// build changes — (RewardItemNos[i], RewardItemAmounts[i]) 쌍 전체를 하나의 diff 로
	mainQuest := yard.s.Store().Track.MainQuest
	for i, itemRow := range mainQuest.Row.RewardItemNosRows {
		amount := 0
		if i < len(mainQuest.Row.RewardItemAmounts) {
			amount = int(mainQuest.Row.RewardItemAmounts[i])
		}
		if itemRow == nil || amount <= 0 {
			continue
		}
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    itemRow,
			Amount: amount,
		}, yard.itemDiff)
	}
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db — 보상 아이템 + 퀘스트 진행을 한 tx 로 (locking order: items 8 < main_quests 13)
	if err := wdb.SaveMainQuestReward(yard.s.UserId(), yard.itemDiff,
		yard.newMainQuestNo, yard.newCount, yard.newState, yard.newRewarded); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTrackSaveFailed, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("MainQuestNo", int(mainQuest.Row.No)))

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.RewardMainQuest(yard.s, yard.newMainQuestNo, yard.newRewarded)

	// resp — State 는 전진한 새 퀘스트의 연출 게이트 (클라가 status 재조회 없이 판단)
	out := &l2c.FTrackMainQuestReward{
		NewMainQuestNo: yard.newMainQuestNo,
		Rewarded:       yard.newRewarded,
		State:          yard.newState,
		ItemDiff:       witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateMainQuestReward(c *gin.Context) *fMainQuestRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	mainQuest := s.Store().Track.MainQuest
	if mainQuest.Rewarded {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	// 가드: auto-finish 퀘스트는 보상이 없으므로 reward 가 아니라 /track/mainquest/complete 로
	// 완료해야 한다. (Row nil 인 lazy 기본 퀘스트는 auto-finish 가 아니므로 검사 건너뜀.)
	if mainQuest.Row != nil && mainQuest.Row.IsAutoFinishOnComplete {
		rtutil.JsonSerr(c, serr.CodeQuestAutoFinishOnly)
		return nil
	}

	if err := wtrack.IsMainQuestCompleted(s); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	// 다음 퀘스트 계산: No+1 행이 있으면 진행(state 는 부여 규칙으로 파생),
	// 없으면(마지막 퀘스트) 현재 행에 머물며 rewarded=true + 현재 state 유지
	newMainQuestNo := cms.FMainQuestNo(int(mainQuest.Row.No) + 1)
	newCount := 0
	newRewarded := false
	var newState cms.EQuestState
	if nextRow := cms.MainQuest[newMainQuestNo]; nextRow == nil {
		newMainQuestNo = mainQuest.Row.No
		newCount = mainQuest.Count
		newRewarded = true
		newState = mainQuest.State
	} else {
		newState = genv.DeriveMainQuestState(nextRow)
	}

	return &fMainQuestRewardYard{
		s:              s,
		newMainQuestNo: newMainQuestNo,
		newCount:       newCount,
		newState:       newState,
		newRewarded:    newRewarded,
		itemDiff:       genv.NewItemDiff(),
	}
}
