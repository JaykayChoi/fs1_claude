package item

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"

	"github.com/gin-gonic/gin"
)

func GiveInitialItems(c *gin.Context, s *session.FSession) error {
	if len(cms.DefaultItemArr) == 0 {
		return nil
	}

	itemDiff := genv.NewItemDiff()

	for _, v := range cms.DefaultItemArr {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    v.ItemNoRow,
			Amount: int(v.Amount),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return err
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		return fmt.Errorf("failed to save initial items: %w", err)
	}

	witem.ApplyToInventory(s, itemDiff)

	if len(itemDiff.OverflowItems) != 0 {
		return fmt.Errorf("failed to apply initial items: %v", itemDiff.OverflowItems)
	}

	return nil
}

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/item/combine", handleCombine)
	secure.POST("/item/enchantEquip", handleEnchantEquip)
	secure.POST("/item/enchantEquipWithCommon", handleEnchantEquipWithCommon)
	secure.POST("/item/enchantMaxLvEquip", handleEnchantMaxLvEquip)
	secure.POST("/item/setEquip", handleSetEquip)
	secure.POST("/item/unsetEquip", handleUnsetEquip)
	secure.POST("/item/equipRewards", handleEquipRewards)
	secure.POST("/item/changeLock", handleChangeLock)
	secure.POST("/item/enchantOpt", handleEnchantOpt)
	secure.POST("/item/dpTransform", handleDpTransform)
	secure.POST("/item/cancelDpTransform", handleCancelDpTransform)
	secure.POST("/item/unbox", handleUnbox)
	secure.POST("/item/status", handleStatus)
}

func validateInvenInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	return s
}

func validateEquipInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myHero := s.Store().User

	if myHero.Equip == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}

	return s
}

func giveInitialItems(c *gin.Context, s *session.FSession) error {
	if len(gconf.UserInitialItems) == 0 {
		return nil
	}

	itemDiff := genv.NewItemDiff()

	for _, v := range gconf.UserInitialItems {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    v.Row,
			Amount: v.Amount,
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return err
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		return fmt.Errorf("Failed to save initial items: %w", err)
	}

	witem.ApplyToInventory(s, itemDiff)

	if len(itemDiff.OverflowItems) != 0 {
		return fmt.Errorf("Failed to apply initial items: %v", itemDiff.OverflowItems)
	}

	return nil
}

func giveBasicEquipItems(c *gin.Context, s *session.FSession) error {
	itemDiff := genv.NewItemDiff()

	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    world.MagicDefaultEquip.ItemNoRow,
		Amount: 1,
	}, itemDiff)

	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    world.PhysicalDefaultEquip.ItemNoRow,
		Amount: 1,
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return err
	}

	if err := wdb.CreateEquipItem(s.UserId(), itemDiff, &world.DefaultEquipNos); err != nil {
		return fmt.Errorf("Failed to save basic equip items: %w", err)
	}

	// Apply to Inventory
	witem.ApplyToInventory(s, itemDiff)
	if len(itemDiff.OverflowItems) != 0 {
		return fmt.Errorf("Failed to apply basic equip items: %v", itemDiff.OverflowItems)
	}

	return nil
}

func isValidEquipItem(myInven *genv.FInven, id cms.FItemId) (*genv.FStackItem, *cms.FEquipRow, error) {
	item := myInven.MapByItemId[id]
	if item == nil {
		return nil, nil, fmt.Errorf("no item found in inventory with id: %d", id)
	}
	stackItem := item.ToStackItem()
	if stackItem == nil {
		return nil, nil, fmt.Errorf("non-stackable item with id: %d", id)
	}
	equipRow := stackItem.GetRow().EquipNoRow
	if equipRow == nil {
		return nil, nil, fmt.Errorf("no equip item with id: %d", id)
	}

	return stackItem, equipRow, nil
}
*/
