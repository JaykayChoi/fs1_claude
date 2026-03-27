package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildBulkBuy(c *gin.Context) {
	packet := &c2l.FSocialGuildBulkBuy{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildBulk) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	// 소모 아이템이 충분한지 확인만 하고 차감은 뒤에서 한다
	consumeItem := witem.GetStackable(s.Store().Inven, cms.ItemNoCrystal)
	tmpGuild := guild.GetGuildByUser(s.UserId())
	// 가격이 음수일 경우 소모가 아닌 획득을 한다.
	if tmpGuild.BulkPrice > 0 {
		if consumeItem == nil {
			rtutil.JsonSerr(c, serr.CodeGeneral)
			return
		}

		if consumeItem.Amount < tmpGuild.BulkPrice {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
	}

	// 길드 처리
	coGuild, err := guild.BulkBuy(s.UserId())
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// build changes
	bulkRow := cms.GuildBulk[coGuild.GuildBulkNo]
	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	if coGuild.BulkPrice > 0 {
		witem.ConsumeStackItemToDiff(consumeItem, int(coGuild.BulkPrice), itemDiff)

		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, int(coGuild.BulkPrice),
			int(coGuild.BulkPrice), 0, trackDiff)
	} else {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    cms.Item[cms.ItemNoCrystal],
			Amount: int(-coGuild.BulkPrice),
		}, itemDiff)
	}

	if bulkRow.ItemNoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    bulkRow.ItemNoRow,
			Amount: int(bulkRow.Amount),
		}, itemDiff)
	}
	if bulkRow.Item2NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    bulkRow.Item2NoRow,
			Amount: int(bulkRow.Amount2),
		}, itemDiff)
	}
	if bulkRow.Item3NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    bulkRow.Item3NoRow,
			Amount: int(bulkRow.Amount3),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SaveItemTrackDiff(s.UserId(), itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	rtutil.Log(c, zapper.Int("BulkPrice", int(coGuild.BulkPrice)))

	// resp
	out := &l2c.FSocialGuildBulkBuy{
		Guild:     coGuild,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
