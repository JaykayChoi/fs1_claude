package shop

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

type fHotDealOpenYard struct {
	s          *session.FSession
	packRow    *cms.FHotDealPackRow
	hotDealRow *cms.FHotDealRow
}

type fDominoDealOpenYard struct {
	s       *session.FSession
	packRow *cms.FDominoDealPackRow
	now     time.Time
}

func handleShopHotDealOpen(c *gin.Context) {
	packet := &c2l.FShopHotDealOpen{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	now := time.Now()

	// validate packet
	yard := validateShopHotDealOpen(c, packet)
	if yard == nil {
		return
	}

	// update db
	if err := wdb.SaveHotDealOpen(yard.s.UserId(), packet.PackNo, packet.No, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("PackNo", int(packet.PackNo)), zapper.Int("No", int(packet.No)))

	// update memory
	shopStore := yard.s.Store().Shop
	shopStore.HotDeals[packet.PackNo] = &genv.FShopHotDeal{
		PackRow:    yard.packRow,
		OpenedRow:  yard.hotDealRow,
		Bought:     false,
		OpenedTime: now,
	}

	// resp
	out := &l2c.FShopHotDealOpen{
		HotDeals: genv.ToProtoHotDeals(shopStore.HotDeals),
	}

	c.JSON(http.StatusOK, out)
}

func handleShopDominoDealOpen(c *gin.Context) {
	packet := &c2l.FShopDominoDealOpen{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateShopDominoDealOpen(c, packet)
	if yard == nil {
		return
	}

	// update db
	if err := wdb.SaveDominoDealOpen(yard.s.UserId(), packet.PackNo, yard.now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	shopStore := yard.s.Store().Shop
	shopStore.DominoDeals[packet.PackNo] = &genv.FShopDominoDeal{
		PackRow:    yard.packRow,
		OpenedTime: yard.now,
	}

	// resp
	out := &l2c.FShopDominoDealOpen{
		DominoDeals: genv.ToProtoDominoDeals(shopStore.DominoDeals),
	}

	c.JSON(http.StatusOK, out)
}

func validateShopHotDealOpen(c *gin.Context, packet *c2l.FShopHotDealOpen) *fHotDealOpenYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	packRow := cms.HotDealPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	shopStore := s.Store().Shop

	hotDeal, ok := shopStore.HotDeals[packet.PackNo]
	if ok {
		if !hotDeal.Bought {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return nil
		}
		for i := 0; i < len(packRow.HotDealNoRows); i++ {
			if hotDeal.OpenedRow.No == packRow.HotDealNoRows[i].No {
				if i+1 >= len(packRow.HotDealNoRows) {
					rtutil.JsonSerr(c, serr.CodeInvalidParam)
					return nil
				}
				if packRow.HotDealNoRows[i+1].No != packet.No {
					rtutil.JsonSerr(c, serr.CodeInvalidParam)
					return nil
				}
			}
		}
	} else {
		if packRow.HotDealNoRows[0].No != packet.No {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return nil
		}
	}

	hotDealRow := cms.HotDeal[packet.No]
	if hotDealRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}
	if !wunlock.IsHotDealUnlocked(hotDealRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return &fHotDealOpenYard{
		s:          s,
		packRow:    packRow,
		hotDealRow: hotDealRow,
	}
}

func validateShopDominoDealOpen(c *gin.Context,
	packet *c2l.FShopDominoDealOpen) *fDominoDealOpenYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	packRow := cms.DominoDealPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if !packRow.UseTrackingType {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return nil
	}

	shopStore := s.Store().Shop
	now := time.Now()

	if _, exists := shopStore.DominoDeals[packet.PackNo]; exists {
		// no repetition allowed
		rtutil.JsonSerr(c, serr.CodeAlreadyDone)
		return nil
	}

	if !wunlock.IsDominoDealUnlocked(packRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	if srr := wtrack.IsPlayTrackCompleted(s, packRow.UnlockTrackingType,
		packRow.Count, packRow.Cond1, packRow.Cond2); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return nil
	}

	return &fDominoDealOpenYard{
		s:       s,
		packRow: packRow,
		now:     now,
	}
}
*/
