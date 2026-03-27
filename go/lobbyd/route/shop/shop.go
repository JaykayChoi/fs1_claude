package shop

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/apple"
	"fs1/lobbyd/subsys/galaxystore"
	"fs1/lobbyd/subsys/google"
	"fs1/lobbyd/subsys/onestore"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoShopRow = errors.New("no shop row")
var gErrAbnormalBuyCount = errors.New("abnormal buy count")
var gErrShopNotUnlocked = errors.New("shop not unlocked")
var gErrHotDealNotOpened = errors.New("hot deal not opened")
var gErrExceededShopLimitSale = errors.New("exceeded shop limit sale")
var gErrDominoDealExpired = errors.New("domino deal expired")
var gErrShouldBuyPrev = errors.New("should buy previous goods first")
var gErrInvalidIapType = errors.New("invalid iap type")
var gErrEmptyIapReceipt = errors.New("empty iap receipt")
var gErrEmptyTransactionId = errors.New("empty appstore transaction id")
var gErrUnknownPayType = errors.New("unknown pay type")
var gErrIapClosed = errors.New("iap closed")
var gErrIapBadState = errors.New("iap bad state")
var gErrIapOneStoreNoDeveloperPayload = errors.New("no developer payload for OneStore")
var gErrBadPayTypeForDiamond = errors.New("bad pay type for diamond")
var gErrDiamondDisabled = errors.New("diamond is disabled")

func Route(secure *gin.RouterGroup) {
	secure.POST("/shop/status", handleStatus)
	secure.POST("/shop/buy", handleBuy)
	secure.POST("/shop/hotDealOpen", handleShopHotDealOpen)
	secure.POST("/shop/dominoDealOpen", handleShopDominoDealOpen)
}

func handleStatus(c *gin.Context) {
	packet := &c2l.FShopStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	myShop := s.Store().Shop

	if myShop == nil {
		var err error
		myShop, err = getOrCreateShop(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		s.Store().Shop = myShop
	} else {
		err := checkAndResetShop(s, myShop)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	iapFinalized := make([]co.FIapPurchaseInfo, 0)
	iapCanceled := make([]co.FIapPurchaseInfo, 0)

	if gconf.InAppStore.Enabled {
		for _, iapPurchaseInfo := range packet.IapPurchaseInfos {
			if iapPurchaseInfo.Receipt.IapStore == cms.IapStoreApple {
				transactionId := iapPurchaseInfo.Receipt.TransactionId
				productId := getAppleProductId(myShop, iapPurchaseInfo.ShopNo)
				// 이미 상품이 지급된 경우
				finalized, err := wdb.IsFinalizedAppleReceipt(transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if finalized {
					iapFinalized = append(iapFinalized, iapPurchaseInfo)
					continue
				}
				// 취소된 영수증의 경우
				_, isCanceled, err := apple.ValidateReceipt(transactionId, productId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if isCanceled {
					iapCanceled = append(iapCanceled, iapPurchaseInfo)
				}
			} else if iapPurchaseInfo.Receipt.IapStore == cms.IapStoreGoogle {
				transactionId := iapPurchaseInfo.Receipt.TransactionId
				productId := getGoogleProductId(myShop, iapPurchaseInfo.ShopNo)
				// 이미 상품이 지급된 경우
				finalized, err := wdb.IsFinalizedGoogleReceipt(transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if finalized {
					iapFinalized = append(iapFinalized, iapPurchaseInfo)
					continue
				}
				// 취소된 영수증의 경우
				response, err := google.ValidateReceipt(transactionId, productId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if response.PurchaseState == 1 {
					iapCanceled = append(iapCanceled, iapPurchaseInfo)
				}
			} else if iapPurchaseInfo.Receipt.IapStore == cms.IapStoreOneStore {
				transactionId := iapPurchaseInfo.Receipt.TransactionId
				productId := getOneStoreProductId(myShop, iapPurchaseInfo.ShopNo)
				// 이미 상품이 지급된 경우
				finalized, err := wdb.IsFinalizedOneStoreReceipt(transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if finalized {
					iapFinalized = append(iapFinalized, iapPurchaseInfo)
					continue
				}
				// 취소된 영수증의 경우
				_, isCanceled, err := onestore.ValidateReceipt(productId, transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if isCanceled {
					iapCanceled = append(iapCanceled, iapPurchaseInfo)
				}
			} else if iapPurchaseInfo.Receipt.IapStore == cms.IapStoreGalaxyStore {
				transactionId := iapPurchaseInfo.Receipt.TransactionId
				productId := getGalaxyStoreProductId(myShop, iapPurchaseInfo.ShopNo)
				// 이미 상품이 지급된 경우
				finalized, err := wdb.IsFinalizedGalaxyStoreReceipt(transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if finalized {
					iapFinalized = append(iapFinalized, iapPurchaseInfo)
					continue
				}
				// 취소된 영수증의 경우
				_, isCanceled, err := galaxystore.ValidateReceipt(productId, transactionId)
				if err != nil {
					rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
					return
				}
				if isCanceled {
					iapCanceled = append(iapCanceled, iapPurchaseInfo)
				}
			}
		}
	}

	out := &l2c.FShopStatus{
		Shops:            sliceToProtoShop(myShop.Entries),
		HotDeals:         genv.ToProtoHotDeals(myShop.HotDeals),
		DominoDeals:      genv.ToProtoDominoDeals(myShop.DominoDeals),
		IapCanceled:      iapCanceled,
		IapFinalized:     iapFinalized,
		ForbiddenShopNos: gconf.Var().ForbiddenShopNoArr,
	}

	c.JSON(http.StatusOK, out)
}

func getOrCreateShop(s *session.FSession) (*genv.FShop, error) {
	userId := s.UserId()

	myShop, err := wdb.GetShop(userId)
	if err == nil {
		err = checkAndResetShop(s, myShop)
		if err != nil {
			return nil, err
		}
		return myShop, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	myShop = genv.NewDefaultShop()
	for _, entry := range myShop.Entries {
		resetCounter, ok := getResetCounterForLimitedSale(s.ServerId(), entry.Row)
		if !ok {
			continue
		}
		entry.ResetCounter = resetCounter
	}

	return myShop, nil
}

func getAppleProductId(myShop *genv.FShop, shopNo cms.FShopNo) string {
	shopRow := cms.Shop[shopNo]
	if shopRow == nil {
		return ""
	}
	return myShop.Entries[shopRow.ShopIndex].GetAppleProductId()
}

func getGoogleProductId(myShop *genv.FShop, shopNo cms.FShopNo) string {
	shopRow := cms.Shop[shopNo]
	if shopRow == nil {
		return ""
	}
	return myShop.Entries[shopRow.ShopIndex].GetGoogleProductId()
}

func getOneStoreProductId(myShop *genv.FShop, shopNo cms.FShopNo) string {
	shopRow := cms.Shop[shopNo]
	if shopRow == nil {
		return ""
	}
	return myShop.Entries[shopRow.ShopIndex].GetOneStoreProductId()
}

func getGalaxyStoreProductId(myShop *genv.FShop, shopNo cms.FShopNo) string {
	shopRow := cms.Shop[shopNo]
	if shopRow == nil {
		return ""
	}
	return myShop.Entries[shopRow.ShopIndex].GetGalaxyStoreProductId()
}

func checkAndResetShop(s *session.FSession, myShop *genv.FShop) error {
	userId := s.UserId()
	serverId := s.ServerId()

	for _, entry := range myShop.Entries {
		resetCounter, ok := getResetCounterForLimitedSale(serverId, entry.Row)
		if !ok {
			continue
		}

		if entry.ResetCounter == resetCounter {
			continue
		}
		if !entry.IsLoaded {
			entry.ResetCounter = resetCounter
			// if buttons are changed, IsLoaded will be true
			continue
		}

		if err := wdb.ResetShop(&wdb.FResetShop{
			UserId:       userId,
			No:           entry.Row.No,
			ResetCounter: resetCounter,
		}); err != nil {
			return err
		}

		entry.ResetCounter = resetCounter
		entry.BuyCount = 0
	}
	return nil
}

func getResetCounterForLimitedSale(serverId cms.FServerId, shopRow *cms.FShopRow) (int, bool) {
	switch shopRow.LimitedSaleType {
	case cms.LimitedSaleTypeDaily:
		return world.ResetCounter(cms.ResetContentShopDaily), true
	case cms.LimitedSaleTypeWeekly:
		return world.ResetCounter(cms.ResetContentShopWeekly), true
	case cms.LimitedSaleTypeMonthly:
		return world.ResetCounter(cms.ResetContentShopMonthly), true
	case cms.LimitedSaleTypeFestival:
		ftype := shopRow.ShopPackNoRow.FestivalPackNoRow.FestivalType
		resetContent, _ := cms.MapFestivalTypeToResetContent(ftype)
		return world.ServerResetCounter(serverId, resetContent), true
	}

	return 0, false
}

func sliceToProtoShop(entries []*genv.FShopEntry) []co.FShop {
	return container.TransformSlice(entries, toProtoShop)
}

func toProtoShop(v1 *genv.FShopEntry) co.FShop {
	return co.FShop{
		No:           v1.Row.No,
		ResetCounter: int32(v1.ResetCounter),
		BuyCount:     int32(v1.BuyCount),
	}
}
*/
