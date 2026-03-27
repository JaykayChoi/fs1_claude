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

type fPassGetAccRewardYard struct {
	s           *session.FSession
	passPackRow *cms.FPassPackRow
	myPass      *genv.FPass
	itemDiff    *genv.FItemDiff
}

func handlePassGetAccReward(c *gin.Context) {
	packet := &c2l.FTrackPassGetAccReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validatePassGetAccReward(c, packet)
	if yard == nil {
		return
	}

	// build changes
	newAccReward, err :=
		wtrack.PrepareGetAccReward(&yard.myPass.Accum.AccReward, c, yard.s, yard.itemDiff)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SavePassGetAccReward(yard.s.UserId(), yard.itemDiff, yard.passPackRow.No,
		newAccReward); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.SetPassAccRewarded(yard.s, yard.passPackRow.No, newAccReward)

	// logging
	step, repeat := wtrack.RetrieveLatestAccReward(newAccReward)
	rtutil.Log(c, zapper.Int("PassPackNo", int(packet.PassPackNo)),
		zapper.Int("Step", step), zapper.Int("Repeat", repeat))

	// resp
	out := &l2c.FTrackPassGetAccReward{
		PassPackNo: packet.PassPackNo,
		ItemDiff:   witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		AccReward:  genv.ToProtoAccReward(newAccReward),
	}

	c.JSON(http.StatusOK, out)
}

func validatePassGetAccReward(c *gin.Context, packet *c2l.FTrackPassGetAccReward) *fPassGetAccRewardYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	passPackRow := cms.PassPack[packet.PassPackNo]
	if passPackRow == nil {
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

	// 누적형이 아닌 경우 처리
	genv.UpdatePassLvForNonAccum(s, passPackRow.No)

	return &fPassGetAccRewardYard{
		s:           s,
		passPackRow: passPackRow,
		myPass:      myPass,
		itemDiff:    genv.NewItemDiff(),
	}
}
*/
