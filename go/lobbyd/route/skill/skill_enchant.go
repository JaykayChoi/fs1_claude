package skill

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEnchantSkill(c *gin.Context) {
	packet := &c2l.FSkillEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	idSize := len(packet.ItemIds)
	if idSize == 0 || idSize > len(cms.SkillItem) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := validateSkillPresetInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myInven := s.Store().Inven

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	enchantOkCnt := 0

	for _, id := range packet.ItemIds {
		stackItem, skillItemRow, err := isValidSkillItem(myInven, id)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		if stackItem.Lv == 0 {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrZeroLvItem)
			return
		}
		if stackItem.Lv >= int(skillItemRow.MaxLv) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrMaxLvItem)
			return
		}

		lv, cost, errCode :=
			witem.EnchantItem(skillItemRow.EquipEnchantPackNoRow, int(skillItemRow.MaxLv), stackItem.Lv, stackItem.Amount, packet.TillEnd)
		if errCode != serr.CodeNoError {
			rtutil.JsonSerr(c, errCode)
			return
		}

		witem.ConsumeStackItemToDiff(stackItem, cost, itemDiff)
		witem.LvStackItemToDiff(stackItem, lv, itemDiff)

		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, int(cost), int(stackItem.Row.No), 0,
			trackDiff)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeEnchantSkill, stackItem.Amount, 0, 0, trackDiff)
		enchantOkCnt++
	}
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.SaveInventoryWithTrackDiff(s.UserId(), itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	rtutil.Log(c, zapper.Int("EnchantOkCnt", enchantOkCnt))

	out := &l2c.FSkillEnchant{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
