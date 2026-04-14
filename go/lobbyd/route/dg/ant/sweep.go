package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var gErrNonClearedAnt = errors.New("clear it before trying to sweep")
var gErrNonSweepableAnt = errors.New("non sweepable ant")

func handleSweep(c *gin.Context) {
	packet := &c2l.FDgSweepAnt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	antPackNo := packet.AntPackNo
	_, ok := cms.DgAntPack[antPackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 소탕이 가능한 개미굴 번호인지 검사
	if !cms.IsSweepableDgAnt(antPackNo) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNonSweepableAnt)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
	myHero := s.Store().User

	if ok := wunlock.IsDgAntUnlocked(antPackNo, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	// 레이아의 놀이방을 제외하고 체크
	if antPackNo != cms.ReyjaAntPackNo {
		if !gconf.CheatBypassDgAntInvestPack.Load() {
			if !witem.HasContract(myInven, cms.ItemNoDgAntInvest) {
				rtutil.JsonSerr(c, serr.CodePackageNoAntInvest)
				return
			}
		}
	}

	ant := s.Store().Dungeon.Ants[antPackNo]
	if ant == nil {
		ant = genv.NewAnt(antPackNo)
		s.Store().Dungeon.SetAnt(ant)
	} else {
		ant.Reset()
	}

	ticket, err := getAntItemTicket(s, ant)
	if err != nil || ticket.Item.Amount == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	sweepCnt := ticket.GetAmount()

	var dbConsume *wdb.FConsumeItemTicket
	var code serr.ECodeType
	finishedTime := time.Now()

	out := &l2c.FDgSweepAnt{
		AntPackNo: antPackNo,
	}

	//////////////////////////////////////////////////////////////////
	// 레이아의 놀이방의 경우

	if antPackNo == cms.ReyjaAntPackNo {
		// 이전에 클리어한 경우가 없으면 소탕 불허
		if ant.DgScore.HighestScore <= 0 {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrNonClearedAnt)
			return
		}

		itemDiff := genv.NewItemDiff()
		trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

		rewardItem := wdg.GetReyjaRewardBySweep(ant.DgScore)

		score := float64(rewardItem.Amount * sweepCnt)
		resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
		if err := saveRayjaRanking(s, resetCounter, score); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		for range sweepCnt {
			witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		}
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		dbConsume, code = wticket.PrepareMultipleConsumeItem(ticket, c, s, &s.Store().User.ContentStat, itemDiff, sweepCnt)
		if code != serr.CodeNoError {
			rtutil.JsonSerr(c, code)
			return
		}

		wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntClear, sweepCnt, int(antPackNo), 0, trackDiff)

		if err := wdb.SweepDgScorePlay(s.UserId(), itemDiff, dbConsume, trackDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		witem.ApplyToInventory(s, itemDiff)
		wtrack.ApplyTrackDiff(s, trackDiff)

		world.MakeRewardBasic(s, itemDiff, &out.Reward)
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)

	} else {
		//////////////////////////////////////////////////////////////////
		// 개미굴01, 03의 경우
		// 참고) 소탕을 수행한 개미굴은 win/lose와 달리 추후 enter로 다시 진입해야 한다.

		spawnWaves := make([]co.FSpawnWave, 0)
		curStage := ant.CurrentStageRow
		rng := random.NewUnlocked()

		for range sweepCnt {
			if curStage == nil {
				curStage = cms.GetFirstAntStage(antPackNo)
			} else {
				curStage = cms.GetNextDungeonStage(curStage, true)
			}
			yard := wdg.SpawnForStageByDg(curStage, rng, myHero, myInven)
			if yard.Err != nil {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
				return
			}
			boostAnt01DropItemCntForSweep(ant.AntPackNo, myHero, yard)
			spawnWaves = append(spawnWaves, yard.SpawnWaves...)
		}

		killed := wmon.ProcKill(spawnWaves, world.NewKillDelegate(s, cms.QuestDomainDgAnt, ant.CurrentStageRng))
		dbConsume, code = wticket.PrepareMultipleConsumeItem(ticket, c, s, &s.Store().User.ContentStat, killed.ItemDiff, ticket.GetAmount())
		if code != serr.CodeNoError {
			rtutil.JsonSerr(c, code)
			return
		}

		dgAnt := &wdb.FDgAntToWin{
			FDgAntBasicInfo: wdb.FDgAntBasicInfo{
				UserId:       s.UserId(),
				AntPackNo:    antPackNo,
				FinishedTime: finishedTime,
			},
			StageNo:     curStage.No,
			MonKillInfo: killed,
		}

		dgAnt.QuestEntries = wdb.ToDbQuestEntries(ant.DgQuest, killed.TrackDiff.JobQuest.DgAntCounts)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntClear, sweepCnt, int(antPackNo), 0, killed.TrackDiff)

		if err := wdb.WinDgAnt(dgAnt, dbConsume); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		world.ApplyKilledToStore(s, killed)
		wtrack.ApplyTrackDiff(s, killed.TrackDiff)

		out.QuestEntries = ant.ToProtoDgQuestEntries()
		world.MakeReward(s, killed, &out.Reward)
		out.TrackDiff = genv.ToProtoTrackDiff(killed.TrackDiff)

		rtutil.Log(c, zapper.String("QuestEntries", fmt.Sprintf("%+v", out.QuestEntries)))
	}

	// 디비에 저장된 내용을 메모리에 적용한다.
	ant.FinishedTime = finishedTime
	wticket.ApplyConsumeItem(ticket, dbConsume)

	// 응답 패킷 설정 마무리
	out.ItemTicket = genv.ToProtoContentTicket(ticket)
	// 응답 패킷 전송
	c.JSON(http.StatusOK, out)
}

// 컨텐츠 스텟에 의한 개미굴 01에서의 마정석 갯수 증가
func boostAnt01DropItemCntForSweep(antPackNo cms.FDgAntPackNo, hero *genv.FUser, yard *wdg.FDgSpawnYard) {
	if antPackNo != cms.FirstFloorAntPackNo {
		return
	}

	dropBoostRatio := hero.ContentStat[cms.ContentStatTypeAnt01Drop]
	if dropBoostRatio <= 0 {
		return
	}

	for i, stageSpawn := range yard.SpawnWaves {
		for j, mob := range stageSpawn.Monsters {
			for k := range mob.Drop.Items {
				if mob.Drop.Items[k].No == cms.ItemNoTrainingCost {
					amount := mob.Drop.Items[k].Amount
					boostedAmount := amount + cms.FI64Id((float64(amount) * dropBoostRatio))
					boostedAmount = limitMaxDgTrainingCostItemsPerMob(boostedAmount)
					// 포인터가 아니므로 i,j,k 로 접근
					yard.SpawnWaves[i].Monsters[j].Drop.Items[k].Amount = boostedAmount
					//zapper.Info("boostAnt01DropItem", "oriAmount", amount, "boostedAmount", boostedAmount)
				}
			}
		}
	}
}

func limitMaxDgTrainingCostItemsPerMob(src cms.FI64Id) cms.FI64Id {
	return cms.FI64Id(num.Min(int(src), gconf.Var().MaxDgTrainingCostItemsPerMob))
}
*/
