package hero

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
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

func handleResetWeaponMastery(c *gin.Context) {
	packet := &c2l.FWeaponMasteryReset{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, myWeaponMastery := validateWeaponMasteryInProgress(c)
	if s == nil || myWeaponMastery == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if !cms.IsValidWeaponMasteryType(int32(packet.MasteryType)) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("invalid weapon mastery type: %d", packet.MasteryType))
		return
	}

	itemDiff := genv.NewItemDiff()

	wmSlots := myWeaponMastery[packet.MasteryType]
	if wmSlots == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("no weapon mastery: %d", packet.MasteryType))
		return
	}

	refundedItem := refundWeaponMasteryEnchantCostByReset(packet.MasteryType, wmSlots)
	if refundedItem != nil && refundedItem.Amount > 0 {
		witem.IncItemGroupToDiff(s, refundedItem, itemDiff)
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	if err := wdb.ResetWeaponMastery(s.UserId(), packet.MasteryType, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	s.Store().User.WeaponMastery.Reset(packet.MasteryType)

	world.SetHeroStatDirty(s, genv.UserStatFlagMastery)

	out := &l2c.FWeaponMasteryReset{
		MasteryType: packet.MasteryType,
		ItemDiff:    witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func refundWeaponMasteryEnchantCostByReset(wmType cms.EWeaponMasteryType, wmSlots map[int32]*co.FWeaponMasterySlot) *genv.FItem {
	var row = cms.GetWeaponMasteryRefundItem(wmType)
	if row == nil {
		return nil
	}

	amount := 0
	for _, wms := range wmSlots {
		masteryRow := cms.GetWeaponMastery(wmType, wms.MasterySlot)
		enchantCost := calWeaponMasteryEnchantAccCost(masteryRow, wms.Step, wms.Lv)
		amount += (enchantCost + int(wms.PaidInstallment))
	}

	return &genv.FItem{
		Row:    row,
		Amount: amount,
	}
}

func calWeaponMasteryEnchantAccCost(wmRow *cms.FWeaponMasteryRow, step int32, lv int32) int {
	ret := 0

	// Step 0, Lv 1이 초기값이다.
	// 이전 스텝에서는 모든 레벨을 계산
	for i := int32(0); i < step; i++ {
		maxLv := wmRow.EnchantPackNoRow.MaxLvs[i]
		for j := int32(1); j <= maxLv; j++ {
			enchantRow := cms.GetWeaponMasteryEnchant(wmRow, i, j)
			if enchantRow == nil {
				continue
			}
			ret += int(enchantRow.ReqItemAmount)
		}
	}
	// 현재 스텝에서는 이전 레벨까지 계산
	for j := int32(1); j < lv; j++ {
		enchantRow := cms.GetWeaponMasteryEnchant(wmRow, step, j)
		if enchantRow == nil {
			continue
		}
		ret += int(enchantRow.ReqItemAmount)
	}

	return ret
}
*/
