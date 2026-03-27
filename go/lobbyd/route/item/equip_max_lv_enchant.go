package item

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"sort"

	"github.com/elliotchance/orderedmap/v2"
	"github.com/gin-gonic/gin"
)

type fEquipEnchantAction struct {
	// key
	no cms.FItemNo
	// to be changed value
	amount int
	lv     int
	// original value
	stackItem *genv.FStackItem
	// cms data
	equipRow *cms.FEquipRow
}

func handleEnchantMaxLvEquip(c *gin.Context) {
	packet := &c2l.FEquipMaxLvEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	idSize := len(packet.ItemIds)
	if idSize == 0 || idSize > len(cms.Equip) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := validateEquipInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myInven := s.Store().Inven

	actionList := make([]*fEquipEnchantAction, 0, len(packet.ItemIds))
	for _, id := range packet.ItemIds {
		item := myInven.MapByItemId[id]
		if item == nil {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		stackItem := item.ToStackItem()
		if stackItem == nil {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		equipRow := stackItem.GetRow().EquipNoRow
		if equipRow == nil {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		if stackItem.Lv != int(equipRow.MaxLv) {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}

		itemNo := item.GetRow().No
		actionList = append(actionList, &fEquipEnchantAction{
			no:        itemNo,
			amount:    stackItem.Amount,
			lv:        stackItem.Lv,
			stackItem: stackItem,
			equipRow:  equipRow,
		})
	}
	// equip no가 작은 값에서 큰값으로 정렬한다.
	sort.Slice(actionList, func(i, j int) bool {
		return cms.FItemNo(actionList[i].equipRow.No) < cms.FItemNo(actionList[j].equipRow.No)
	})

	equipActions := orderedmap.NewOrderedMap[cms.FItemNo, *fEquipEnchantAction]()
	for _, action := range actionList {
		// set 순서는 equip no가 작은것부터 큰것 순서로 진행하나 ordered map의 키값은 equip no가 아닌 item no이다.
		equipActions.Set(action.no, action)
	}

	itemDiff := genv.NewItemDiff()

	transformOkCnt := 0
	for elem := equipActions.Front(); elem != nil; elem = elem.Next() {
		temp := elem.Value
		cost, reward, err := transformEquip(temp.equipRow, temp.amount, packet.TillEnd)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		if cost > 0 {
			witem.ConsumeStackItemToDiff(temp.stackItem, int(cost), itemDiff)
		}
		witem.IncItemGroupToDiff(s, reward, itemDiff)
		transformOkCnt++
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	rtutil.Log(c, zapper.Int("TransformOkCnt", transformOkCnt))

	out := &l2c.FEquipMaxLvEnchant{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func transformEquip(equipRow *cms.FEquipRow, inAmount int, tillEnd bool) (int, *genv.FItem, error) {
	if equipRow.MaxLvAfterAmount == 0 {
		return 0, nil, nil
	}

	cnt := genv.EstimateAllowedMaxLvEquipEnchantCount(equipRow, inAmount)
	if cnt == 0 {
		return 0, nil, fmt.Errorf("equip count(%d) < required count(%d)", inAmount, equipRow.MaxLvAfterAmount)
	}

	if !tillEnd {
		cnt = 1
	}

	cost := cnt * int(equipRow.MaxLvAfterAmount)
	ret := &genv.FItem{
		Row:    equipRow.MaxLvAfterBonusItemNoRow,
		Amount: cnt * int(equipRow.MaxLvAfterBonusItemAmount),
	}

	return cost, ret, nil
}
*/
