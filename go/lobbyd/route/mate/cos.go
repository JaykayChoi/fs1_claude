package mate

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fWearCosYard struct {
	s      *session.FSession
	mate   *genv.FMate
	cosRow *cms.FMateCosRow
}

type fBuyCosYard struct {
	s        *session.FSession
	mate     *genv.FMate
	cosRow   *cms.FMateCosRow
	itemDiff *genv.FItemDiff
}

func handleWearCos(c *gin.Context) {
	packet := &c2l.FMateWearCos{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateWearCos(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.WearCos(yard.s.UserId(), yard.mate, packet.CosNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.WearingCos = packet.CosNo

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("CosNo", int(packet.CosNo)))

	out := &l2c.FMateWearCos{
		MateNo: packet.MateNo,
		CosNo:  packet.CosNo,
	}
	c.JSON(http.StatusOK, out)
}

func handleBuyCos(c *gin.Context) {
	packet := &c2l.FMateBuyCos{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateBuyCos(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.BuyCos(yard.s.UserId(), yard.itemDiff, yard.mate, yard.cosRow); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)

	yard.mate.IsLoaded = true
	yard.mate.UnlockedCoss = append(yard.mate.UnlockedCoss, packet.CosNo)
	yard.mate.WearingCos = packet.CosNo

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("CosNo", int(packet.CosNo)))

	out := &l2c.FMateBuyCos{
		MateNo:   packet.MateNo,
		CosNo:    packet.CosNo,
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}
	c.JSON(http.StatusOK, out)
}

func validateWearCos(c *gin.Context, packet *c2l.FMateWearCos) *fWearCosYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return nil
	}

	if myMate.WearingCos == packet.CosNo {
		rtutil.JsonSerr(c, serr.CodeAlreadyEquipped)
		return nil
	}

	foundCosRow := findCosRowByNo(myMate, packet.CosNo)
	if foundCosRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoCos)
		return nil
	}

	if !cms.IsFreeMateCos(foundCosRow) && !myMate.IsUnlockedCos(packet.CosNo) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return &fWearCosYard{
		s:      s,
		mate:   myMate,
		cosRow: foundCosRow,
	}
}

func validateBuyCos(c *gin.Context, packet *c2l.FMateBuyCos) *fBuyCosYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return nil
	}

	if myMate.WearingCos == packet.CosNo {
		rtutil.JsonSerr(c, serr.CodeAlreadyEquipped)
		return nil
	}

	if myMate.IsUnlockedCos(packet.CosNo) {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnlocked)
		return nil
	}

	foundCosRow := findCosRowByNo(myMate, packet.CosNo)
	if foundCosRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoCos)
		return nil
	}
	if cms.IsFreeMateCos(foundCosRow) {
		rtutil.JsonSerr(c, serr.CodeNoNeedToUnlock)
		return nil
	}

	itemDiff := world.NewConsumedItemDiff(c, s, foundCosRow.ItemNo, int(foundCosRow.Amount))
	if itemDiff == nil {
		return nil
	}

	return &fBuyCosYard{
		s:        s,
		mate:     myMate,
		cosRow:   foundCosRow,
		itemDiff: itemDiff,
	}
}

func findCosRowByNo(myMate *genv.FMate, cosNo cms.FMateCosNo) *cms.FMateCosRow {
	cosPackRow := myMate.Item.Row.MateNoRow.MateCosPackNoRow
	for _, cosRow := range cosPackRow.MateCosNoRows {
		if cosRow.No == cosNo {
			return cosRow
		}
	}
	return nil
}
*/
