package adv

/*
import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"maps"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleWin(c *gin.Context) {
	packet := &c2l.FAdvWin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateAdvInProgress(c, packet.AdvType, packet.StageNo)
	if s == nil {
		return
	}

	myAdv := world.GetCommonByAdvType(packet.AdvType, s.Store())

	rtlog := rtutil.GetApiLog(c)
	rtlog.Log(zapper.Int("StageNo", int(packet.StageNo)), zapper.Bool("Stay", packet.Stay))

	if err := world.ValidateWaveRecord(myAdv.CurrentStageSpawns, packet.WaveRecords); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	nextStage, nextDifficulty, isNewArea := determineNextStageOnWin(myAdv,
		packet.AdvType, packet.Stay, packet.RepeatArea)

	dbAdv := &wdb.FAdvToWin{
		UserId:           s.UserId(),
		Difficulty:       nextDifficulty,
		CurrentStageNo:   nextStage.No,
		CurrentStageTime: timeop.UnixSecNow(),
		CurrentStageSeed: myAdv.CurrentStageRng.State(),
		IsNewArea:        isNewArea,
		AdvType:          packet.AdvType,
	}

	clearTimeSec := time.Since(myAdv.CurrentStageTime).Seconds()

	killed := world.ProcKill(s, cms.QuestDomainAdv, myAdv.CurrentStageSpawns, packet.WaveRecords,
		myAdv.CurrentStageRng)
	dbAdv.MonKillInfo = killed

	prepareDbMateAdvDropDailyLimit(s.Store(), killed.ItemDiff, dbAdv)

	myAdv.IsNewStage = genv.IsCommonHighestStageRenewal(myAdv)
	if myAdv.IsNewStage {
		dbAdvHigh := &wdb.FAdvToWinHigh{
			FAdvToWin:        dbAdv,
			HighestStageNo:   myAdv.CurrentStageRow.No,
			HighestStageTime: time.Now(), // high precision is required
			HighestDiff:      myAdv.Difficulty,
			HighestScore:     wdb.ConvertToAdvScore(myAdv.Difficulty, myAdv.CurrentStageRow.No),
		}
		if err := wdb.WinAdvRecordHighest(dbAdvHigh); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		myAdv.HighestStageNo = dbAdvHigh.HighestStageNo
		myAdv.HighestStageTime = dbAdvHigh.HighestStageTime
		myAdv.HighestStageDiff = dbAdvHigh.HighestDiff

		if err := saveRanking(s, clearTimeSec, packet.AdvType); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	} else {
		if err := wdb.WinAdv(dbAdv); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	wpvp.SaveClientCombatPower(s, packet.GirlCombatPower, packet.LordCombatPower)

	world.ApplyKilledToStore(s, killed)

	foundMonsters := wmon.ProcFind(s.Store().Adv.FoundMonMap, dbAdv.MonKillInfo.KilledMonsters)

	myAdv.Difficulty = nextDifficulty
	myAdv.CurrentStageRow = nextStage
	myAdv.CurrentStageTime = dbAdv.CurrentStageTime

	if isNewArea {
		myAdv.AreaBossEncounterTime = time.Time{}
		myAdv.AreaFlag = 0
	}

	applyDbMateAdvDropDailyLimit(s.Store(), dbAdv)

	myHero := s.Store().Hero

	yard := wmon.SpawnForStageByAdv(s.Store(), packet.AdvType)
	if yard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
		return
	}

	myAdv.CurrentStageSpawns = yard.SpawnWaves

	if isNewArea {
		world.UpdateHeroStat(s, true)
	} else {
		world.UpdateHeroStat(s, false)
	}

	out := &l2c.FAdvWin{
		AdvType:           packet.AdvType,
		StageNo:           myAdv.CurrentStageRow.No,
		StageUs:           cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		IsNewArea:         isNewArea,
		SpawnWaves:        yard.SpawnWaves,
		FoundMonsters:     sliceToProtoFoundMonsters(foundMonsters),
		AreaFlag:          int8(myAdv.AreaFlag),
		Difficulty:        int32(myAdv.Difficulty),
		HighestStageNo:    myAdv.HighestStageNo,
		HighestStageUs:    cms.FI64Id(myAdv.HighestStageTime.Unix()),
		HighestDifficulty: int32(myAdv.HighestStageDiff),
		TrackDiff:         genv.ToProtoTrackDiff(killed.TrackDiff),
		MadDailyLimits:    genv.ToProtoMadDailyLimits(s.Store().MateReg.Adv.DropDailyLimit),
	}

	world.MakeReward(s, killed, &out.Reward)

	if myHero.IsRegisteredRanking() {
		player, err := ranking.GetAdvRankByType(packet.AdvType, s.UserId(), &myHero.RegServer)
		if err == nil {
			out.Rank = int32(player.Rank)
		} else if packet.AdvType == cms.AdvTypeHero {
			// mate ranking can be missing
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	rtlog.Log(
		zapper.String("AdvType", packet.AdvType.String()),
		zapper.Int("CurStageNo", int(myAdv.CurrentStageRow.No)),
		zapper.Int("CurDifficulty", myAdv.Difficulty),
		zapper.Int("HighStageNo", int(myAdv.HighestStageNo)),
		zapper.Int("HighDifficulty", myAdv.HighestStageDiff),
		zapper.Int("AreaFlag", myAdv.AreaFlag),
		zapper.Int("Rank", int(out.Rank)),
		zapper.Float64("ClearTimeSec", clearTimeSec),
		myHero.ClientCombatPowerLogField(),
	)

	c.JSON(http.StatusOK, out)
}

func saveRanking(s *session.FSession, colorVal float64, advType cms.EAdvType) error {
	myHero := s.Store().Hero

	if !myHero.IsRegisteredRanking() {
		return nil
	}

	if err := ranking.SaveAdvWithType(advType, s, colorVal); err != nil {
		return err
	}

	switch advType {
	case cms.AdvTypeHero:
		wtrack.RegisterFestivalStageRankingIfNeeded(s)
	case cms.AdvTypeMate:
		mateStageRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeMateStage].No
		wdb.InsertIgnoreRankingReward(s.UserId(), mateStageRankingPackNo)
	}

	return nil
}

// determineNextStageOnWin returns the next stage and difficulty, and whether it is a new area
func determineNextStageOnWin(myAdv *genv.FAdvCommon, advType cms.EAdvType,
	stay bool, repeatArea bool) (*cms.FAdvStageRow, int, bool) {

	var nextStage *cms.FAdvStageRow
	var isNewArea bool

	curStage := myAdv.CurrentStageRow
	nextDifficulty := myAdv.Difficulty

	if shouldAdvRepeatArea(myAdv, advType, repeatArea, true) {
		nextStage = getFirstStageOfArea(myAdv.CurrentStageRow)
		isNewArea = false
	} else if stay {
		nextStage = curStage
	} else {
		row, wrap := cms.GetNextStage(curStage, nextDifficulty)
		nextStage = row
		if wrap {
			nextDifficulty++
			isNewArea = true
		} else if nextStage.AdvAreaNo != curStage.AdvAreaNo {
			isNewArea = true
		}
	}

	if myAdv.ReservedGoTo != nil {
		// override next stage by cheat
		nextStage = myAdv.ReservedGoTo.StageRow
		nextDifficulty = myAdv.ReservedGoTo.Difficulty
		if nextDifficulty < myAdv.Difficulty {
			isNewArea = false
		} else if nextDifficulty > myAdv.Difficulty {
			isNewArea = true
		} else if nextStage.AdvAreaNo < curStage.AdvAreaNo {
			isNewArea = false
		} else if nextStage.AdvAreaNo > curStage.AdvAreaNo {
			isNewArea = true
		} else {
			isNewArea = false
		}
		myAdv.ReservedGoTo = nil
	}

	return nextStage, nextDifficulty, isNewArea
}

func prepareDbMateAdvDropDailyLimit(store *genv.FStore, itemDiff *genv.FItemDiff,
	dbAdv *wdb.FAdvToWin) {

	if dbAdv.AdvType != cms.AdvTypeMate {
		return
	}

	prevLimit := store.MateReg.Adv.DropDailyLimit

	if genv.IsEmptyItemDiff(itemDiff) {
		dbAdv.MateAdvDropDailyLimit = prevLimit
		return
	}

	nextLimit := &genv.FMateAdvDropDailyLimit{
		ResetCounter: prevLimit.ResetCounter,
		DropCounts:   maps.Clone(prevLimit.DropCounts),
	}

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}

		limitPackRow := action.Row().MateAdvDropDailyLimitPackNoRow
		if limitPackRow == nil {
			continue
		}

		var amount int

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			amount = ia.Amount
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			amount = len(ia.Entries)
		default:
			continue
		}

		nextLimit.DropCounts[limitPackRow.No] += amount
	}

	dbAdv.MateAdvDropDailyLimit = nextLimit
}

func applyDbMateAdvDropDailyLimit(store *genv.FStore, dbAdv *wdb.FAdvToWin) {
	if dbAdv.MateAdvDropDailyLimit == nil {
		return
	}

	store.MateReg.Adv.DropDailyLimit = dbAdv.MateAdvDropDailyLimit
}
*/
