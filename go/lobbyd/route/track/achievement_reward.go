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
	"time"

	"github.com/gin-gonic/gin"
)

type fAchievementRewardYard struct {
	s        *session.FSession
	packRow  *cms.FAchvQuestPackRow
	questRow *cms.FAchvQuestRow
	oldLv    int
	newLv    int
	itemDiff *genv.FItemDiff
}

func handleAchievementReward(c *gin.Context) {
	packet := &c2l.FTrackAchievementReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	now := time.Now()

	// validate packet
	yard := validateAchievementReward(c, packet, now)
	if yard == nil {
		return
	}

	// build changes
	rewardByLv := cms.AchvRewardByLv[yard.questRow.AchvRewardPackNo]
	for i := yard.oldLv; i < yard.newLv; i++ {
		rewardRow := rewardByLv[i-1]
		if rewardRow.RewardItemNoRow == nil {
			break
		}
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    rewardRow.RewardItemNoRow,
			Amount: int(rewardRow.RewardItemAmount),
		}, yard.itemDiff)
	}
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}
	ach := yard.s.Store().Track.AchievementMap[packet.PackNo]
	newQuests := make(map[cms.FAchvQuestNo]*genv.FAchievementQuest, len(ach.Quests))
	for k, v := range ach.Quests {
		newQuests[k] = &genv.FAchievementQuest{
			Row:   v.Row,
			Lv:    v.Lv,
			Count: v.Count,
		}
	}
	newQuest, ok := newQuests[packet.QuestNo]
	if !ok {
		newQuest = &genv.FAchievementQuest{
			Row:   yard.questRow,
			Lv:    1,
			Count: 0,
		}
		newQuests[packet.QuestNo] = newQuest
	}
	newQuest.Lv = yard.newLv

	// update db
	if err := wdb.SaveAchievementReward(yard.s.UserId(), yard.itemDiff, packet.PackNo,
		newQuests, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("AchvQuestPackNo", int(packet.PackNo)),
		zapper.Int("AchvQuestNo", int(packet.QuestNo)),
		zapper.Int("OldLv", yard.oldLv),
		zapper.Int("NewLv", yard.newLv))

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.RewardAchievement(yard.s, packet.PackNo, packet.QuestNo, yard.newLv, now)

	// resp
	out := &l2c.FTrackAchievementReward{
		PackNo:   packet.PackNo,
		QuestNo:  packet.QuestNo,
		Lv:       int32(yard.newLv),
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateAchievementReward(c *gin.Context, packet *c2l.FTrackAchievementReward,
	now time.Time) *fAchievementRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	packRow := cms.AchvQuestPack[packet.PackNo]
	questRow := cms.AchvQuest[packet.QuestNo]
	if packRow == nil || questRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if cms.IsAchievementExpiredAt(packRow, now) {
		rtutil.JsonSerr(c, serr.CodeSubEventExpired)
		return nil
	}

	trackStore := s.Store().Track
	achv, ok := trackStore.AchievementMap[packet.PackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	oldLv := 1
	newLv := 1
	curCount := 0

	achvQuest, ok := achv.Quests[packet.QuestNo]
	if ok {
		oldLv = achvQuest.Lv
		curCount = achvQuest.Count
	}

	trackingType, _ := cms.MapQuestTypeToTrackingType(questRow.QuestType)
	if questRow.UsePlayTrack {
		curCount = int(wtrack.GetPlayTrackValue(s, trackingType,
			questRow.ConditionValue1, questRow.ConditionValue2))
	} else if !cms.IsAccumulatingQuestType(questRow.QuestType) {
		v, _ := wtrack.GetNonAccumulatingValue(s, trackingType,
			questRow.ConditionValue1, questRow.ConditionValue2, cms.QuestPackNoInvalid)
		curCount = int(v)
	}

	needsAccumCounts := cms.AchvRewardAccumQuestCount[questRow.AchvRewardPackNo]
	for i := len(needsAccumCounts) - 1; i >= 0; i-- {
		if curCount >= int(needsAccumCounts[i]) {
			newLv = i + 2
			break
		}
	}

	if newLv <= oldLv {
		rtutil.JsonSerr(c, serr.CodeQuestIncomplete)
		return nil
	}

	return &fAchievementRewardYard{
		s:        s,
		packRow:  packRow,
		questRow: questRow,
		oldLv:    oldLv,
		newLv:    newLv,
		itemDiff: genv.NewItemDiff(),
	}
}
*/
