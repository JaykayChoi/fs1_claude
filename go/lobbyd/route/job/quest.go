package job

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wjob"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRewardQuest(c *gin.Context) {
	packet := &c2l.FJobRewardQuest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	rtutil.Log(c, zapper.Int("QuestNo", int(packet.No)))

	myJob := s.Store().Job

	questRow, ok := cms.JobQuest[packet.No]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoQuest)
		return
	}
	questPackRow := questRow.JobQuestPackNoRow
	questIndex := int(questRow.IndexInPack)
	var questPack *genv.FJobQuestPack
	if myJob.GirlQuestPack != nil && myJob.GirlQuestPack.Row == questPackRow {
		questPack = myJob.GirlQuestPack
	} else if myJob.LordQuestPack != nil && myJob.LordQuestPack.Row == questPackRow {
		questPack = myJob.LordQuestPack
	} else {
		rtutil.JsonSerr(c, serr.CodeJobQuestInactive)
		return
	}

	activeStep := wjob.FindActiveStep(questPack)
	myQuest := questPack.Quests[questIndex]
	if myQuest.State == cms.QuestStateRewarded {
		rtutil.JsonSerr(c, serr.CodeJobQuestInvalidState)
		return
	}
	if questRow.JobQuestStep != int32(activeStep) {
		rtutil.JsonSerr(c, serr.CodeJobQuestInvalidStep)
		return
	}
	if myQuest.State == cms.QuestStateInProgress {
		if !wtrack.CanRewardQuestInProgress(s, questRow.QuestType, questRow.QuestCount,
			questRow.ConditionValue1, questRow.ConditionValue2, cms.QuestPackNoInvalid) {

			rtutil.JsonSerr(c, serr.CodeJobQuestIncomplete)
			return
		}
	}

	// from complete or directly from in progress

	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    questRow.RewardItemNoRow,
		Amount: int(questRow.RewardItemAmount),
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	dbQuest := wjob.PrepareDbQuestToSave(s.UserId(), questPack,
		questIndex, cms.QuestStateRewarded, uint16(questRow.QuestCount))

	if err := wdb.RewardJobQuest(dbQuest, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wjob.ApplyQuest(myJob, dbQuest)

	out := &l2c.FJobRewardQuest{
		Quest: co.FJobQuest{
			No:    packet.No,
			State: cms.QuestStateRewarded,
			Count: uint16(questRow.QuestCount),
		},
		Rewards: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
