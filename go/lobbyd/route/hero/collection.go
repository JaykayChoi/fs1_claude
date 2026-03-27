package hero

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
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fCollectionUnlockYard struct {
	s              *session.FSession
	row            *cms.FCollectionRow
	itemDiff       *genv.FItemDiff
	consumeItemRow *cms.FItemRow
	consumeAmount  int
	consumeItem    *genv.FStackItem
}

type fCollectionEnchantYard struct {
	s              *session.FSession
	row            *cms.FCollectionRow
	entry          co.FCollectionEntry
	itemDiff       *genv.FItemDiff
	consumeItemRow *cms.FItemRow
	consumeAmount  int
	consumeItem    *genv.FStackItem
}

func handleCollectionUnlock(c *gin.Context) {
	packet := &c2l.FHeroCollectionUnlock{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateCollectionUnlock(c, packet)
	if yard == nil {
		return
	}

	myCollection := yard.s.Store().Hero.Collection
	myInven := yard.s.Store().Inven

	if err := wdb.UnlockCollection(yard.s.UserId(), yard.row.No, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry := genv.NewCollectionEntry(yard.row.No)
	myCollection.Entries[yard.row.No] = entry
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMastery)

	rtutil.Log(c, zapper.Int("Star", int(entry.Star)), zapper.Int("Lv", int(entry.Lv)))

	out := &l2c.FHeroCollectionUnlock{
		Entry:      entry,
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func handleCollectionEnchantStar(c *gin.Context) {
	packet := &c2l.FHeroCollectionEnchantStar{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateCollectionEnchantStar(c, packet)
	if yard == nil {
		return
	}

	entry := &yard.entry
	entry.Star += 1

	if srr := doEnchantCollection(yard); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMastery)

	rtutil.Log(c, zapper.Int("Star", int(entry.Star)), zapper.Int("Lv", int(entry.Lv)))

	out := &l2c.FHeroCollectionEnchantStar{
		Entry:      yard.entry,
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleCollectionEnchantLv(c *gin.Context) {
	packet := &c2l.FHeroCollectionEnchantLv{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateCollectionEnchantLv(c, packet)
	if yard == nil {
		return
	}

	entry := &yard.entry
	entry.Lv += 1

	if srr := doEnchantCollection(yard); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMastery)

	rtutil.Log(c, zapper.Int("Star", int(entry.Star)), zapper.Int("Lv", int(entry.Lv)))

	out := &l2c.FHeroCollectionEnchantLv{
		Entry:      yard.entry,
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func validateCollectionUnlock(c *gin.Context,
	packet *c2l.FHeroCollectionUnlock) *fCollectionUnlockYard {

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	collectionRow := cms.Collection[packet.No]
	if collectionRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidCollectionNo)
		return nil
	}

	myCollection := s.Store().Hero.Collection
	if _, ok := myCollection.Entries[packet.No]; ok {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnlocked)
		return nil
	}

	myInven := s.Store().Inven

	consumeItemRow := collectionRow.EnchantMaterialItemNoRows[0]
	consumeAmount := collectionRow.EnchantMaterialAmount[0]
	consumeItem := witem.GetStackable(myInven, consumeItemRow.No)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(consumeItem, int(consumeAmount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fCollectionUnlockYard{
		s:              s,
		row:            collectionRow,
		itemDiff:       itemDiff,
		consumeItemRow: consumeItemRow,
		consumeAmount:  int(consumeAmount),
		consumeItem:    consumeItem,
	}
}

func validateCollectionEnchantStar(c *gin.Context,
	packet *c2l.FHeroCollectionEnchantStar) *fCollectionEnchantYard {

	yard := validateCollectionEnchant(c, packet.No)
	if yard == nil {
		return nil
	}

	if hasMaxStar(yard.entry.Star, yard.row) {
		rtutil.JsonSerr(c, serr.CodeMaxEnchantLv)
		return nil
	}

	yard.consumeItemRow = yard.row.EnchantMaterialItemNoRows[yard.entry.Star]
	yard.consumeAmount = int(yard.row.EnchantMaterialAmount[yard.entry.Star])
	yard.consumeItem = witem.GetStackable(yard.s.Store().Inven, yard.consumeItemRow.No)
	if yard.consumeItem == nil || yard.consumeItem.Amount < yard.consumeAmount {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	convRow := yard.row.ConversionNoRow
	if convRow != nil && yard.entry.Star+1 == convRow.ReqStar {
		witem.ConsumeStackItemToDiff(yard.consumeItem, yard.consumeItem.Amount, yard.itemDiff)
		convAmount := yard.consumeItem.Amount - yard.consumeAmount
		if convAmount > 0 {
			witem.IncItemGroupToDiff(yard.s, &genv.FItem{
				Row:    convRow.OutItemNoRow,
				Amount: convAmount,
			}, yard.itemDiff)
		}
	} else {
		witem.ConsumeStackItemToDiff(yard.consumeItem, yard.consumeAmount, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return yard
}

func validateCollectionEnchantLv(c *gin.Context,
	packet *c2l.FHeroCollectionEnchantLv) *fCollectionEnchantYard {

	yard := validateCollectionEnchant(c, packet.No)
	if yard == nil {
		return nil
	}

	if yard.entry.Lv >= cms.GetCollectionMaxLv() {
		rtutil.JsonSerr(c, serr.CodeMaxEnchantLv)
		return nil
	}

	lvRow := cms.CollectionLvArr[yard.entry.Lv-1]
	yard.consumeItemRow = lvRow.MaterialItemNoRow
	yard.consumeAmount = int(lvRow.MaterialAmount)
	yard.consumeItem = witem.GetStackable(yard.s.Store().Inven, yard.consumeItemRow.No)
	if yard.consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	witem.ConsumeStackItemToDiff(yard.consumeItem, yard.consumeAmount, yard.itemDiff)
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return yard
}

func validateCollectionEnchant(c *gin.Context, no cms.FCollectionNo) *fCollectionEnchantYard {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	collectionRow := cms.Collection[no]
	if collectionRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidCollectionNo)
		return nil
	}

	myCollection := s.Store().Hero.Collection
	entry, ok := myCollection.Entries[no]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return &fCollectionEnchantYard{
		s:        s,
		row:      collectionRow,
		entry:    entry,
		itemDiff: genv.NewItemDiff(),
	}
}

func doEnchantCollection(yard *fCollectionEnchantYard) *serr.FError {
	if err := wdb.EnchantCollection(yard.s.UserId(), &yard.entry, yard.itemDiff); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	myCollection := yard.s.Store().Hero.Collection

	myCollection.Entries[yard.row.No] = yard.entry
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	return nil
}

func hasMaxStar(star int32, row *cms.FCollectionRow) bool {
	return star >= int32(len(row.EnchantMaterialItemNoRows))
}
*/
