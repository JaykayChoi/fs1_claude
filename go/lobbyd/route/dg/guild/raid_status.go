package dg_guild

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package dg_guild

import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRaidStatus(c *gin.Context) {
	packet := &c2l.FDgGuildRaidStatus{}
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
		out := &l2c.FDgGuildRaidStatus{}
		c.JSON(http.StatusOK, out)
		return
	}

	guild.TryResetGuildRaid()

	dgGuildRaid, err := guild.GetDgGuildRaid(g.GuildId, s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	guildNo := cms.GuildRaidNoInvalid
	if dgGuildRaid.GuildRaidRow != nil {
		guildNo = dgGuildRaid.GuildRaidRow.No
	}

	out := &l2c.FDgGuildRaidStatus{
		GuildId:            dgGuildRaid.GuildId,
		WeeklyResetCounter: dgGuildRaid.WeeklyResetCounter,
		GuildRaidNo:        guildNo,
		SupportTokenCnt:    dgGuildRaid.SupportTokenCnt,
		CurAccDamage:       dgGuildRaid.CurAccDamage,
		WinAccDamage:       dgGuildRaid.WinAccDamage,
		LastWinUs:          cms.FI64Id(dgGuildRaid.LastWinTime.Unix()),
		UnrewardedBossCnt:  dgGuildRaid.UnrewardedBossCnt,
		InGuildRank:        dgGuildRaid.InGuildRank,
	}
	if dgGuildRaid.LastWinGuildRaidRow != nil {
		out.LastWinGuildRaidNo = dgGuildRaid.LastWinGuildRaidRow.No
	}
	if dgGuildRaid.RewardedRaidRow != nil {
		out.RewardedRaidNo = dgGuildRaid.RewardedRaidRow.No
	}

	c.JSON(http.StatusOK, out)
}
*/
