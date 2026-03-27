package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/proto/co"
	"fs1/serr"
	"time"

	"github.com/gin-gonic/gin"
)

const DgAnt04CampingMaxMin = int32(cms.DgAnt04CampingMaxHour * 60)
const DgAnt04CampingMaxSec = int32(cms.DgAnt04CampingMaxHour * 3600)

func Route(secure *gin.RouterGroup) {
	secure.POST("/dg/ant/enter", handleEnter)
	secure.POST("/dg/ant/win", handleWin)
	secure.POST("/dg/ant/lose", handleLose)
	secure.POST("/dg/ant/rewards", handleRewards)
	secure.POST("/dg/ant/sweep", handleSweep)
	secure.POST("/dg/ant/joinCamping", handleJoinCamping)
	secure.POST("/dg/ant/estimateCampingRewards", handleEstimateCampingRewards)
	secure.POST("/dg/ant/confirmCampingRewards", handleConfirmCampingRewards)
	secure.POST("/dg/ant/buyFacility", handleBuyFacility)
	secure.POST("/dg/ant/enchantFacility", handleEnchantFacility)
	secure.POST("/dg/ant/startTraining", handleStartTraining)
	secure.POST("/dg/ant/boostTraining", handleBoostTraining)
	secure.POST("/dg/ant/instantFinishTraining", handleInstantFinishTraining)
	secure.POST("/dg/ant/finishTraining", handlefinishTraining)
	secure.POST("/dg/ant/startReyjaPlay", handleStartReyjaPlay)
	secure.POST("/dg/ant/endReyjaPlay", handleEndReyjaPlay)
	secure.POST("/dg/ant/enchantShelter", handleEnchantShelter)
	secure.POST("/dg/ant/endFreyja", handleEndFreyja)
	secure.POST("/dg/ant/estimateFreyjaRewards", handleEstimateFreyjaRewards)
	secure.POST("/dg/ant/confirmFreyjaRewards", handleConfirmFreyjaRewards)
}

// Dungeon이 없으면 생성하고 디비에서 Ants가 있다면 이를 로딩한다.
func GetDgAnts(userId cms.FUserId, myHero *genv.FHero, myInven *genv.FInven, myDungeon *genv.FDungeon) error {
	ants, err := wdb.LoadDgAnts(userId)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return err
	}

	recoveryInfos, err := wdb.LoadMateDgCampingRecoveryInfo(userId)
	if err != nil {
		return err
	}

	trainings, err := wdb.LoadDgTrainings(userId)
	if err != nil {
		return err
	}

	facilities, err := wdb.LoadDgFacilities(userId)
	if err != nil {
		return err
	}

	shelter, err := wdb.GetDgShelter(userId)
	if err != nil {
		return err
	}

	// mate의 camping 회복 정보
	myDungeon.CampingRecoveryInfos = recoveryInfos
	// 훈련 정보
	myDungeon.Trainings = trainings
	// 시설 정보
	myDungeon.Facilities = facilities
	// 거처 정보
	myDungeon.Shelter = shelter

	for antPackNo, ant := range ants {
		// getNextAntWithSpawnInfos에서 필요로 하는 디비에 저장 안되는 필드 채워넣기
		ant.AntPackRow = cms.DgAntPack[antPackNo]
		for _, camper := range ant.Campers {
			mate, ok := myInven.MapByMateNo[camper.MateNo]
			if !ok {
				continue
			}
			camper.Mate = mate
			camper.MateRow = cms.Mate[camper.MateNo]
			camper.RewardItemCnt = make(map[cms.FItemNo]*gconf.FItem)
			// startedTime을 클라이언트에게 알려줘야해서 camper에 복사해 둔다.
			if recoveryInfo, ok := recoveryInfos[camper.MateNo]; ok {
				camper.StartedTime = recoveryInfo.StartedTime
			}
		}

		if ant.StageNo == cms.DgStageNoInvalid {
			myDungeon.SetAnt(ant)
		} else {
			// 전투 스테이지가 있는 경우
			if err := setCurrentStageSpawnInfo(ant, myHero, myInven); err != nil {
				return err
			}
			myDungeon.SetAnt(ant)
		}

		ant.RefreshChallengeRewards()
	}

	return nil
}

func PostAntLoad(s *session.FSession, myHero *genv.FHero, myDungeon *genv.FDungeon) error {
	TryResetWeeklyAndGetRank(s.UserId(), myHero, myDungeon)

	lvUpTrainings := make(map[cms.FDgTrainingNo]*wdb.FDbDgTraining)
	for _, training := range myDungeon.Trainings {
		row, ok := cms.DgTraining[training.TrainingNo]
		if !ok {
			continue
		}
		dbTraining, err := checkIfTrainingIsToBeDone(training, row, 0)
		if err != nil {
			continue
		}
		if dbTraining.Lv > training.Lv {
			lvUpTrainings[training.TrainingNo] = dbTraining
		}
	}

	if len(lvUpTrainings) > 0 {
		dbTrainings := prepareDbTrainingsToUpdateWithMap(myDungeon.Trainings, lvUpTrainings)
		if err := wdb.UpdateDgTrainings(s.UserId(), dbTrainings, nil, nil, nil); err != nil {
			return err
		}
		for trainingNo, dbTr := range lvUpTrainings {
			cand := toProtoDgAntTraining(trainingNo, dbTr)
			myDungeon.Trainings[trainingNo] = cand
		}
		// hero state는 dirty flag만 켠다.
		world.SetHeroStatDirty(s, genv.HeroStatFlagDg)
	}

	// status시리즈 중에서 checkIn status가 제일 마지막에 호출되고 거기서 ticket에 대한 content stat을 적용하므로 여기서는 skip한다.
	world.UpdateContentStat(s, genv.ContentStatFlagAll)

	return nil
}

func ToProtoIdleCampers(recoveryInfos genv.FDgCampingRecoveryInfos) []co.FDgIdleCamper {
	ret := make([]co.FDgIdleCamper, 0)
	for mateNo, rInfo := range recoveryInfos {
		idleCamper := co.FDgIdleCamper{
			MateNo: mateNo,
		}
		remainSec, err := calculateRemainingSecondsToJoin(rInfo.StartedTime, rInfo.FinishedTime)
		if err != nil {
			continue
		}
		idleCamper.CampingBanTimeUs = cms.FI64Id(time.Now().Add(time.Duration(remainSec * int64(time.Second))).Unix())

		ret = append(ret, idleCamper)
	}
	return ret
}

func toProtoDgAntTraining(trainingNo cms.FDgTrainingNo, dbTraining *wdb.FDbDgTraining) *co.FDgTraining {
	return &co.FDgTraining{
		TrainingNo: trainingNo,
		StartedUs:  cms.FI64Id(dbTraining.StartedUs),
		Lv:         dbTraining.Lv,
	}
}

func validateAntProgress(c *gin.Context, antPackNo cms.FDgAntPackNo) (*session.FSession, *genv.FDgAntEx) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil, nil
	}

	_, ok := cms.DgAntPack[antPackNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidAntPackNo)
		return nil, nil
	}

	ant, ok := s.Store().Dungeon.Ants[antPackNo]
	if !ok {
		err := fmt.Errorf("no ant: %d", antPackNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return nil, nil
	}

	return s, ant
}

func setNextStageSpawnInfos(curAnt *genv.FDgAntEx, myHero *genv.FHero, myInven *genv.FInven) error {
	var nextStage *cms.FDgStageRow
	if curAnt.CurrentStageRow == nil {
		nextStage = cms.GetFirstAntStage(curAnt.AntPackNo)
	} else {
		nextStage = cms.GetNextDungeonStage(curAnt.CurrentStageRow, true)
	}
	// 스테이지가 있는 경우에 설정하는 항목들 처리 (입장권은 있으나 스테이지가 없는 경우가 있음)
	if nextStage == nil {
		return nil
	}

	// 실패하면 FAnt의 랜덤넘버가 바뀔 수 있으나 개미굴에서는 지장 없음
	// 캠핑에 사용하는 랜덤넘버의 시드값은 mate마다 각각 필드를 할당받아 디비에 저장하고 있음
	yard := wdg.SpawnForStageByDg(nextStage, curAnt.CurrentStageRng, myHero, myInven)
	if yard.Err != nil {
		return yard.Err
	}

	// 변경된 스테이지 정보
	curAnt.StageNo = nextStage.No
	curAnt.CurrentStageRow = nextStage
	curAnt.CurrentStageSpawns = yard.SpawnWaves
	// 아이템 드롭 boost 정보 초기화
	curAnt.IsDropItemCntBoosted = false
	// 스테이지 변경시 더불어 초기화가 필요한 변수들
	curAnt.StartTime = time.Time{}
	curAnt.FinishedTime = time.Time{}

	return nil
}

func setCurrentStageSpawnInfo(curAnt *genv.FDgAntEx, myHero *genv.FHero, myInven *genv.FInven) error {
	curAnt.CurrentStageRow = cms.DgStage[curAnt.StageNo]
	yard := wdg.SpawnForStageByDg(curAnt.CurrentStageRow, curAnt.CurrentStageRng, myHero, myInven)
	if yard.Err != nil {
		return yard.Err
	}
	curAnt.CurrentStageSpawns = yard.SpawnWaves
	// 아이템 드롭 boost 정보 초기화
	curAnt.IsDropItemCntBoosted = false
	// 스테이지 변경시 더불어 초기화가 필요한 변수들
	curAnt.StartTime = time.Time{}
	curAnt.FinishedTime = time.Time{}

	return nil
}

func getAntItemTicket(s *session.FSession, ant *genv.FDgAntEx) (*genv.FItemTicket, error) {
	myCheckIn := s.Store().CheckIn

	itemTicketNo := ant.AntPackRow.ContentTicketNoRow.No
	ticket := myCheckIn.MapByItemTicket[itemTicketNo]
	if ticket == nil {
		return nil, rtutil.GErrNoTicket
	}
	return ticket, nil
}

func getAntAdTicket(s *session.FSession) *genv.FAdTicket {
	myCheckIn := s.Store().CheckIn

	for _, adTicket := range myCheckIn.AdTickets {
		if adTicket.Row.No == cms.AntTrainingBoostAdTicketNo {
			return adTicket
		}
	}
	return nil
}

func isCampingAllowed(antPackNo cms.FDgAntPackNo, slot int32) bool {
	return antPackNo == cms.FDgAntPackNo(4) && isValidAnt04CampingSlot(slot)
}

func TryResetWeeklyAndGetRank(userId cms.FUserId, myHero *genv.FHero,
	myDungeon *genv.FDungeon) error {

	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)

	for _, ant := range myDungeon.Ants {
		if int(ant.DgScore.ResetCounter) == resetCounter {
			if err := tryGetRank(userId, myHero, ant); err != nil {
				return err
			}
			continue
		}

		// wdb.UpdateHighScore...
		dgScore := co.FDgScore{
			ResetCounter: int32(resetCounter),
		}
		if err := wdb.UpdateDgAntHighestScore(&wdb.FDgAntScore{
			FDgAntBasicInfo: wdb.FDgAntBasicInfo{
				UserId:    userId,
				AntPackNo: ant.AntPackNo,
			},
			DgScore: dgScore,
		}); err != nil {
			return err
		}

		ant.DgScore = dgScore
		ant.ChallengeRewards = make(genv.FDgChallengeRewards)
		if err := tryGetRank(userId, myHero, ant); err != nil {
			return err
		}
	}

	return nil
}

func tryGetRank(userId cms.FUserId, myHero *genv.FHero, ant *genv.FDgAntEx) error {
	if !cms.IsQueenDgAnt(ant.AntPackNo) {
		return nil
	}
	if !myHero.IsRegisteredRanking() {
		return nil
	}
	if ant.DgScore.HighestScore == 0 {
		return nil
	}

	rank, err := ranking.GetMyAntRank(userId, myHero.RegServer.ServerId,
		ant.AntPackNo, int(ant.DgScore.ResetCounter))

	if err != nil {
		return err
	}

	ant.DgScore.Rank = int32(rank)
	return nil
}
*/
