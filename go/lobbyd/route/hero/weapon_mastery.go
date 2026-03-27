package hero

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func getOrCreateWeaponMastery(userId cms.FUserId) (*genv.FWeaponMastery, error) {
	weaponMastery, err := wdb.GetWeaponMastery(userId)
	if err == nil {
		return weaponMastery, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	err = wdb.CreateWeaponMastery(userId)
	if err != nil {
		return nil, err
	}

	myWeaponMastery := genv.NewWeaponMastery()
	return myWeaponMastery, nil
}

func validateWeaponMasteryInProgress(c *gin.Context) (*session.FSession, *genv.FWeaponMastery) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil, nil
	}

	if !wunlock.IsWeaponMasteryUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil, nil
	}

	myHero := s.Store().Hero

	if myHero.WeaponMastery == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil, nil
	}

	return s, myHero.WeaponMastery
}

func checkWeaponMasteryLvUpCost(masteryRow *cms.FWeaponMasteryRow, refundIg genv.IItemGroup, refundCost int,
	oriIg genv.IItemGroup, oriCost int, maxStep int32, maxLv int32, itemAmount int32, candWMSlot *co.FWeaponMasterySlot) (bool, int, int, int32, error) {
	if itemAmount <= 0 {
		return false, 0, 0, 0, nil
	}
	if candWMSlot.Step == maxStep && candWMSlot.Lv == maxLv {
		return false, 0, 0, 0, nil
	}
	row := cms.GetWeaponMasteryEnchant(masteryRow, candWMSlot.Step, candWMSlot.Lv)
	if row == nil {
		err := fmt.Errorf("no weapon mastery enchant row: %d, %d, %d", masteryRow.No, candWMSlot.Step, candWMSlot.Lv)
		return false, 0, 0, 0, err
	}
	if candWMSlot.PaidInstallment > row.ReqItemAmount {
		err := fmt.Errorf("Already leveled up")
		return false, 0, 0, 0, err
	}

	// 이미 적립 중인 금액 차감
	cost := row.ReqItemAmount - candWMSlot.PaidInstallment
	if cost > itemAmount {
		cost = itemAmount
	}

	dirtyFlag := false

	// 보상 아이템 부터 검사
	if refundIg != nil {
		ownedRefundAmount := refundIg.GetAmount()
		if ownedRefundAmount < refundCost {
			return false, 0, 0, 0, fmt.Errorf("refunded more than owned")
		} else if ownedRefundAmount > refundCost {
			refundCostLocal := int32(num.Min(ownedRefundAmount-refundCost, int(cost)))
			cost -= refundCostLocal
			candWMSlot.PaidInstallment += refundCostLocal
			itemAmount -= refundCostLocal
			refundCost += int(refundCostLocal)
			dirtyFlag = true
		}
	}

	// 원래 아이템 검사
	if cost > 0 && oriIg != nil {
		if err := oriIg.CanDecAmount(int(cost) + oriCost); err == nil {
			candWMSlot.PaidInstallment += cost
			itemAmount -= cost
			oriCost += int(cost)
			dirtyFlag = true
		}
	}

	// Calculate results
	if candWMSlot.PaidInstallment == row.ReqItemAmount {
		if candWMSlot.Lv < maxLv {
			candWMSlot.Lv += 1
		} else {
			candWMSlot.Step += 1
			candWMSlot.Lv = 1
		}
		candWMSlot.PaidInstallment = 0
	}

	return dirtyFlag, refundCost, oriCost, itemAmount, nil
}
*/
