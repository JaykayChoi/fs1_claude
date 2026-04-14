package job

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wjob"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

type fPromoteYard struct {
	s          *session.FSession
	questPack  *genv.FJobQuestPack
	fromJobRow *cms.FJobRow
	toJobRow   *cms.FJobRow
}

type fResetYard struct {
	s          *session.FSession
	questPack  *genv.FJobQuestPack
	fromJobRow *cms.FJobRow
	itemDiff   *genv.FItemDiff
}

func handlePromote(c *gin.Context) {
	packet := &c2l.FJobPromote{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validatePromotePacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.String("Stance", packet.Stance.String()), zapper.Int("JobNo", int(packet.No)))

	myJob := yard.s.Store().Job

	dbPromote := wjob.PrepareDbPromote(yard.s.UserId(), myJob, yard.questPack, yard.fromJobRow,
		yard.toJobRow)

	if err := wdb.PromoteJob(dbPromote); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	wjob.ApplyPromote(myJob, dbPromote)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagJob)

	out := &l2c.FJobPromote{
		Stance:             packet.Stance,
		No:                 packet.No,
		AllQuestPacks:      toProtoQuestPacks(myJob),
		UnlockedQuestPacks: toProtoQuestPackDetails(myJob),
	}

	c.JSON(http.StatusOK, out)
}

func handleReset(c *gin.Context) {
	packet := &c2l.FJobReset{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateResetPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.String("Stance", packet.Stance.String()))

	myJob := yard.s.Store().Job
	myAwak := yard.s.Store().JobAwak

	dbReset := wjob.PrepareDbReset(yard.s.UserId(), myJob, yard.fromJobRow, yard.itemDiff, myAwak)

	if err := wdb.ResetJob(dbReset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wjob.ApplyReset(myJob, myAwak, dbReset)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagJob)

	out := l2c.FJobReset{
		Stance:          packet.Stance,
		No:              dbReset.ToJobRow.No,
		ItemDiff:        witem.ItemDiffToProtoItems(yard.s, dbReset.ItemDiff),
		AwakAttrGroups:  genv.ToProtoAwakGroups(myAwak.Groups),
		AwakEnchantCost: int32(myAwak.EnchantCost),
	}

	c.JSON(http.StatusOK, out)
}

func validatePromotePacket(c *gin.Context, packet *c2l.FJobPromote) *fPromoteYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myHero := s.Store().User
	myJob := s.Store().Job

	jobRow, questPack := wjob.GetJobByStance(myJob, packet.Stance)
	if jobRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if packet.No == jobRow.No {
		rtutil.JsonSerr(c, serr.CodeJobAlreadyPromoted)
		return nil
	}

	childIndex := slices.IndexFunc(jobRow.ChildJobNo, func(childNo cms.FJobNo) bool {
		return childNo == packet.No
	})
	if childIndex == -1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoJob)
		return nil
	}

	toJobRow := jobRow.ChildJobNoRows[childIndex]
	if myHero.LvRow.Lv < toJobRow.ReqHeroLv {
		rtutil.JsonSerr(c, serr.CodeNotEnoughLv)
		return nil
	}

	state := myJob.QuestPackStates[jobRow.JobQuestPackNoRow.PackIndex]
	if state != cms.JobQuestPackStateComplete {
		if questPack == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrFinalJob)
			return nil
		}
		for _, quest := range questPack.Quests {
			if quest.State != cms.QuestStateRewarded {
				rtutil.JsonSerr(c, serr.CodeJobQuestInvalidState)
				return nil
			}
		}
	}

	return &fPromoteYard{
		s:          s,
		questPack:  questPack,
		fromJobRow: jobRow,
		toJobRow:   toJobRow,
	}
}

func validateResetPacket(c *gin.Context, packet *c2l.FJobReset) *fResetYard {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myJob := s.Store().Job
	myAwak := s.Store().JobAwak

	jobRow, questPack := wjob.GetJobByStance(myJob, packet.Stance)
	if jobRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	if jobRow.RootJobNoRow == nil {
		rtutil.JsonSerr(c, serr.CodeJobDisqualifiedToReset)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	refundAmount := myAwak.EnchantCost
	if refundAmount > 0 {
		refundNoRow := cms.JobAwakMaterialRow.ExchangeItemNoRow
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    refundNoRow,
			Amount: refundAmount,
		}, itemDiff)
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return nil
		}
	}

	return &fResetYard{
		s:          s,
		questPack:  questPack,
		fromJobRow: jobRow,
		itemDiff:   itemDiff,
	}
}
*/
