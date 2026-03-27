package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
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
	"time"

	"github.com/gin-gonic/gin"
)

type fHuntWantedQuestRewardYard struct {
	s          *session.FSession
	row        *cms.FHuntWantedRow
	huntWanted *genv.FHuntWantedQuests
	itemDiff   *genv.FItemDiff
}

func handleHuntWantedQuestReward(c *gin.Context) {
	packet := &c2l.FTrackHuntWantedQuestReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	now := time.Now()

	// validate packet
	yard := validateHuntWantedQuestReward(c, packet, now)
	if yard == nil {
		return
	}

	// build changes
	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    yard.row.RewardItemNoRow,
		Amount: int(yard.row.RewardItemAmount),
	}, yard.itemDiff)
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}
	newQuests := make(map[cms.FHuntWantedNo]*genv.FHuntWantedQuest, len(yard.huntWanted.Quests))
	for no, quest := range yard.huntWanted.Quests {
		newQuests[no] = &genv.FHuntWantedQuest{
			Row:   quest.Row,
			State: quest.State,
			Count: quest.Count,
		}
	}
	newQuests[packet.No].State = cms.QuestStateRewarded

	// update db
	if err := wdb.SaveHuntWantedQuestReward(yard.s.UserId(), yard.itemDiff, newQuests, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("HuntWantedNo", int(packet.No)))

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.RewardHuntWantedQuest(yard.s, packet.No, now)

	// resp
	out := &l2c.FTrackHuntWantedQuestReward{
		No:       packet.No,
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateHuntWantedQuestReward(c *gin.Context, packet *c2l.FTrackHuntWantedQuestReward,
	now time.Time) *fHuntWantedQuestRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	row := cms.HuntWanted[packet.No]
	if row == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	trackStore := s.Store().Track
	quest, ok := trackStore.HuntWantedQuests.Quests[packet.No]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if cms.ShouldReset(cms.ResetCycleWeekly, trackStore.HuntWantedQuests.QuestUpdatedTime, now,
		gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

		rtutil.JsonSerr(c, serr.CodeResetByCycle)
		return nil
	}

	if quest.State != cms.QuestStateComplete {
		rtutil.JsonSerr(c, serr.CodeQuestIncomplete)
		return nil
	}

	return &fHuntWantedQuestRewardYard{
		s:          s,
		row:        row,
		huntWanted: trackStore.HuntWantedQuests,
		itemDiff:   genv.NewItemDiff(),
	}
}
*/
