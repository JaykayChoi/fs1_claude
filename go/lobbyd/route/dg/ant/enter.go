package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleEnter(c *gin.Context) {
	packet := &c2l.FDgEnterAnt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	antPackNo := packet.AntPackNo
	if _, ok := cms.DgAntPack[antPackNo]; !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if !cms.NeedEnterProcess(antPackNo) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
	myHero := s.Store().User
	myDungeon := s.Store().Dungeon

	if ok := wunlock.IsDgAntUnlocked(antPackNo, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	needBattleStage := cms.IsBattleDgAnt(antPackNo)

	ant := s.Store().Dungeon.Ants[antPackNo]
	if ant == nil {
		ant = genv.NewAnt(antPackNo)
	} else {
		ant.Reset()
	}

	// ant status에서 로딩한 데이터에는 스테이지 정보가 들어 있지 않으므로 설정 필요
	if ant.CurrentStageRow == nil && needBattleStage {
		if err := setNextStageSpawnInfos(ant, s.Store().User, myInven); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	}

	// Check ticket count
	if ant.AntPackRow.ContentTicketNoRow != nil {
		cost := 1
		consumeItem := witem.GetStackable(myInven, ant.AntPackRow.ContentTicketNoRow.TicketItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(cost) != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientTicket)
			return
		}
	}

	boostAnt01DropItemCnt(myHero, ant)
	s.Store().Dungeon.SetAnt(ant)
	s.Store().Dungeon.RankingRaidStartTime = time.Now()

	if cms.IsScoringDgAnt(ant.AntPackNo) {
		rtutil.Log(c, zapper.Int("PackNo", int(ant.AntPackNo)),
			zapper.String("HighScore", num.FormatLargeFloat64(ant.DgScore.HighestScore)),
			zapper.Int("Rank", int(ant.DgScore.Rank)),
			zapper.Int("ResetCounter", int(ant.DgScore.ResetCounter)),
		)
	}

	out := &l2c.FDgEnterAnt{
		AntPackNo:    ant.AntPackNo,
		QuestEntries: ant.ToProtoDgQuestEntries(),
		Campers:      myDungeon.Ants.ToProtoCampers(),
		Trainings:    genv.ToProtoTrainings(myDungeon.Trainings),
		Facilities:   genv.ToProtoFacilities(myDungeon.Facilities),
	}
	if needBattleStage {
		out.StageNo = ant.CurrentStageRow.No
		out.StageUs = cms.FI64Id(ant.StartTime.Unix())
		out.SpawnWaves = ant.CurrentStageSpawns
	}

	c.JSON(http.StatusOK, out)
}

// 컨텐츠 스텟에 의한 개미굴 01에서의 마정석 갯수 증가
// TODO: DgStatus에서 content stat이 계산이 안된상 호출되어 부스팅이 누락되는 경우가 있어 실제 입장시 계산하고 있다. content stat 계산이 먼저 될수 있다고 스폰하는 함수 안으로 옮기고 IsDropItemCntBoosted를 삭제할 수 있다.
func boostAnt01DropItemCnt(myHero *genv.FUser, ant *genv.FDgAntEx) {
	if ant.AntPackNo != cms.FirstFloorAntPackNo {
		return
	}

	dropBoostRatio := myHero.ContentStat[cms.ContentStatTypeAnt01Drop]
	if dropBoostRatio <= 0 {
		return
	}

	if ant.IsDropItemCntBoosted {
		return
	}

	for i, stageSpawn := range ant.CurrentStageSpawns {
		for j, mob := range stageSpawn.Monsters {
			for k := range mob.Drop.Items {
				if mob.Drop.Items[k].No == cms.ItemNoTrainingCost {
					amount := mob.Drop.Items[k].Amount
					boostedAmount := amount + cms.FI64Id((float64(amount) * dropBoostRatio))
					boostedAmount = limitMaxDgTrainingCostItemsPerMob(boostedAmount)
					// 포인터가 아니므로 i,j,k 로 접근
					ant.CurrentStageSpawns[i].Monsters[j].Drop.Items[k].Amount = boostedAmount
					//zapper.Info("boostAnt01DropItem", "oriAmount", amount, "boostedAmount", boostedAmount)
				}
			}
		}
	}

	ant.IsDropItemCntBoosted = true
}
*/
