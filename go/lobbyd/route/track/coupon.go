package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"strings"

	"github.com/gin-gonic/gin"
)

type fCouponRedeemYard struct {
	s        *session.FSession
	itemDiff *genv.FItemDiff
}

func handleCouponRedeem(c *gin.Context) {
	packet := &c2l.FTrackCouponRedeem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := handleCouponRedeemPacket(c, packet)
	if yard == nil {
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)

	out := &l2c.FTrackCouponRedeem{
		RedeemCode: packet.RedeemCode,
		ItemDiff:   witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleCouponRedeemPacket(c *gin.Context,
	packet *c2l.FTrackCouponRedeem) *fCouponRedeemYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !cms.IsValidRedeemCodeFormat(packet.RedeemCode) {
		rtutil.JsonSerr(c, serr.CodeUnusableCode)
		return nil
	}

	if strings.HasPrefix(packet.RedeemCode, cms.VipRedeemCodePrefix) {
		return handleVipCouponRedeemPacket(c, s, packet)
	} else {
		return handlePublicCouponRedeemPacket(c, s, packet)
	}
}

func handleVipCouponRedeemPacket(c *gin.Context,
	s *session.FSession,
	packet *c2l.FTrackCouponRedeem) *fCouponRedeemYard {

	codeRow := cms.VipRedeemCodeMap[packet.RedeemCode]
	if codeRow == nil {
		rtutil.JsonSerr(c, serr.CodeUnusableCode)
		return nil
	}

	packRow := codeRow.VipCouponPackNoRow

	if !cms.IsVipCouponInPeriod(packRow) {
		rtutil.JsonSerr(c, serr.CodeUnusablePeriod)
		return nil
	}

	if used, err := wdb.IsVipCouponRedeemed(packet.RedeemCode); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	} else if used {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	if used, err := wdb.IsVipCouponOfSamePackRedeemed(s.AccountId(), packRow.No); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	} else if used {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	itemDiff := genv.NewItemDiff()

	for _, row := range packRow.VipCouponItemNoRows {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	if err := wdb.RedeemVipCoupon(s.AccountId(), s.UserId(), codeRow, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	}

	return &fCouponRedeemYard{
		s:        s,
		itemDiff: itemDiff,
	}
}

func handlePublicCouponRedeemPacket(c *gin.Context,
	s *session.FSession,
	packet *c2l.FTrackCouponRedeem) *fCouponRedeemYard {

	packRow := cms.FindPublicCouponPack(packet.RedeemCode)
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeUnusableCode)
		return nil
	}

	if !cms.IsPublicCouponInPeriod(packRow) {
		rtutil.JsonSerr(c, serr.CodeUnusablePeriod)
		return nil
	}

	if used, err := wdb.IsPublicCouponRedeemed(s.UserId(), packRow.No); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	} else if used {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return nil
	}

	itemDiff := genv.NewItemDiff()

	for _, row := range packRow.PublicCouponNoRows {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	if err := wdb.RedeemPublicCoupon(s.UserId(), packRow.No, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	}

	return &fCouponRedeemYard{
		s:        s,
		itemDiff: itemDiff,
	}
}
*/
