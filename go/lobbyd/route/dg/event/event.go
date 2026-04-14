package dg_event

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wdg"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/dg/event/enter", handleEnter)
	secure.POST("/dg/event/win", handleWin)
	secure.POST("/dg/event/lose", handleLose)
	secure.POST("/dg/event/enterRaid", handleEnterRaid)
	secure.POST("/dg/event/endRaid", handleEndRaid)
	secure.POST("/dg/event/sweep", handleSweep)
}

func OnLogout(s *session.FSession) {
	track := s.Store().Track
	if track == nil {
		// 유닛테스트에서 이리 올수 있음
		return
	}
	// sweep이 enter와 win 사이에서 문제를 일으키지 않게 killDiff 클리어
	for _, event := range track.EventMap {
		for _, evtDg := range event.Dungeon {
			evtDg.PrepareRewards(s)
		}
	}
}

func validateDgEventProgress(c *gin.Context, evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) (*session.FSession, *genv.FDgEventEx, *cms.FDgEventCategoryRow) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil, nil, nil
	}

	if _, ok := cms.EventTemplatePack[evtTemplPackNo]; !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidEvtTemplPackNo)
		return nil, nil, nil
	}
	dgEvtCatRow, ok := cms.DgEventCategory[evtCatNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidDgEvtCatNo)
		return nil, nil, nil
	}

	evt := s.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt == nil {
		err := fmt.Errorf("no event dungeon: %d, %d", evtTemplPackNo, evtCatNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return nil, nil, nil
	}

	return s, evt, dgEvtCatRow
}

func setNextStageSpawnInfos(evt *genv.FDgEventEx, myHero *genv.FUser, myInven *genv.FInven) error {
	firstStage := cms.GetFirstDgEventStage(evt.EvtCategoryRow)

	stageRow := firstStage
	if evt.CurrentStageRow != nil {
		stageRow = cms.GetNextDungeonStage(evt.CurrentStageRow, false)
	}

	evt.CurrentStageRow = stageRow

	if stageRow != nil {
		// 실패하면 FAnt의 랜덤넘버가 바뀔 수 있으나 개미굴에서는 지장 없음
		// 캠핑에 사용하는 랜덤넘버의 시드값은 mate마다 각각 필드를 할당받아 디비에 저장하고 있음
		yard := wdg.SpawnForStageByDg(stageRow, evt.CurrentStageRng, myHero, myInven)
		if yard.Err != nil {
			return yard.Err
		}

		// 변경된 스테이지 정보
		evt.CurrentStageSpawns = yard.SpawnWaves
		// 보상 정보
		if stageRow == firstStage {
			needFirstReward := evt.HighestStep < evt.CurCombatStep
			evt.FirstRewardItems, evt.ClearRewardItems = wdg.GetDgEventReward(evt.EvtCategoryRow, evt.CurCombatStep, evt.CurrentStageRng, needFirstReward)
		}
	}

	return nil
}

func setRaidStage(evt *genv.FDgEventEx, myHero *genv.FUser, myInven *genv.FInven) error {
	nextStage := cms.GetFirstDgEventStage(evt.EvtCategoryRow)
	if nextStage == nil {
		return fmt.Errorf("No available stage")
	}

	yard := wdg.SpawnForStageByDg(nextStage, evt.CurrentStageRng, myHero, myInven)
	if yard.Err != nil {
		return yard.Err
	}

	// 변경된 스테이지 정보
	evt.CurrentStageRow = nextStage
	evt.CurrentStageSpawns = yard.SpawnWaves

	return nil
}

func getDgEventItemTicket(s *session.FSession, row *cms.FDgEventCategoryRow) (*genv.FItemTicket, error) {
	myCheckIn := s.Store().CheckIn

	itemTicketNo := row.ItemTicketNoRow.No
	ticket := myCheckIn.MapByItemTicket[itemTicketNo]
	if ticket == nil {
		return nil, rtutil.GErrNoTicket
	}
	return ticket, nil
}
*/
