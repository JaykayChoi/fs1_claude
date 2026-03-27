package dg_guild

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package dg_guild

import (
	"fs1/cms"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wdg"
	"fs1/proto/co"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/dg/guild/enterRaid", handleEnterRaid)
	secure.POST("/dg/guild/endRaid", handleEndRaid)
	secure.POST("/dg/guild/raidStatus", handleRaidStatus)
	secure.POST("/dg/guild/fetchRaidClearRewards", handleFetchRaidClearRewards)
}

func GuildRaidClearRewardItemsToProto(src map[cms.FItemNo]genv.FItem) []co.FStackDropItem {
	ret := make([]co.FStackDropItem, 0)

	for _, rw := range src {
		ret = append(ret, co.FStackDropItem{
			No:     rw.Row.No,
			Amount: cms.FI64Id(rw.Amount),
		})
	}

	return ret
}

func getGuildRaidItemTicket(s *session.FSession, row *cms.FGuildRaidPackRow) (*genv.FItemTicket, error) {
	myCheckIn := s.Store().CheckIn

	itemTicketNo := row.ContentTicketNoRow.No
	ticket := myCheckIn.MapByItemTicket[itemTicketNo]
	if ticket == nil {
		return nil, rtutil.GErrNoTicket
	}
	return ticket, nil
}

func getStageSpawnInfos(guildRaidRow *cms.FGuildRaidRow, myHero *genv.FHero, myInven *genv.FInven) (*cms.FDgStageRow, []co.FSpawnWave, error) {
	stageRow := cms.GetFirstDgGuildRaidStage(guildRaidRow)
	if stageRow == nil {
		return nil, make([]co.FSpawnWave, 0), nil
	}

	yard := wdg.SpawnForStageByDg(stageRow, random.NewUnlocked(), myHero, myInven)
	if yard.Err != nil {
		return nil, make([]co.FSpawnWave, 0), yard.Err
	}

	return stageRow, yard.SpawnWaves, nil
}
*/
