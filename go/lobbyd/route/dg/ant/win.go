package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleWin(c *gin.Context) {
	packet := &c2l.FDgWinAnt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	antPackNo := packet.AntPackNo
	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}

	if !cms.IsWinOrLoseDgAnt(antPackNo) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	// 패킷 인자 유효성 검증
	if ant.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	ticket, err := getAntItemTicket(s, ant)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	killed := world.ProcKill(s, cms.QuestDomainDgAnt, ant.CurrentStageSpawns, packet.WaveRecords, ant.CurrentStageRng)
	dbConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().User.ContentStat, killed.ItemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	dgAnt := &wdb.FDgAntToWin{
		FDgAntBasicInfo: wdb.FDgAntBasicInfo{
			UserId:       s.UserId(),
			AntPackNo:    antPackNo,
			FinishedTime: time.Now(),
		},
		StageNo:     ant.CurrentStageRow.No,
		MonKillInfo: killed,
	}

	dgAnt.QuestEntries = wdb.ToDbQuestEntries(ant.DgQuest, killed.TrackDiff.JobQuest.DgAntCounts)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntClear, 1, int(antPackNo), 0, killed.TrackDiff)

	if err := wdb.WinDgAnt(dgAnt, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 디비에 저장된 내용을 메모리에 적용한다.
	ant.FinishedTime = dgAnt.FinishedTime
	world.ApplyKilledToStore(s, killed)
	wticket.ApplyConsumeItem(ticket, dbConsume)
	wtrack.ApplyTrackDiff(s, killed.TrackDiff)

	// 신규 개미굴 생성
	if err := setNextStageSpawnInfos(ant, s.Store().User, s.Store().Inven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	boostAnt01DropItemCnt(s.Store().User, ant)

	out := &l2c.FDgWinAnt{
		AntPackNo:    antPackNo,
		StageNo:      ant.CurrentStageRow.No,
		StageUs:      cms.FI64Id(ant.StartTime.Unix()),
		SpawnWaves:   ant.CurrentStageSpawns,
		QuestEntries: ant.ToProtoDgQuestEntries(),
		ItemTicket:   genv.ToProtoContentTicket(ticket),
		TrackDiff:    genv.ToProtoTrackDiff(killed.TrackDiff),
	}
	world.MakeReward(s, killed, &out.Reward)

	c.JSON(http.StatusOK, out)
}
*/
