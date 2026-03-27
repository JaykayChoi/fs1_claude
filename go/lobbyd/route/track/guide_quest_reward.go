package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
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

type fGuideQuestRewardYard struct {
	s               *session.FSession
	newGuideQuestNo cms.FGuideQuestNo
	newCount        int
	newRewarded     bool
	itemDiff        *genv.FItemDiff
}

func handleGuideQuestReward(c *gin.Context) {
	packet := &c2l.FTrackGuideQuestReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateGuideQuestReward(c)
	if yard == nil {
		return
	}

	// build changes
	guideQuest := yard.s.Store().Track.GuideQuest
	if guideQuest.Row.ItemNoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    guideQuest.Row.ItemNoRow,
			Amount: int(guideQuest.Row.Amount),
		}, yard.itemDiff)
		if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// update db
	if err := wdb.SaveGuideQuestReward(yard.s.UserId(), yard.itemDiff,
		yard.newGuideQuestNo, yard.newCount, yard.newRewarded); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("GuideQuestNo", int(guideQuest.Row.No)))

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.RewardGuideQuest(yard.s, yard.newGuideQuestNo, yard.newRewarded)

	// resp
	out := &l2c.FTrackGuideQuestReward{
		NewGuideQuestNo: yard.newGuideQuestNo,
		Rewarded:        yard.newRewarded,
		ItemDiff:        witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateGuideQuestReward(c *gin.Context) *fGuideQuestRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	guideQuest := s.Store().Track.GuideQuest
	if guideQuest.Rewarded {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	if err := wtrack.IsGuideQuestCompleted(s); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	newGuideQuestNo := cms.FGuideQuestNo(int(guideQuest.Row.No) + 1)
	newCount := 0
	newRewarded := false
	if cms.GuideQuest[newGuideQuestNo] == nil {
		newGuideQuestNo = guideQuest.Row.No
		newCount = guideQuest.Count
		newRewarded = true
	}

	return &fGuideQuestRewardYard{
		s:               s,
		newGuideQuestNo: newGuideQuestNo,
		newCount:        newCount,
		newRewarded:     newRewarded,
		itemDiff:        genv.NewItemDiff(),
	}
}
*/
