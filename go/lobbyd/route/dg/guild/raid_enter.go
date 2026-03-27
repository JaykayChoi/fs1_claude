package dg_guild

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package dg_guild

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEnterRaid(c *gin.Context) {
	packet := &c2l.FDgEnterGuildRaid{}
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
	myInven := s.Store().Inven
	myDungeon := s.Store().Dungeon

	g := guild.GetGuildByUser(s.UserId())
	if g == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	// 길드 가입한 날에는 레이드 참여 불가
	if errCode := checkJoinConstraints(s.UserId()); errCode != serr.CodeNoError {
		rtutil.JsonSerr(c, errCode)
		return
	}

	dgGuildRaid, err := guild.GetDgGuildRaid(g.GuildId, s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if dgGuildRaid.WeeklyResetCounter != packet.WeeklyResetCounter {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("weekly reset counter mismatch: %d != %d", dgGuildRaid.WeeklyResetCounter, packet.WeeklyResetCounter))
		return
	}
	if dgGuildRaid.GuildRaidRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("no available guild raid exists"))
		return
	}

	ticketRow := dgGuildRaid.GuildRaidRow.GuildRaidPackNoRow.ContentTicketNoRow
	if ticketRow != nil {
		costAmount := 1
		costItemNo := ticketRow.TicketItemNo
		// Check ticket count
		consumeItem := witem.GetStackable(myInven, costItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(costAmount) != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientTicket, fmt.Errorf("no item: %d", costItemNo))
			return
		}
	}

	stageRow, spawnWaves, err := getStageSpawnInfos(dgGuildRaid.GuildRaidRow, s.Store().Hero, s.Store().Inven)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myDungeon.GuildRaid = dgGuildRaid

	out := &l2c.FDgEnterGuildRaid{
		NeedReEnter: (dgGuildRaid.GuildRaidRow.No != packet.GuildRaidNo),
		GuildRaidNo: dgGuildRaid.GuildRaidRow.No,
		StartDamage: dgGuildRaid.CurAccDamage,
		SpawnWaves:  spawnWaves,
	}
	if stageRow != nil {
		out.StageNo = stageRow.No
	}

	c.JSON(http.StatusOK, out)
}

func checkJoinConstraints(userId cms.FUserId) serr.ECodeType {
	joinRc := guild.GetUserGuildJoinDailyResetCounter(userId)
	curRc := world.ResetCounter(cms.ResetContentGuildDaily)
	if joinRc == int32(curRc) {
		return serr.CodeGuildJoinDayRestricted
	}

	return serr.CodeNoError
}
*/
