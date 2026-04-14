package item

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

func handleCombine(c *gin.Context) {
	packet := &c2l.FItemCombine{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateInvenInProgress(c)
	if s == nil {
		return
	}

	// Verify the validity of the parameters.
	// TODO: Temporarily, a recipe number is used as an item number.
	if cms.FItemNo(packet.Recipe) != cms.ItemNoMachiAntenna1 {
		rtutil.JsonSerr(c, serr.CodeItemCombineNoRecipe)
		return
	}
	if packet.TryCnt <= 0 {
		err := fmt.Errorf("Try count must be greater than zero: %d", packet.TryCnt)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	targetItemNo := cms.ItemNoMachiAntenna1
	srcItemNo := cms.ItemNoMachiAntenna0
	cost := int(cms.ItemCombineMachiCost * packet.TryCnt)

	rtutil.Log(c, zapper.Int("TargetItemNo", int(targetItemNo)), zapper.Int("SrcItemNo", int(srcItemNo)),
		zapper.Int("TotalCost", cost), zapper.Int("Count", int(packet.TryCnt)))

	itemDiff := genv.NewItemDiff()

	if !world.ExchangeStackItemWithNo(c, s, srcItemNo, cost, targetItemNo, int(packet.TryCnt), itemDiff) {
		return
	}

	out := &l2c.FItemCombine{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleDpTransform(c *gin.Context) {
	packet := &c2l.FItemDpTransform{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateInvenInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven

	targetItemRow := cms.Item[packet.ItemNo]
	if targetItemRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no cms item"))
		return
	}

	if !canDpTransformItem(targetItemRow) {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no dp transform possible"))
		return
	}

	ig := myInven.MapByItemNo[targetItemRow.No]
	if ig == nil || ig.GetAmount() < 1 {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no item in inven"))
		return
	}

	transMap := myInven.DpTransformedItems
	if transMap[targetItemRow.No] {
		rtutil.JsonSerrWithError(c, serr.CodeAlreadySelected, errors.New("already dp transformed"))
		return
	}

	itemNos := container.MapKeyToSlice(transMap)
	itemNos = append(itemNos, targetItemRow.No)

	if err := wdb.SaveDpTransformedItems(s.UserId(), itemNos); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	transMap[targetItemRow.No] = true

	world.SetHeroStatDirty(s, genv.UserStatFlagMastery)

	out := &l2c.FItemDpTransform{
		ItemNo: packet.ItemNo,
	}

	c.JSON(http.StatusOK, out)
}

func handleCancelDpTransform(c *gin.Context) {
	packet := &c2l.FItemDpTransform{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateInvenInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven

	targetItemRow := cms.Item[packet.ItemNo]
	if targetItemRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no cms item"))
		return
	}

	if !canDpTransformItem(targetItemRow) {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no dp transform possible"))
		return
	}

	ig := myInven.MapByItemNo[targetItemRow.No]
	if ig == nil || ig.GetAmount() < 1 {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, errors.New("no item in inven"))
		return
	}

	transMap := myInven.DpTransformedItems
	if !transMap[targetItemRow.No] {
		rtutil.JsonSerrWithError(c, serr.CodeAlreadySelected, errors.New("already dp transformed"))
		return
	}

	itemNos := make([]cms.FItemNo, 0, len(transMap)-1)
	for no := range transMap {
		if no != targetItemRow.No {
			itemNos = append(itemNos, no)
		}
	}

	if err := wdb.SaveDpTransformedItems(s.UserId(), itemNos); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	delete(transMap, targetItemRow.No)

	world.SetHeroStatDirty(s, genv.UserStatFlagMastery)

	out := &l2c.FItemDpTransform{
		ItemNo: packet.ItemNo,
	}

	c.JSON(http.StatusOK, out)
}

func handleUnbox(c *gin.Context) {
	packet := &c2l.FItemUnbox{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateInvenInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven
	fromAmount := int(packet.FromAmount)

	ig := myInven.MapByItemNo[packet.FromItemNo]
	if ig == nil || ig.GetAmount() < fromAmount {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, errors.New("no item in inven"))
		return
	}

	fromRow := ig.GetRow()
	boxRow := fromRow.ItemBoxNoRow

	if boxRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, errors.New("item is not item box"))
		return
	}

	toIndex := slices.Index(boxRow.ExchangeItemNo, packet.ToItemNo)
	if toIndex == -1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, errors.New("to item is not valid"))
		return
	}

	itemDiff := genv.NewItemDiff()
	toRow := boxRow.ExchangeItemNoRows[toIndex]
	toAmount := int(boxRow.ExchangeRatio) * fromAmount

	if !world.ExchangeStackItem(c, s, fromRow, fromAmount, toRow, toAmount, itemDiff) {
		return
	}

	out := &l2c.FItemUnbox{
		FromItemNo: fromRow.No,
		FromAmount: int32(fromAmount),
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func canDpTransformItem(row *cms.FItemRow) bool {
	if row.MateNoRow != nil {
		return row.MateNoRow.OverrideEquipAttributePackNoRow != nil
	}

	if row.EquipNoRow != nil {
		return row.EquipNoRow.OverrideEquipAttributePackNo1Row != nil
	}

	return false
}
*/
