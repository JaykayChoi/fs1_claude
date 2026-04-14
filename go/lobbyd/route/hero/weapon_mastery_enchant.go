package hero

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEnchantWeaponMastery(c *gin.Context) {
	packet := &c2l.FWeaponMasteryEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !cms.IsValidWeaponMasteryType(int32(packet.MasteryType)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	maxSlot := int32(cms.GetWeaponMasteryMaxSlots(packet.MasteryType))
	if packet.MasterySlot <= 0 || packet.MasterySlot > maxSlot {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	refundItem := cms.GetWeaponMasteryRefundItem(packet.MasteryType)
	if refundItem == nil {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return
	}

	s, myWeaponMastery := validateWeaponMasteryInProgress(c)
	if s == nil || myWeaponMastery == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myInven := s.Store().Inven

	weaponMasterySlot, ok := myWeaponMastery[packet.MasteryType][packet.MasterySlot]
	if !ok {
		err := fmt.Errorf("no mastery slot: %d", packet.MasterySlot)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	masteryRow := cms.GetWeaponMastery(packet.MasteryType, packet.MasterySlot)
	enchantPackRow := masteryRow.EnchantPackNoRow
	maxStep := enchantPackRow.MaxStep
	maxLv := enchantPackRow.MaxLvs[maxStep] // 현재 cms 데이터 상으로는 모든 step의 maxLv이 10으로 동일하나 최대 step에서의 maxLv을 명시적으로 정확히 지정한다.

	if !wunlock.IsWeaponMasterySlotUnlocked(masteryRow.UnlockNoRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}
	if weaponMasterySlot.Step == maxStep && weaponMasterySlot.Lv == maxLv {
		err := fmt.Errorf("weapon mastery already reached max step and lv")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	refundIg := myInven.MapByItemNo[refundItem.No]
	refundCost := 0
	// 아이템 번호는 동일하다 (수량은 스텝, 레벨마다 다름)
	oriIg := myInven.MapByItemNo[cms.GetWeaponMasteryEnchant(masteryRow, 0, 1).ReqItemNo]
	oriCost := 0

	candWMSlot := weaponMasterySlot
	itemAmount := packet.ItemAmount

	for {
		// 무기 전문화에 필요한 비용 계산
		// 전문화시 받는 리셋시 돌려받는 아이템이 있을 경우 이부터 사용한다.
		enchanted, candRefundCost, candOriCost, candItemAmount, err := checkWeaponMasteryLvUpCost(masteryRow, refundIg, refundCost, oriIg, oriCost, maxStep, maxLv, itemAmount, candWMSlot)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
			return
		}
		if !enchanted {
			break
		}
		refundCost = candRefundCost
		oriCost = candOriCost
		itemAmount = candItemAmount
	}

	if refundCost <= 0 && oriCost <= 0 {
		err := fmt.Errorf("there was no enchant")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	if refundCost > 0 {
		igRefundItem := refundIg.ToStackItem()
		witem.ConsumeStackItemToDiff(igRefundItem, refundCost, itemDiff)
	}

	if oriCost > 0 {
		igItem := oriIg.ToStackItem()
		witem.ConsumeStackItemToDiff(igItem, oriCost, itemDiff)

		trackingType := cms.TrackingTypeSpendItemWeaponMasteryMagic
		if packet.MasteryType == cms.WeaponMasteryTypePhysical {
			trackingType = cms.TrackingTypeSpendItemWeaponMasteryPhysical
		}
		wtrack.AccumulateToDiff(s, trackingType, oriCost, 0, 0, trackDiff)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, oriCost, int(igItem.Row.No), 0, trackDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.EnchantWeaponMastery(s.UserId(), packet.MasteryType, int(packet.MasterySlot),
		candWMSlot.Step, candWMSlot.Lv, candWMSlot.PaidInstallment, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	weaponMasterySlot.Step = candWMSlot.Step
	weaponMasterySlot.Lv = candWMSlot.Lv
	weaponMasterySlot.PaidInstallment = candWMSlot.PaidInstallment
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	world.SetHeroStatDirty(s, genv.UserStatFlagMastery)

	rtutil.Log(
		c,
		zapper.String("Type", packet.MasteryType.String()),
		zapper.Int("Slot", int(packet.MasterySlot)),
		zapper.Int("Step", int(weaponMasterySlot.Step)),
		zapper.Int("Lv", int(weaponMasterySlot.Lv)),
	)

	out := &l2c.FWeaponMasteryEnchant{
		MasteryType:     packet.MasteryType,
		MasterySlot:     packet.MasterySlot,
		Step:            weaponMasterySlot.Step,
		Lv:              weaponMasterySlot.Lv,
		PaidInstallment: weaponMasterySlot.PaidInstallment,
		ItemDiff:        witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff:       genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
