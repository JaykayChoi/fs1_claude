package shop

/*
import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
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
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"strings"
	"time"

	"github.com/gin-gonic/gin"
)

type fBuyYard struct {
	// input
	c          *gin.Context
	s          *session.FSession
	entry      *genv.FShopEntry
	buyCount   int // delta
	iap        *wdb.FIap
	price      int
	useDiamond bool

	// output
	itemDiff            *genv.FItemDiff
	dbMail              *wdb.FMailToSave
	trackDiff           *genv.FTrackDiff
	boughtHotDealPackNo cms.FHotDealPackNo // if bought hot deal, this is set
}

func handleBuy(c *gin.Context) {
	packet := &c2l.FShopBuy{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateBuyPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("ShopNo", int(packet.No)),
		zapper.Int("FromBuyCount", int(packet.FromBuyCount)),
		zapper.Int("ToBuyCount", int(packet.ToBuyCount)),
		zapper.String("PayType", yard.entry.Row.PayType.String()),
		zapper.Int("Price", yard.price),
		zapper.String("IapStore", packet.IapReceipt.IapStore.String()),
		zapper.String("TransactionId", packet.IapReceipt.TransactionId))

	// if possible, consume function should return toast error if it fails
	code, err := consumeToBuy(yard)
	if code != serr.CodeNoError {
		rtutil.JsonSerrOpt(c, code, err)
		return
	}

	if srr := grantToBuy(yard); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	if err := wdb.BuyShop(&wdb.FBuyShop{
		UserId:              yard.s.UserId(),
		No:                  yard.entry.Row.No,
		ResetCounter:        yard.entry.ResetCounter,
		OrderId:             yard.iap.OrderId,
		BuyCount:            yard.buyCount,
		BuyCountAfter:       yard.entry.BuyCount + yard.buyCount,
		IsLoaded:            yard.entry.IsLoaded,
		ItemDiff:            yard.itemDiff,
		TrackDiff:           yard.trackDiff,
		Mail:                yard.dbMail,
		IapInfo:             yard.iap,
		BoughtHotDealPackNo: yard.boughtHotDealPackNo,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	applyBuy(yard)

	out := l2c.FShopBuy{
		Shop:                toProtoShop(yard.entry),
		ItemStatus:          witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
		RefeshMail:          yard.dbMail != nil,
		IapReceipt:          packet.IapReceipt,
		TrackDiff:           genv.ToProtoTrackDiff(yard.trackDiff),
		BoughtHotDealPackNo: yard.boughtHotDealPackNo,
		UseDiamond:          packet.UseDiamond,
	}

	c.JSON(http.StatusOK, out)
}

func validateBuyPacket(c *gin.Context, packet *c2l.FShopBuy) *fBuyYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myShop := s.Store().Shop

	shopRow := cms.Shop[packet.No]
	if shopRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoShopRow)
		return nil
	}

	entry := myShop.Entries[shopRow.ShopIndex]
	if !validateShopPeriod(entry.Row, s) {
		rtutil.JsonSerr(c, serr.CodeShopNotInPeriod)
		return nil
	}

	// check buy count
	fromBuyCount := int(packet.FromBuyCount)
	toBuyCount := int(packet.ToBuyCount)
	buyCount := toBuyCount - fromBuyCount
	if buyCount <= 0 || toBuyCount <= 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrAbnormalBuyCount)
		return nil
	}
	if entry.Row.ShopPopupType != cms.ShopPopupTypeBulk && buyCount != 1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrAbnormalBuyCount)
		return nil
	}
	if entry.BuyCount == toBuyCount {
		rtutil.JsonSerr(c, serr.CodeShopDuplicateAction)
		return nil
	}
	if entry.BuyCount != fromBuyCount {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrAbnormalBuyCount)
		return nil
	}

	// check unlock
	if !wunlock.IsShopUnlocked(entry.Row, s.Store()) {
		rtutil.JsonSerrWithError(c, serr.CodeUnlockFirst, gErrShopNotUnlocked)
		return nil
	}

	// check hot deal is opened
	boughtHotDealPackNo := cms.HotDealPackNoInvalid
	if entry.Row.HotDealNoRow != nil {
		hotDeals := s.Store().Shop.HotDeals
		hotDeal, ok := hotDeals[entry.Row.HotDealNoRow.HotDealPackNo]
		if !ok ||
			hotDeal.Bought ||
			time.Now().After(hotDeal.OpenedTime.Add(time.Duration(entry.Row.HotDealNoRow.SaleDuration)*time.Second)) {
			rtutil.JsonSerrWithError(c, serr.CodeUnlockFirst, gErrHotDealNotOpened)
			return nil
		}
		boughtHotDealPackNo = entry.Row.HotDealNoRow.HotDealPackNo
	}

	// check domino deal of track type is opened
	if entry.Row.DominoDealNoRow != nil {
		packRow := entry.Row.DominoDealNoRow.DominoDealPackNoRow
		if packRow.UseTrackingType {
			deal := myShop.DominoDeals[packRow.No]
			if deal == nil {
				rtutil.JsonSerr(c, serr.CodeNotStarted)
				return nil
			}
			if time.Since(deal.OpenedTime) > time.Duration(packRow.DurationSec)*time.Second {
				rtutil.JsonSerrWithError(c, serr.CodeShopNotInPeriod, gErrDominoDealExpired)
				return nil
			}

			if srr := wtrack.IsPlayTrackCompleted(s, packRow.UnlockTrackingType,
				packRow.Count, packRow.Cond1, packRow.Cond2); srr != nil {
				rtutil.JsonSerrFull(c, srr)
				return nil
			}
		} else {
			if !wunlock.IsDominoDealUnlocked(packRow, s.Store()) {
				rtutil.JsonSerr(c, serr.CodeUnlockFirst)
				return nil
			}
		}
	}

	// check reset
	resetCounter, ok := getResetCounterForLimitedSale(s.ServerId(), entry.Row)
	if ok {
		if entry.ResetCounter != int(packet.ResetCounter) {
			rtutil.JsonSerrWithError(c, serr.CodeShopResetTime, rtutil.GErrResetCounterMismatch)
			return nil
		}
		if entry.ResetCounter != resetCounter {
			rtutil.JsonSerr(c, serr.CodeShopResetTime)
			return nil
		}
	}

	// check limit
	if entry.Row.LimitedSaleType != cms.LimitedSaleTypeNone {
		toBuyCount = entry.BuyCount + buyCount
		if int(entry.Row.LimitedSaleCount) < toBuyCount {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrExceededShopLimitSale)
			return nil
		}
	}

	// check linked
	prevRow := entry.Row.PrevShopNoRow
	if prevRow != nil {
		prevEntry := myShop.Entries[prevRow.ShopIndex]
		if prevEntry.BuyCount < int(prevRow.LimitedSaleCount) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrShouldBuyPrev)
			return nil
		}
	}

	// check if already has effective unique item
	if !witem.CanBuyUniqueItemMore(s.Store().Inven, entry.Row) {
		rtutil.JsonSerr(c, serr.CodeUniqueItemExists)
		return nil
	}

	// check diamond can be used
	if packet.UseDiamond {
		if entry.Row.PayType != cms.PayTypeCash {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrBadPayTypeForDiamond)
			return nil
		}
		if entry.Row.DiamondDisabled {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrDiamondDisabled)
			return nil
		}
	}

	// check forbidden shop
	if gconf.IsShopForbidden(entry.Row.No) {
		rtutil.JsonSerr(c, serr.CodeShopForbidden)
		return nil
	}

	return &fBuyYard{
		c:         c,
		s:         s,
		entry:     entry,
		buyCount:  buyCount,
		itemDiff:  genv.NewItemDiff(),
		trackDiff: genv.NewTrackDiff(s, cms.QuestDomainGlobal),
		iap: &wdb.FIap{
			IapStore:      packet.IapReceipt.IapStore,
			TransactionId: packet.IapReceipt.TransactionId,
		},
		price:               gconf.ShopPrice[entry.Row.No],
		useDiamond:          packet.UseDiamond,
		boughtHotDealPackNo: boughtHotDealPackNo,
	}
}

func validateShopPeriod(row *cms.FShopRow, s *session.FSession) bool {
	switch row.ShopPackNoRow.ShopPurpose {
	case cms.ShopPurposePass:
		return wtrack.IsShopInPassPeriod(row, s.Store().Track)
	case cms.ShopPurposeFestival:
		return wtrack.IsShopInFestivalPeriod(row, s)
	case cms.ShopPurposeEvent1:
		return wtrack.IsShopInEventPeriod(row, s.Store().Track)
	case cms.ShopPurposeEvent2:
		return wtrack.IsShopInEventPeriod(row, s.Store().Track)
	default:
		return cms.IsShopInPeriod(row)
	}
}

func consumeToBuy(yard *fBuyYard) (serr.ECodeType, error) {
	switch yard.entry.Row.PayType {
	case cms.PayTypeAd:
		return consumeAdToBuy(yard)
	case cms.PayTypeCash:
		if yard.useDiamond {
			return consumeDiamondToBuy(yard)
		} else {
			return consumeCashToBuy(yard)
		}
	case cms.PayTypeItem:
		return consumeItemToBuy(yard)
	case cms.PayTypeFree:
		return serr.CodeNoError, nil
	default:
		return serr.CodeUnavailable, gErrUnknownPayType
	}
}

func consumeAdToBuy(yard *fBuyYard) (serr.ECodeType, error) {
	if err := world.ConsumeAd(yard.s); err != nil {
		return serr.CodeUnavailable, err
	}

	return serr.CodeNoError, nil
}

func consumeCashToBuy(yard *fBuyYard) (serr.ECodeType, error) {
	if gconf.CheatBypassConsumeCash.Load() {
		accumulateSpendCash(yard)
		return serr.CodeNoError, nil
	}

	if !gconf.InAppStore.Enabled {
		return serr.CodeUnavailable, gErrIapClosed
	}

	if len(yard.iap.TransactionId) == 0 {
		return serr.CodeInvalidParam, gErrEmptyTransactionId
	}

	switch yard.iap.IapStore {
	case cms.IapStoreApple:
		return consumeCashToBuyByApple(yard)
	case cms.IapStoreGoogle:
		return consumeCashToBuyByGoogle(yard)
	case cms.IapStoreOneStore:
		return consumeCashToBuyByOneStore(yard)
	case cms.IapStoreGalaxyStore:
		return consumeCashToBuyByGalaxyStore(yard)
	default:
		return serr.CodeInvalidParam, gErrInvalidIapType
	}
}

func accumulateSpendCash(yard *fBuyYard) {
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendCash, yard.price, 0, 0, yard.trackDiff)

	if yard.entry.Row.DiamondDisabled {
		return
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendCashLike, yard.price, 0, 0, yard.trackDiff)
}

func consumeCashToBuyByApple(yard *fBuyYard) (serr.ECodeType, error) {
	respTransaction, isCanceled, err := apple.ValidateReceipt(yard.iap.TransactionId,
		yard.entry.GetAppleProductId())
	if err != nil {
		return serr.CodeIapReceiptError, err
	}
	if isCanceled {
		return serr.CodeIapReceiptError, gErrIapBadState
	}
	receiptJson, err := json.Marshal(respTransaction)
	if err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("marshal receipt: %w", err)
	}
	yard.iap.ProductId = respTransaction.ProductID
	yard.iap.Receipt = receiptJson
	yard.iap.IsValid = true

	accumulateSpendCash(yard)

	return serr.CodeNoError, nil
}

func consumeCashToBuyByGoogle(yard *fBuyYard) (serr.ECodeType, error) {
	response, err := google.ValidateReceipt(yard.iap.TransactionId, yard.entry.GetGoogleProductId())
	if err != nil {
		return serr.CodeIapReceiptError, err
	}
	if response.PurchaseState != 0 {
		return serr.CodeIapReceiptError, gErrIapBadState
	}
	receiptJson, err := json.Marshal(response)
	if err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("marshal receipt: %w", err)
	}
	// 구글은 검증시 product id가 안맞으면 실패 뜨고 응답 패킷에 product id 항목이 비어 있어 원래 요청한 값을 전달
	yard.iap.ProductId = yard.entry.GetGoogleProductId()
	yard.iap.OrderId = response.OrderId
	yard.iap.Receipt = receiptJson
	yard.iap.IsValid = true

	accumulateSpendCash(yard)

	return serr.CodeNoError, nil
}

func consumeCashToBuyByOneStore(yard *fBuyYard) (serr.ECodeType, error) {
	response, _, err := onestore.ValidateReceipt(yard.entry.GetOneStoreProductId(), yard.iap.TransactionId)
	if err != nil {
		return serr.CodeIapReceiptError, err
	}
	if response.PurchaseState != 0 {
		return serr.CodeIapReceiptError, gErrIapBadState
	}

	receiptJson, err := json.Marshal(response)
	if err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("marshal receipt: %w", err)
	}

	// 원스토어의 경우 서버에서 구매확정을 수행한다.
	if err := onestore.ConsumePurchase(yard.entry.GetOneStoreProductId(), yard.iap.TransactionId, response.DeveloperPayload); err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("ConsumePurchase receipt: %w", err)
	}

	yard.iap.ProductId = yard.entry.GetOneStoreProductId()
	yard.iap.OrderId = response.PurchaseId
	yard.iap.Receipt = receiptJson
	yard.iap.IsValid = true

	accumulateSpendCash(yard)

	return serr.CodeNoError, nil
}

func consumeCashToBuyByGalaxyStore(yard *fBuyYard) (serr.ECodeType, error) {
	response, _, err := galaxystore.ValidateReceipt(yard.entry.GetGalaxyStoreProductId(), yard.iap.TransactionId)
	if err != nil {
		return serr.CodeIapReceiptError, err
	}
	if strings.ToLower(response.Status) != "success" {
		return serr.CodeIapReceiptError, gErrIapBadState
	}

	receiptJson, err := json.Marshal(response)
	if err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("marshal receipt: %w", err)
	}

	// 갤럭시스토어의 경우 서버에서 구매확정을 수행한다.
	if err := galaxystore.ConsumePurchase(yard.entry.GetGalaxyStoreProductId(), yard.iap.TransactionId); err != nil {
		return serr.CodeIapReceiptError, fmt.Errorf("ConsumePurchase receipt: %w", err)
	}

	yard.iap.ProductId = yard.entry.GetGalaxyStoreProductId()
	yard.iap.OrderId = response.OrderId
	yard.iap.Receipt = receiptJson
	yard.iap.IsValid = true

	accumulateSpendCash(yard)

	return serr.CodeNoError, nil
}

func consumeDiamondToBuy(yard *fBuyYard) (serr.ECodeType, error) {
	code, err := consumeStackItemToBuy(yard, cms.ItemNoDiamond, int(yard.entry.Row.DiamondAmount))
	if code != serr.CodeNoError {
		return code, err
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendCashLike, yard.price, 0, 0, yard.trackDiff)
	return serr.CodeNoError, nil
}

func consumeItemToBuy(yard *fBuyYard) (serr.ECodeType, error) {
	return consumeStackItemToBuy(yard, yard.entry.Row.PayItemNo, int(yard.entry.Row.PayItemAmount))
}

func consumeStackItemToBuy(yard *fBuyYard,
	itemNo cms.FItemNo, itemAmount int) (serr.ECodeType, error) {

	myInven := yard.s.Store().Inven
	diff := yard.itemDiff

	consumeItem := witem.GetStackable(myInven, itemNo)
	if consumeItem == nil {
		return serr.CodeInsufficientItem, nil
	}

	costAmount := itemAmount * yard.buyCount
	witem.ConsumeStackItemToDiff(consumeItem, costAmount, diff)
	if err := witem.ValidateDiff(yard.c, yard.s, diff); err != nil {
		return serr.CodeInsufficientItem, nil
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem, costAmount, int(consumeItem.Row.No), 0,
		yard.trackDiff)

	return serr.CodeNoError, nil
}

func grantToBuy(yard *fBuyYard) *serr.FError {
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeShopBuy, yard.buyCount, int(yard.entry.Row.No), 0,
		yard.trackDiff)

	if yard.entry.Row.ShopGoodsPackNoRow.UsePost {
		return grantToMailbox(yard)
	} else {
		return grantToInven(yard)
	}
}

func grantToMailbox(yard *fBuyYard) *serr.FError {
	myMailbox := yard.s.Store().Mailbox
	yard.dbMail = wmail.PrepareShopMail(yard.s.UserId(), myMailbox, yard.entry.Row, yard.buyCount)
	if yard.dbMail == nil {
		return serr.New(serr.CodeMailboxFull, nil)
	}
	return nil
}

func grantToInven(yard *fBuyYard) *serr.FError {
	packRow := yard.entry.Row.ShopGoodsPackNoRow

	for _, row := range packRow.ShopGoodsNoRows {
		amount := int(row.ItemAmount) * yard.buyCount
		witem.ShopIncItemGroupToDiff(yard.s, yard.entry.Row, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: amount,
		}, yard.itemDiff)

		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetItem, amount, int(row.ItemNo), 0,
			yard.trackDiff)
	}

	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	return nil
}

func applyBuy(yard *fBuyYard) {
	if yard.itemDiff.OkCount > 0 {
		witem.ApplyToInventory(yard.s, yard.itemDiff)
	}
	if yard.dbMail != nil {
		wmail.ApplyToMailbox(yard.s.Store().Mailbox, yard.dbMail)
	}

	yard.entry.BuyCount = yard.entry.BuyCount + yard.buyCount
	yard.entry.IsLoaded = true

	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)

	if yard.boughtHotDealPackNo != cms.HotDealPackNoInvalid {
		hotDeal, ok := yard.s.Store().Shop.HotDeals[yard.boughtHotDealPackNo]
		if ok {
			hotDeal.Bought = true
		}
	}
}
*/
