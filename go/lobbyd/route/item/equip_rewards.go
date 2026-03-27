package item

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEquipRewards(c *gin.Context) {
	packet := &c2l.FEquipRewards{}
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

	changedSItems, items, err := getFirstEquipRewards(myInven, packet.ItemIds)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	lvUpIds := make([]cms.FItemId, 0, len(changedSItems))
	itemDiff := genv.NewItemDiff()

	for _, src := range changedSItems {
		lvUpIds = append(lvUpIds, src.Id)
		witem.LvStackItemToDiff(src, 1, itemDiff)
	}
	for _, src := range items {
		witem.IncItemGroupToDiff(s, src, itemDiff)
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

	out := &l2c.FEquipRewards{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

// itemDiff로 전달하는게 목적이고 itemDiff에서 합쳐주므로 여기서는 slice에 append만 한다.
// 주어진 id 중 하나라도 실패하면 에러를 반환한다.
func getFirstEquipRewards(myInven *genv.FInven,
	ids []cms.FItemId) ([]*genv.FStackItem, []*genv.FItem, error) {

	changedSItems := make([]*genv.FStackItem, 0, len(ids))
	rewards := make([]*genv.FItem, 0)

	for _, id := range ids {
		stackItem, equipRow, err := isValidEquipItem(myInven, id)
		if err != nil {
			return changedSItems, rewards, err
		}
		if stackItem.Lv != 0 {
			return changedSItems, rewards, rtutil.GErrNonZeroLvItem
		}

		// 초기 보상이 없는 장비는 레벨이 1로 생성되므로 레벨 0 장비는 항상 보상이 있어야 함
		if equipRow.FirstRewardItemNoRow == nil {
			return changedSItems, rewards, rtutil.GErrNoRewardItem
		}

		changedSItems = append(changedSItems, stackItem)
		rewards = append(rewards, &genv.FItem{
			Row:    equipRow.FirstRewardItemNoRow,
			Amount: int(equipRow.FirstRewardItemAmount),
		})
	}

	return changedSItems, rewards, nil
}
*/
