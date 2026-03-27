package adv

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

var gErrNoStart = errors.New("/adv/start first")
var gErrStageMismatch = errors.New("unexpected stage no")
var gErrNoAreaBoss = errors.New("no area boss here")
var gErrNoEncounterAreaBoss = errors.New("encounter area boss first")
var gErrNotAreaBoss = errors.New("not area boss")
var gErrNotMonToFind = errors.New("not monster to find")
var gErrNoStage = errors.New("stage does not exist")

type fMoveStageYard struct {
	// input
	next       *cms.FAdvStageRow
	difficulty int
	c          *gin.Context
	s          *session.FSession

	// input & output
	myAdv   *genv.FAdvCommon
	advType cms.EAdvType

	// output
	sYard *wmon.FSpawnYard
}

func Route(secure *gin.RouterGroup) {
	secure.POST("/adv/status", handleStatus)
	secure.POST("/adv/create", handleCreate)
	secure.POST("/adv/win", handleWin)
	secure.POST("/adv/lose", handleLose)
	secure.POST("/adv/moveTo", handleMoveTo)
	secure.POST("/adv/encounterAreaBoss", handleEncounterAreaBoss)
	secure.POST("/adv/challengeAreaBoss", handleChallengeAreaBoss)
	secure.POST("/adv/summonAreaBoss", handleSummonAreaBoss)
	secure.POST("/adv/winAreaBoss", handleWinAreaBoss)
	secure.POST("/adv/loseAreaBoss", handleLoseAreaBoss)
}

func getOrCreateAdv(userId cms.FUserId) (*genv.FAdv, error) {
	adv, err := wdb.GetAdv(userId)
	if err == nil {
		return adv, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	err = wdb.CreateAdv(userId)
	if err != nil {
		return nil, err
	}

	myAdv := genv.NewAdv()
	myAdv.FoundMonMap = make(map[cms.FMonNo]*genv.FFoundMon)
	return myAdv, nil
}

func validateAdvInProgress(c *gin.Context,
	advType cms.EAdvType, cliStageNo cms.FAdvStageNo) *session.FSession {

	s := validateAdvInStart(c, advType)
	if s == nil {
		return nil
	}

	myAdvCommon := world.GetCommonByAdvType(advType, s.Store())

	srvStageNo := myAdvCommon.CurrentStageRow.No
	if cliStageNo != srvStageNo {
		err := fmt.Errorf("%w: client %d server %d", gErrStageMismatch, cliStageNo, srvStageNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return nil
	}

	return s
}

func validateAdvInStart(c *gin.Context, advType cms.EAdvType) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if advType == cms.AdvTypeMate && !wunlock.IsMateAdvUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	myAdvCommon := world.GetCommonByAdvType(advType, s.Store())

	if myAdvCommon.CurrentStageRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoStart)
		return nil
	}

	return s
}

func getFirstStageOfArea(curStage *cms.FAdvStageRow) *cms.FAdvStageRow {
	return curStage.AdvAreaNoRow.AdvStageNoRows[0]
}

func getAreaBossWaveOfArea(curStage *cms.FAdvStageRow) *cms.FAdvWaveRow {
	// find in the area
	return curStage.AdvAreaNoRow.AreaBossWaveNoRow
}

func mapToProtoFoundMonsters(src map[cms.FMonNo]*genv.FFoundMon) []co.FFoundMon {
	return container.MapToSliceFunc(src, toProtoFoundMonster)
}

func sliceToProtoFoundMonsters(src []*genv.FFoundMon) []co.FFoundMon {
	return container.TransformSlice(src, toProtoFoundMonster)
}

func toProtoFoundMonster(v1 *genv.FFoundMon) co.FFoundMon {
	return co.FFoundMon{
		No:         v1.Row.No,
		Way:        v1.Way,
		FindUs:     cms.FI64Id(v1.FindTime.Unix()),
		FirstWinUs: cms.FI64Id(v1.FirstWinTime.Unix()),
		LastWinUs:  cms.FI64Id(v1.LastWinTime.Unix()),
		KillCount:  int32(v1.KillCount),
	}
}

func moveToStageWithoutReward(yard *fMoveStageYard) error {
	myAdv := yard.myAdv
	dbAdv := &wdb.FAdvToMove{
		UserId:           yard.s.UserId(),
		Difficulty:       yard.difficulty,
		CurrentStageNo:   yard.next.No,
		CurrentStageTime: timeop.UnixSecNow(),
		CurrentStageSeed: myAdv.CurrentStageRng.State(),
		AdvType:          yard.advType,
	}

	if err := wdb.MoveToAdvStage(dbAdv); err != nil {
		rtutil.JsonSerrWithError(yard.c, serr.CodeGeneral, err)
		return err
	}

	myAdv.CurrentStageRow = yard.next
	myAdv.CurrentStageTime = dbAdv.CurrentStageTime
	myAdv.Difficulty = yard.difficulty

	sYard := wmon.SpawnForStageByAdv(yard.s.Store(), yard.advType)
	if sYard.Err != nil {
		rtutil.JsonSerrWithError(yard.c, serr.CodeGeneral, sYard.Err)
		return sYard.Err
	}

	myAdv.CurrentStageSpawns = sYard.SpawnWaves
	yard.sYard = sYard
	return nil
}

func shouldAdvRepeatArea(_ *genv.FAdvCommon, advType cms.EAdvType, repeatArea bool,
	isWin bool) bool {

	if !isWin {
		return false
	}

	if advType != cms.AdvTypeMate {
		return false
	}

	return repeatArea
}
*/
