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

type fDayMissionGetClearRewardYard struct {
	s        *session.FSession
	packRow  *cms.FDayMissionPackRow
	itemDiff *genv.FItemDiff
}

func handleDayMissionGetClearReward(c *gin.Context) {
	packet := &c2l.FTrackDayMissionGetClearReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateDayMissionGetClearReward(c, packet)
	if yard == nil {
		return
	}

	// build changes
	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    yard.packRow.ClearRewardItemNoRow,
		Amount: int(yard.packRow.ClearRewardItemAmount),
	}, yard.itemDiff)
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SaveDayMissionClearReward(yard.s.UserId(), yard.itemDiff,
		yard.packRow.No); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.RewardDayMission(yard.s, yard.packRow.No)

	// logging
	rtutil.Log(c, zapper.Int("PackNo", int(packet.PackNo)))

	// resp
	out := &l2c.FTrackDayMissionGetClearReward{
		PackNo:   packet.PackNo,
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateDayMissionGetClearReward(c *gin.Context,
	packet *c2l.FTrackDayMissionGetClearReward) *fDayMissionGetClearRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	dayMissionPackRow := cms.DayMissionPack[packet.PackNo]
	if dayMissionPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	trackStore := s.Store().Track
	if trackStore == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoTrack)
		return nil
	}

	dayMission, ok := trackStore.DayMissionMap[packet.PackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeQuestIncomplete)
		return nil
	}
	if dayMission.ClearRewarded {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	for _, row := range dayMissionPackRow.DayMissionNoRows {
		questGroup, ok := trackStore.QuestGroupMap[row.QuestPackNoRow.No]
		if !ok {
			rtutil.JsonSerr(c, serr.CodeQuestIncomplete)
			return nil
		}
		for _, quest := range questGroup.Quests {
			if quest.State != cms.QuestStateRewarded {
				rtutil.JsonSerr(c, serr.CodeQuestIncomplete)
				return nil
			}
		}
	}

	return &fDayMissionGetClearRewardYard{
		s:        s,
		packRow:  dayMissionPackRow,
		itemDiff: genv.NewItemDiff(),
	}
}
*/
