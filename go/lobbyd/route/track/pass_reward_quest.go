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

type fPassRewardQuestYard struct {
	s           *session.FSession
	passPackRow *cms.FPassPackRow
	questRow    *cms.FQuestRow
	myPass      *genv.FPass
	itemDiff    *genv.FItemDiff
}

func handlePassRewardQuest(c *gin.Context) {
	packet := &c2l.FTrackPassRewardQuest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	now := time.Now()
	yard := validatePassRewardQuest(c, now, packet)
	if yard == nil {
		return
	}

	// build changes
	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	if yard.questRow.RewardItemNoRow != nil {
		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetItem, int(yard.questRow.RewardItemAmount),
			int(yard.questRow.RewardItemNo), 0, trackDiff)

		// 획득 후 바로 사용한 경우인지 확인
		bConsumed := false
		for _, elem := range trackDiff.Pass.PassMap {
			if elem.Row.PassType == cms.PassTypeGetItem &&
				elem.Row.PointItemNo == yard.questRow.RewardItemNo {
				bConsumed = true
				break
			}
		}
		if !bConsumed {
			if yard.questRow.RewardItemNoRow != nil {
				witem.IncItemGroupToDiff(yard.s, &genv.FItem{
					Row:    yard.questRow.RewardItemNoRow,
					Amount: int(yard.questRow.RewardItemAmount),
				}, yard.itemDiff)
				if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
					rtutil.JsonSerrFull(c, err)
					return
				}
			}
		}
	}

	// quest 변경 사항
	passDiff, ok := trackDiff.Pass.PassMap[yard.passPackRow.No]
	if !ok {
		passDiff = genv.NewPassAccum(&yard.myPass.Accum)
		if len(passDiff.Quests) == 0 {
			genv.ResetQuestsForPass(passDiff)
		}
		trackDiff.Pass.PassMap[yard.passPackRow.No] = passDiff
	}

	for _, quest := range passDiff.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateRewarded
		}
	}
	passDiff.QuestUpdatedTime = now

	// update db
	if err := wdb.SaveItemTrackDiff(yard.s.UserId(), yard.itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	// logging
	rtutil.Log(c, zapper.Int("PassPackNo", int(packet.PassPackNo)),
		zapper.Int("QuestNo", int(packet.QuestNo)))

	// resp
	out := &l2c.FTrackPassRewardQuest{
		PassPackNo: packet.PassPackNo,
		QuestNo:    packet.QuestNo,
		ItemDiff:   witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validatePassRewardQuest(c *gin.Context, now time.Time,
	packet *c2l.FTrackPassRewardQuest) *fPassRewardQuestYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	passPackRow := cms.PassPack[packet.PassPackNo]
	if passPackRow == nil {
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

	if cms.IsPassExpired(passPackRow) {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	myPass, ok := trackStore.PassMap[packet.PassPackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	if err := wtrack.IsPassQuestCompleted(s, packet.PassPackNo,
		questRow, now); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fPassRewardQuestYard{
		s:           s,
		passPackRow: passPackRow,
		questRow:    questRow,
		myPass:      myPass,
		itemDiff:    genv.NewItemDiff(),
	}
}
*/
