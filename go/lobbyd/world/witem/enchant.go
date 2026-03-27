package witem

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/serr"
)

func EnchantItem(enchantPackRow *cms.FEquipEnchantPackRow, maxLv int, inLv int, inAmount int, tillEnd bool) (int, int, serr.ECodeType) {
	errCode := serr.CodeNoError
	lv := inLv
	cost := 0

	for lv < maxLv {
		// 차감할 아이템이 cost 만큼 있고 적용할 동일한 아이템이 있어야 하므로 아이템 갯수는 cost + 1 이 되어야 함
		reqCost := cost + cms.GetEnchantCost(enchantPackRow, lv)
		if inAmount < reqCost+1 {
			if !tillEnd {
				errCode = serr.CodeInsufficientItem
			}
			break
		}

		cost = reqCost
		// enchanted item
		lv++

		if !tillEnd {
			break
		}
	}

	if lv == inLv {
		errCode = serr.CodeInsufficientItem
	}

	return lv, cost, errCode
}
*/
