package item

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrInvalidItemLock = errors.New("invalid item lock")
var gErrUnenchantableGrade = errors.New("unenchantable grade")

type fEnchantOptYard struct {
	c        *gin.Context
	s        *session.FSession
	item     *genv.FUniqueItem
	itemDiff *genv.FItemDiff
	optObj   any
}

func handleChangeLock(c *gin.Context) {
	packet := &c2l.FItemChangeLock{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateInvenInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven

	item := myInven.MapByItemId[packet.ItemId]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return
	}

	optObj, pLockTarget, err := getOptLockTarget(item, packet.ItemLock)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if *pLockTarget && packet.Locked {
		rtutil.JsonSerr(c, serr.CodeAlreadyLocked)
		return
	}
	if !*pLockTarget && !packet.Locked {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnlocked)
		return
	}

	*pLockTarget = packet.Locked

	itemDiff := genv.NewItemDiff()
	witem.OptUniqueItemToDiff(item.ToUniqueItem(), optObj, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	userId := s.UserId()

	if err := wdb.SaveInventory(userId, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	rtutil.Log(c, zapper.Int("itemId", int(packet.ItemId)),
		zapper.Int("ItemNo", int(item.GetRow().No)),
		zapper.Bool("Locked", packet.Locked),
		zapper.Int("ItemLock", int(packet.ItemLock)))

	out := &l2c.FItemChangeLock{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleEnchantOpt(c *gin.Context) {
	packet := &c2l.FItemEnchantOpt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEnchantOpt(c, packet)
	if yard == nil {
		return
	}

	if err := doEnchantOpt(yard); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	userId := yard.s.UserId()

	if err := wdb.SaveInventory(userId, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)

	rtutil.Log(c, zapper.Int("itemId", int(packet.ItemId)),
		zapper.Int("ItemNo", int(yard.item.GetRow().No)))

	out := &l2c.FItemEnchantOpt{
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

// only unique item of maseki can be locked
func getOptLockTarget(item genv.IItem, itemLock cms.EItemLock) (any, *bool, error) {
	uitem := item.ToUniqueItem()
	if uitem == nil {
		return nil, nil, rtutil.GErrInvalidItemType
	}

	switch uitem.GetRow().ItemType {
	case cms.ItemTypeMaseki:
		return getMasekiOptLockTarget(uitem, itemLock)
	default:
		return nil, nil, rtutil.GErrInvalidItemType
	}
}

func getMasekiOptLockTarget(uitem *genv.FUniqueItem, itemLock cms.EItemLock) (any, *bool, error) {
	srcOpt := uitem.OptObj.(*co.FUniqueItemOptMs)
	dstOpt := &co.FUniqueItemOptMs{}
	*dstOpt = *srcOpt

	var pLockTarget *bool
	switch itemLock {
	case cms.ItemLockDecompose:
		pLockTarget = &dstOpt.DecomposeLocked
	case cms.ItemLockEnchant:
		pLockTarget = &dstOpt.EnchantLocked
	default:
		return nil, nil, gErrInvalidItemLock
	}

	return dstOpt, pLockTarget, nil
}

func validateEnchantOpt(c *gin.Context, packet *c2l.FItemEnchantOpt) *fEnchantOptYard {
	s := validateInvenInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven

	item := myInven.MapByItemId[packet.ItemId]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return nil
	}

	uitem := item.ToUniqueItem()
	if uitem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidItemType)
		return nil
	}

	return &fEnchantOptYard{
		c:        c,
		s:        s,
		item:     uitem,
		itemDiff: genv.NewItemDiff(),
	}
}

func doEnchantOpt(yard *fEnchantOptYard) *serr.FError {
	var err *serr.FError

	switch yard.item.GetRow().ItemType {
	case cms.ItemTypeMaseki:
		err = enchantMaseki(yard)
	default:
		return serr.New(serr.CodeInvalidParam, rtutil.GErrInvalidItemType)
	}

	if err != nil {
		return err
	}

	witem.OptUniqueItemToDiff(yard.item, yard.optObj, yard.itemDiff)

	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	return nil
}

func enchantMaseki(yard *fEnchantOptYard) *serr.FError {
	optionRow := cms.GetMasekiOptionByItemGrade(yard.item.GetRow().ItemGrade)
	if optionRow.OptionCount3 == 0 {
		return serr.New(serr.CodeInvalidParamIgnored, gErrUnenchantableGrade)
	}

	consumeItem := witem.GetStackable(yard.s.Store().Inven, optionRow.EnchantItemNo)
	if consumeItem == nil {
		return serr.New(serr.CodeItemNotFound, nil)
	}

	costAmount := int(optionRow.EnchantItemAmount)

	witem.ConsumeStackItemToDiff(consumeItem, costAmount, yard.itemDiff)
	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	srcOpt := yard.item.OptObj.(*co.FUniqueItemOptMs)
	if srcOpt.EnchantLocked {
		return serr.New(serr.CodeUnlockFirst, nil)
	}

	dstOpt := &co.FUniqueItemOptMs{}
	*dstOpt = *srcOpt

	witem.EnchantMaseki(yard.item.GetRow(), yard.s.Rng(), dstOpt)
	yard.optObj = dstOpt

	return nil
}
*/
