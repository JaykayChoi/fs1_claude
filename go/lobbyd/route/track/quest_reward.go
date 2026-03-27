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

type fQuestRewardYard struct {
	s            *session.FSession
	questPackRow *cms.FQuestPackRow
	questRow     *cms.FQuestRow
	questGroup   *genv.FQuestGroup
	itemDiff     *genv.FItemDiff
}

func handleQuestReward(c *gin.Context) {
	packet := &c2l.FTrackQuestReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	now := time.Now()
	yard := validateQuestReward(c, now, packet)
	if yard == nil {
		return
	}

	// build changes
	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	if yard.questRow.PointItemNoRow != nil {
		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetItem, int(yard.questRow.PointItemAmount),
			int(yard.questRow.PointItemNo), 0, trackDiff)
	}
	if yard.questRow.RewardItemNoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    yard.questRow.RewardItemNoRow,
			Amount: int(yard.questRow.RewardItemAmount),
		}, yard.itemDiff)
	}
	if yard.questRow.RewardItem2NoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    yard.questRow.RewardItem2NoRow,
			Amount: int(yard.questRow.RewardItem2Amount),
		}, yard.itemDiff)
	}
	if yard.questRow.RewardItem3NoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    yard.questRow.RewardItem3NoRow,
			Amount: int(yard.questRow.RewardItem3Amount),
		}, yard.itemDiff)
	}

	if yard.questRow.RewardItemNoRow != nil {
		if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// quest 변경 사항
	questGroupDiff, ok := trackDiff.QuestGroup.QuestGroupMap[yard.questPackRow.No]
	if !ok {
		questGroupDiff = genv.NewQuestGroup(yard.questGroup)
		trackDiff.QuestGroup.QuestGroupMap[yard.questPackRow.No] = questGroupDiff
	}

	for _, quest := range questGroupDiff.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateRewarded
		}
	}
	questGroupDiff.QuestUpdatedTime = now

	// update db
	if err := wdb.SaveItemTrackDiff(yard.s.UserId(), yard.itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	// logging
	rtutil.Log(c, zapper.Int("QuestPackNo", int(packet.QuestPackNo)),
		zapper.Int("QuestNo", int(packet.QuestNo)))

	// resp
	out := &l2c.FTrackQuestReward{
		QuestPackNo: packet.QuestPackNo,
		QuestNo:     packet.QuestNo,
		ItemDiff:    witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateQuestReward(c *gin.Context, now time.Time,
	packet *c2l.FTrackQuestReward) *fQuestRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	questPackRow := cms.QuestPack[packet.QuestPackNo]
	if questPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	questRow := cms.Quest[packet.QuestNo]
	if questRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	trackStore := s.Store().Track
	if trackStore == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoTrack)
		return nil
	}

	questGroup, ok := trackStore.QuestGroupMap[questPackRow.No]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if err := wtrack.IsQuestGroupQuestCompleted(s, questPackRow, questRow, now); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	if !wtrack.IsQuestPackInPeriod(questPackRow) {
		rtutil.JsonSerr(c, serr.CodeUnusablePeriod)
		return nil
	}

	return &fQuestRewardYard{
		s:            s,
		questPackRow: questPackRow,
		questRow:     questRow,
		questGroup:   questGroup,
		itemDiff:     genv.NewItemDiff(),
	}
}
*/
