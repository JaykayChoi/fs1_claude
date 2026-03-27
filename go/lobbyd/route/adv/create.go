package adv

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fCreateAdvYard struct {
	c             *gin.Context
	s             *session.FSession
	myAdvCommon   *genv.FAdvCommon
	dbAdv         *wdb.FAdvToStart
	stageRng      *random.FGen
	firstStageRow *cms.FAdvStageRow
}

func handleCreate(c *gin.Context) {
	packet := &c2l.FAdvCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if s.Store().Adv == nil {
		var err error
		s.Store().Adv, err = getOrCreateAdv(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	yard := createHeroOrMateAdv(c, s, packet.AdvType)
	if yard == nil {
		return
	}

	out := &l2c.FAdvCreate{
		AdvType:    packet.AdvType,
		StageNo:    yard.myAdvCommon.CurrentStageRow.No,
		StageUs:    cms.FI64Id(yard.myAdvCommon.CurrentStageTime.Unix()),
		SpawnWaves: yard.myAdvCommon.CurrentStageSpawns,
		AreaFlag:   int8(yard.myAdvCommon.AreaFlag),
		Difficulty: int32(yard.myAdvCommon.Difficulty),
	}

	rtutil.Log(
		c,
		zapper.Int("StageNo", int(yard.firstStageRow.No)),
		zapper.String("AdvType", packet.AdvType.String()),
	)

	c.JSON(http.StatusOK, out)
}

func createHeroOrMateAdv(c *gin.Context, s *session.FSession,
	advType cms.EAdvType) *fCreateAdvYard {

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myAdvCommon := world.GetCommonByAdvType(advType, s.Store())
	firstStageRow := cms.GetFirstStage()

	if myAdvCommon.CurrentStageRow != nil {
		if myAdvCommon.CurrentStageRow.No != firstStageRow.No ||
			myAdvCommon.HighestStageNo != cms.AdvStageNoInvalid {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("already started"))
			return nil
		} else {
			// tolerable error, this may be connection problem last time, ignore
			zapper.Warn("Duplicate call to create adv",
				"AccountId", s.NumAccountId(), "UserId", s.NumUserId(),
				"CurrentStageNo", myAdvCommon.CurrentStageRow.No,
				"HighestStageNo", myAdvCommon.HighestStageNo)
		}
	}

	stageRng := random.NewUnlocked()

	dbAdv := &wdb.FAdvToStart{
		UserId:           s.UserId(),
		CurrentStageNo:   firstStageRow.No,
		CurrentStageTime: timeop.UnixSecNow(),
		CurrentStageSeed: stageRng.State(),
	}

	if err := wdb.StartAdv(dbAdv, advType); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return nil
	}

	yard := &fCreateAdvYard{
		c:             c,
		s:             s,
		myAdvCommon:   myAdvCommon,
		dbAdv:         dbAdv,
		stageRng:      stageRng,
		firstStageRow: firstStageRow,
	}

	applyCreateAdv(yard)

	sYard := wmon.SpawnForStageByAdv(s.Store(), advType)
	if sYard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, sYard.Err)
		return nil
	}

	myAdvCommon.CurrentStageSpawns = sYard.SpawnWaves

	return yard
}

func applyCreateAdv(yard *fCreateAdvYard) {
	yard.myAdvCommon.Difficulty = 1
	yard.myAdvCommon.CurrentStageRow = yard.firstStageRow
	yard.myAdvCommon.CurrentStageTime = yard.dbAdv.CurrentStageTime
	yard.myAdvCommon.CurrentStageRng = yard.stageRng
	yard.myAdvCommon.IsNewStage = genv.IsCommonHighestStageRenewal(yard.myAdvCommon)
}
*/
