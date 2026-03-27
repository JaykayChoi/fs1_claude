package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRewards(c *gin.Context) {
	packet := &c2l.FDgAntRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	antPackNo := packet.AntPackNo
	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}

	slot := cms.GetDgAnt03RewardDbSlot(packet.QuestState)
	if slot < 0 {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return
	}

	itemDiff := genv.NewItemDiff()
	dgAntQuest := &wdb.FDgAntQuest{
		UserId:    s.UserId(),
		AntPackNo: antPackNo,
	}

	dgQuestEntry := ant.DgQuest[slot]
	if dgQuestEntry == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	newStep, newCnt, rewardItems, found := wdg.GetDgAnt03Reward(dgQuestEntry)
	if !found {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return
	}
	dgAntQuest.FDgQuestEntry = co.FDgQuestEntry{
		State: dgQuestEntry.State,
		Step:  newStep,
		Count: newCnt,
	}
	for _, rewardItem := range rewardItems {
		witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.UpdateDgAntQuest(slot, dgAntQuest, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	witem.ApplyToInventory(s, itemDiff)
	ant.UpdateQuestEntry(dgAntQuest.State, dgAntQuest.Step, dgAntQuest.Count)

	out := &l2c.FDgAntRewards{
		AntPackNo:  antPackNo,
		ItemDiff:   witem.ItemDiffToProtoItems(s, itemDiff),
		QuestEntry: dgAntQuest.FDgQuestEntry,
	}

	c.JSON(http.StatusOK, out)
}
*/
