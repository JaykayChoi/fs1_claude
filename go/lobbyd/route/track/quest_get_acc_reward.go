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

type fQuestGetAccRewardYard struct {
	s            *session.FSession
	questPackRow *cms.FQuestPackRow
	questGroup   *genv.FQuestGroup
	itemDiff     *genv.FItemDiff
}

func handleQuestGetAccReward(c *gin.Context) {
	packet := &c2l.FTrackQuestGetAccReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateQuestGetAccReward(c, packet)
	if yard == nil {
		return
	}

	// build changes
	newAccReward, err :=
		wtrack.PrepareGetAccReward(&yard.questGroup.AccReward, c, yard.s, yard.itemDiff)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SaveQuestGetAccReward(yard.s.UserId(), yard.itemDiff, yard.questPackRow.No,
		newAccReward); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.SetQuestAccRewarded(yard.s, yard.questPackRow.No, newAccReward)

	// logging
	step, repeat := wtrack.RetrieveLatestAccReward(newAccReward)
	rtutil.Log(c, zapper.Int("QuestPackNo", int(packet.QuestPackNo)),
		zapper.Int("Step", step), zapper.Int("Repeat", repeat))

	// resp
	out := &l2c.FTrackQuestGetAccReward{
		QuestPackNo: packet.QuestPackNo,
		ItemDiff:    witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		AccReward:   genv.ToProtoAccReward(newAccReward),
	}

	c.JSON(http.StatusOK, out)
}

func validateQuestGetAccReward(c *gin.Context, packet *c2l.FTrackQuestGetAccReward) *fQuestGetAccRewardYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	questPackRow := cms.QuestPack[packet.QuestPackNo]
	if questPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	trackStore := s.Store().Track
	if trackStore == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoTrack)
		return nil
	}

	questGroup, ok := trackStore.QuestGroupMap[packet.QuestPackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	return &fQuestGetAccRewardYard{
		s:            s,
		questPackRow: questPackRow,
		questGroup:   questGroup,
		itemDiff:     genv.NewItemDiff(),
	}
}
*/
