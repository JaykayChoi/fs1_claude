package dg_guild

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package dg_guild

import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleFetchRaidClearRewards(c *gin.Context) {
	packet := &c2l.FDgFetchGuildRaidClearRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	g := guild.GetGuildByUser(s.UserId())
	if g == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	itemDiff := genv.NewItemDiff()

	lastWinRaidRow, rewardedRaidRow, rewardItems := guild.GetGuildRaidClearRewardItems(g.GuildId, s.UserId())

	if len(rewardItems) > 0 {
		for _, rewardItem := range rewardItems {
			witem.IncItemGroupToDiff(s, &rewardItem, itemDiff)
		}

		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		var err error
		rewardedRaidRow, err = guild.FetchClearRewards(g.GuildId, s.UserId(), itemDiff)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		witem.ApplyToInventory(s, itemDiff)
	}

	out := &l2c.FDgFetchGuildRaidClearRewards{
		GuildId:  g.GuildId,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if lastWinRaidRow != nil {
		out.LastWinGuildRaidNo = lastWinRaidRow.No
	}
	if rewardedRaidRow != nil {
		out.RewardedRaidNo = rewardedRaidRow.No
	}

	c.JSON(http.StatusOK, out)
}
*/
