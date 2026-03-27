package job

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wjob"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoQuest = errors.New("no quest in cms")
var gErrFinalJob = errors.New("at final job")

func Route(secure *gin.RouterGroup) {
	secure.POST("/job/status", handleStatus)
	secure.POST("/job/rewardQuest", handleRewardQuest)
	secure.POST("/job/promote", handlePromote)
	secure.POST("/job/reset", handleReset)
	secure.POST("/job/openAwak", handleOpenAwak)
	secure.POST("/job/enchantAwak", handleEnchantAwak)
	secure.POST("/job/exchangeAwak", handleExchangeAwak)
}

func handleStatus(c *gin.Context) {
	packet := &c2l.FJobStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if s.Store().Job == nil {
		var err error
		s.Store().Job, err = getOrCreateJob(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	if s.Store().JobAwak == nil {
		var err error
		s.Store().JobAwak, err = getOrCreateJobAwak(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	myJob := s.Store().Job
	myAwak := s.Store().JobAwak

	rtutil.Log(c, zapper.Int("GirlJobNo", int(myJob.GirlJobRow.No)),
		zapper.Int("LordJobNo", int(myJob.LordJobRow.No)))

	out := &l2c.FJobStatus{
		GirlJobNo:          myJob.GirlJobRow.No,
		LordJobNo:          myJob.LordJobRow.No,
		AllQuestPacks:      toProtoQuestPacks(myJob),
		UnlockedQuestPacks: toProtoQuestPackDetails(myJob),
		AwakEntries:        genv.ToProtoAwakEntries(myAwak),
		AwakAttrGroups:     genv.ToProtoAwakGroups(myAwak.Groups),
		AwakEnchantCount:   int32(myAwak.EnchantCount),
		AwakEnchantCost:    int32(myAwak.EnchantCost),
	}

	c.JSON(http.StatusOK, out)
}

func getOrCreateJob(userId cms.FUserId) (*genv.FJob, error) {
	myJob, err := wdb.GetJob(userId)
	if err == nil {
		if err = initJobFromDb(myJob); err != nil {
			return nil, err
		}
		return myJob, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	myJob = genv.NewJob()
	myJob.GirlJobRow = cms.InitialGirlJobRow
	myJob.LordJobRow = cms.InitialLordJobRow

	if err = unlockGirlQuestPack(myJob); err != nil {
		return nil, err
	}
	if err = unlockLordQuestPack(myJob); err != nil {
		return nil, err
	}

	err = wdb.CreateJob(userId, myJob)
	if err != nil {
		return nil, err
	}

	return myJob, nil
}

func initJobFromDb(myJob *genv.FJob) error {
	if err := initQuestStateAll(myJob); err != nil {
		return err
	}
	if err := initUnlockedQuestPacks(myJob); err != nil {
		return err
	}
	if err := wjob.InitActiveQuestPacks(myJob); err != nil {
		return err
	}
	return nil
}

func initUnlockedQuestPacks(myJob *genv.FJob) error {
	qs := &myJob.DbQuestStates
	qc := &myJob.DbQuestCounts
	dst := myJob.UnlockedQuestPacks

	for i := 0; i < int(cms.MaxJobTreeWidth); i++ {
		if questPack, err := wjob.NewQuestPack(i, qs[i], qc[i]); err != nil {
			return err
		} else if questPack != nil {
			dst[i] = questPack
		}
	}

	return nil
}

func initQuestStateAll(myJob *genv.FJob) error {
	qsa := myJob.DbQuestStateAll
	for i := range myJob.QuestPackStates {
		// read 2 bits each from qsa
		state := cms.EJobQuestPackState(qsa & 0x3)
		if !cms.IsValidJobQuestPackState(int32(state)) {
			return fmt.Errorf("invalid job quest pack state: %d", state)
		}
		myJob.QuestPackStates[i] = state
		qsa >>= 2
	}

	return nil
}

func unlockGirlQuestPack(myJob *genv.FJob) error {
	questPack, err := unlockQuestPack(myJob, myJob.GirlJobRow.JobQuestPackNoRow)
	if err != nil {
		return err
	}

	myJob.GirlQuestPack = questPack
	return nil
}

func unlockLordQuestPack(myJob *genv.FJob) error {
	questPack, err := unlockQuestPack(myJob, myJob.LordJobRow.JobQuestPackNoRow)
	if err != nil {
		return err
	}

	myJob.LordQuestPack = questPack
	return nil
}

func unlockQuestPack(myJob *genv.FJob, packRow *cms.FJobQuestPackRow) (*genv.FJobQuestPack, error) {
	state := myJob.QuestPackStates[packRow.PackIndex]
	switch state {
	case cms.JobQuestPackStateLocked:
		index := wjob.IndexEmptyUnlockedQuestPack(myJob)
		if index == -1 {
			return nil, fmt.Errorf("no empty space to unlock quest pack")
		}

		questPack := newQuestPackToUnlock(packRow, index)
		myJob.UnlockedQuestPacks[index] = questPack
		myJob.QuestPackStates[packRow.PackIndex] = cms.JobQuestPackStateUnlocked
		genv.PutQuestStateAll(&myJob.DbQuestStateAll, packRow.PackIndex, cms.JobQuestPackStateUnlocked)
		setDbUnlockedQuest(myJob, index)

		return questPack, nil

	case cms.JobQuestPackStateUnlocked:
		questPack := wjob.FindUnlockedQuestPack(myJob, packRow.No)
		if questPack == nil {
			return nil, fmt.Errorf("%d: no unlocked quest pack", packRow.No)
		}
		return questPack, nil

	case cms.JobQuestPackStateComplete:
		return nil, nil

	default:
		return nil, fmt.Errorf("pack %d no quest pack state: %d", packRow.No, state)
	}
}

func newQuestPackToUnlock(packRow *cms.FJobQuestPackRow, index int) *genv.FJobQuestPack {
	quests := make([]*genv.FJobQuest, len(packRow.JobQuestNoRows))
	for i := range quests {
		quests[i] = &genv.FJobQuest{
			State: cms.QuestStateInProgress,
			Count: 0,
		}
	}

	return &genv.FJobQuestPack{
		Index:  index,
		Row:    packRow,
		Quests: quests,
	}
}

func setDbQuestStateAllTogether(myJob *genv.FJob) {
	qsa := uint64(0)
	for i, state := range myJob.QuestPackStates {
		qsa |= uint64(state) << (i * 2)
	}

	myJob.DbQuestStateAll = qsa
}

func setDbUnlockedQuest(myJob *genv.FJob, index int) {
	questPack := myJob.UnlockedQuestPacks[index]
	dbState := genv.NewQuestPackState(questPack.Row.No)
	dbCounts := myJob.DbQuestCounts[index]

	for i, quest := range questPack.Quests {
		genv.PutQuestStateCount(i, quest.State, quest.Count, &dbState, dbCounts)
	}

	myJob.DbQuestStates[index] = dbState
}

func toProtoQuestPacks(myJob *genv.FJob) []co.FJobQuestPack {
	src := myJob.QuestPackStates
	dst := make([]co.FJobQuestPack, len(src))

	for i, state := range src {
		packRow := cms.JobQuestPackArr[i]
		entry := &dst[i]
		entry.No = packRow.No
		entry.State = state
	}

	return dst
}

func toProtoQuestPackDetails(myJob *genv.FJob) []co.FJobQuestPackDetail {
	src := myJob.UnlockedQuestPacks
	states := myJob.QuestPackStates

	dst := make([]co.FJobQuestPackDetail, 0, len(src))
	for _, pack := range src {
		if pack == nil {
			continue
		}

		entry := co.FJobQuestPackDetail{
			Pack: co.FJobQuestPack{
				No:    pack.Row.No,
				State: states[pack.Row.PackIndex],
			},
			Quests: toProtoJobQuests(pack.Quests, pack.Row),
		}

		dst = append(dst, entry)
	}

	return dst
}

func toProtoJobQuests(src []*genv.FJobQuest, packRow *cms.FJobQuestPackRow) []co.FJobQuest {
	dst := make([]co.FJobQuest, len(src))

	for i, questRow := range packRow.JobQuestNoRows {
		entry := &dst[i]
		entry.No = questRow.No
		entry.State = src[i].State
		entry.Count = src[i].Count
	}

	return dst
}

func getOrCreateJobAwak(userId cms.FUserId) (*genv.FJobAwak, error) {
	myAwak, err := wdb.GetJobAwak(userId)
	if err != nil {
		return nil, err
	}

	if !myAwak.IsLoaded {
		return myAwak, nil
	}

	if err = genv.InitJobAwakFromDb(myAwak); err != nil {
		return nil, err
	}

	return myAwak, nil
}
*/
