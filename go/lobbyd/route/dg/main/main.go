package dg_main

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/dg/main/enter", handleEnter)
	secure.POST("/dg/main/win", handleWin)
	secure.POST("/dg/main/lose", handleLose)
	secure.POST("/dg/main/enterRaid", handleEnterRaid)
	secure.POST("/dg/main/endRaid", handleEndRaid)
	secure.POST("/dg/main/sweep", handleSweep)
	secure.POST("/dg/main/convertAdTicket", handleConvertAdTicket)
}

func OnLogout(s *session.FSession) {
	dg := s.Store().Dungeon
	if dg == nil {
		// 유닛테스트에서 이리 올수 있음
		return
	}
	// sweep이 enter와 win 사이에서 문제를 일으키지 않게 killDiff 클리어
	for _, m := range dg.Mains {
		m.PrepareRewards(s)
	}
}

// Dungeon이 없으면 생성하고 디비에서 Ants가 있다면 이를 로딩한다.
func GetDgMains(userId cms.FUserId, myHero *genv.FHero, myInven *genv.FInven, myDungeon *genv.FDungeon) error {
	dgMains, err := wdb.LoadDgMains(userId)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return err
	}
	myDungeon.Mains = dgMains

	return nil
}

func PostDgMainLoad(s *session.FSession, myHero *genv.FHero, myDungeon *genv.FDungeon) {
	tryResetWeeklyAndGetRank(s.UserId(), myHero, myDungeon)
}

func validateDgMainProgress(c *gin.Context, mainCatNo cms.FDgMainCategoryNo) (*session.FSession, *genv.FDgMainEx) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil, nil
	}

	_, ok := cms.DgMainCategory[mainCatNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidDgMainCatNo)
		return nil, nil
	}

	evt, ok := s.Store().Dungeon.Mains[mainCatNo]
	if !ok {
		err := fmt.Errorf("no main dungeon: %d", mainCatNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return nil, nil
	}

	return s, evt
}

func setNextStageSpawnInfos(dgMain *genv.FDgMainEx, myHero *genv.FHero, myInven *genv.FInven) error {
	firstStage := cms.GetFirstDgMainStage(dgMain.MainCategoryRow)

	stageRow := firstStage
	if dgMain.CurrentStageRow != nil {
		stageRow = cms.GetNextDungeonStage(dgMain.CurrentStageRow, false)
	}

	dgMain.CurrentStageRow = stageRow

	if stageRow != nil {
		// 실패하면 FAnt의 랜덤넘버가 바뀔 수 있으나 개미굴에서는 지장 없음
		// 캠핑에 사용하는 랜덤넘버의 시드값은 mate마다 각각 필드를 할당받아 디비에 저장하고 있음
		yard := wdg.SpawnForStageByDg(stageRow, dgMain.CurrentStageRng, myHero, myInven)
		if yard.Err != nil {
			return yard.Err
		}

		// 변경된 스테이지 정보
		dgMain.CurrentStageSpawns = yard.SpawnWaves
		// 보상 정보
		if stageRow == firstStage {
			needFirstReward := dgMain.HighestStep < dgMain.CurCombatStep
			dgMain.FirstRewardItems, dgMain.ClearRewardItems = wdg.GetDgMainReward(dgMain.MainCategoryRow, dgMain.CurCombatStep, dgMain.CurrentStageRng, needFirstReward)
		}
	}

	return nil
}

func setRaidStage(dgMain *genv.FDgMainEx, myHero *genv.FHero, myInven *genv.FInven) error {
	nextStage := cms.GetFirstDgMainStage(dgMain.MainCategoryRow)
	if nextStage == nil {
		panic("No available stage")
	}

	yard := wdg.SpawnForStageByDg(nextStage, dgMain.CurrentStageRng, myHero, myInven)
	if yard.Err != nil {
		return yard.Err
	}

	// 변경된 스테이지 정보
	dgMain.CurrentStageRow = nextStage
	dgMain.CurrentStageSpawns = yard.SpawnWaves

	return nil
}

func getDgMainItemTicket(s *session.FSession, row *cms.FDgMainCategoryRow) (*genv.FItemTicket, error) {
	myCheckIn := s.Store().CheckIn

	itemTicketNo := row.ItemTicketNoRow.No
	ticket := myCheckIn.MapByItemTicket[itemTicketNo]
	if ticket == nil {
		return nil, rtutil.GErrNoTicket
	}
	return ticket, nil
}

func tryResetWeeklyAndGetRank(userId cms.FUserId, myHero *genv.FHero,
	myDungeon *genv.FDungeon) error {

	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)

	for _, dgMain := range myDungeon.Mains {
		if int(dgMain.Score.ResetCounter) == resetCounter {
			if err := tryGetRank(userId, myHero, dgMain); err != nil {
				return err
			}
			continue
		}

		// wdb.UpdateHighScore...
		dgScore := co.FDgScore{
			ResetCounter: int32(resetCounter),
		}
		if err := wdb.UpdateDgMainScore(&wdb.FDbDgMainScore{
			UserId:     userId,
			MainCatRow: dgMain.MainCategoryRow,
			Score:      dgScore,
		}); err != nil {
			return err
		}

		dgMain.Score = dgScore
	}

	return nil
}

func tryGetRank(userId cms.FUserId, myHero *genv.FHero, dgMain *genv.FDgMainEx) error {
	if dgMain.MainCategoryRow.RankingPackNoRow == nil {
		return nil
	}
	if !myHero.IsRegisteredRanking() {
		return nil
	}
	if dgMain.Score.HighestScore == 0 {
		return nil
	}

	rank, err := ranking.GetMyDgMainRank(userId, myHero.RegServer.ServerId,
		dgMain.MainCategoryRow.RankingPackNoRow, int(dgMain.Score.ResetCounter))

	if err != nil {
		return err
	}

	dgMain.Score.Rank = int32(rank)
	return nil
}
*/
