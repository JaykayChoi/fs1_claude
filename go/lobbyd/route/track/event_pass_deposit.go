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

type fPassDepositYard struct {
	s                    *session.FSession
	eventTemplatePackRow *cms.FEventTemplatePackRow
	passPackRow          *cms.FPassPackRow
	myPass               *genv.FPass
	inven                *genv.FInven
	consumeItem          *genv.FStackItem
	itemDiff             *genv.FItemDiff
	newLv                int
}

func handleEventPassDeposit(c *gin.Context) {
	packet := &c2l.FTrackEventPassDeposit{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validatePassDeposit(c, packet)
	if yard == nil {
		return
	}

	// build changes
	witem.ConsumeStackItemToDiff(yard.consumeItem, int(packet.Amount), yard.itemDiff)
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem, int(packet.Amount),
		int(yard.passPackRow.PointItemNo), 0, trackDiff)

	// update db
	if err := wdb.SaveItemTrackDiff(yard.s.UserId(), yard.itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	wtrack.RegisterPassRanking(yard.s, yard.eventTemplatePackRow, yard.newLv)

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	// logging
	rtutil.Log(c, zapper.Int("EventTemplatePackNo", int(packet.EventTemplatePackNo)),
		zapper.Int("Amount", int(packet.Amount)))

	// resp
	out := &l2c.FTrackEventPassDeposit{
		PassPackNo: yard.passPackRow.No,
		ItemDiff:   witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validatePassDeposit(c *gin.Context, packet *c2l.FTrackEventPassDeposit) *fPassDepositYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	eventTemplatePackRow := cms.EventTemplatePack[packet.EventTemplatePackNo]
	passPackRow := eventTemplatePackRow.PassPackNoRow
	if passPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if packet.Amount <= 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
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

	myPass, ok := trackStore.PassMap[passPackRow.No]
	if !ok {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	inven := s.Store().Inven

	consumeItem := witem.GetStackable(inven, passPackRow.PointItemNo)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return nil
	}

	return &fPassDepositYard{
		s:                    s,
		eventTemplatePackRow: eventTemplatePackRow,
		passPackRow:          passPackRow,
		myPass:               myPass,
		inven:                inven,
		consumeItem:          consumeItem,
		itemDiff:             genv.NewItemDiff(),
		newLv:                myPass.Accum.PassLv + int(packet.Amount),
	}
}
*/
