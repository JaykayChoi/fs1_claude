package cheat

/*
import (
	"fmt"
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
	"time"

	"github.com/gin-gonic/gin"
)

type fMaFinishCreateYard struct {
	s        *session.FSession
	ma       *genv.FMasekiAlchemy
	itemDiff *genv.FItemDiff
}

func handleJobCompleteQuest(c *gin.Context) {
	packet := &c2l.FCheatJobCompleteQuest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	myJob := s.Store().Job
	if myJob == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("no job"))
		return
	}

	questPack := myJob.GirlQuestPack
	if packet.Stance == cms.HeroStanceLord {
		questPack = myJob.LordQuestPack
	}
	if questPack == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("no job quest"))
		return
	}

	questIndex := slices.IndexFunc(questPack.Quests, func(quest *genv.FJobQuest) bool {
		return quest.State == cms.QuestStateInProgress
	})
	if questIndex == -1 {
		c.JSON(http.StatusOK, &l2c.FCheatJobCompleteQuest{
			QuestNo: cms.JobQuestNoInvalid,
		})
		return
	}

	questRow := questPack.Row.JobQuestNoRows[questIndex]
	questCount := uint16(questRow.QuestCount)
	dbQuest := wjob.PrepareDbQuestToSave(s.UserId(), questPack,
		questIndex, cms.QuestStateComplete, questCount)

	if err := wdb.SaveJobQuest(dbQuest); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	wjob.ApplyQuest(myJob, dbQuest)

	c.JSON(http.StatusOK, &l2c.FCheatJobCompleteQuest{
		QuestNo: questRow.No,
	})
}

func handleLumiSetExp(c *gin.Context) {
	packet := &c2l.FCheatLumiSetExp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myLumi := s.Store().User.Lumi
	if packet.Exp <= myLumi.Exp {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	if err := wdb.CheatLumiSetExp(s.UserId(), myLumi, packet.Exp); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	oldExp := int(myLumi.Exp)

	myLumi.Exp = packet.Exp
	myLumi.IsLoaded = true

	myLv := int(cms.GetLumiLvByExp(int(myLumi.Exp)).Lv)

	rtutil.Log(c, zapper.Int("OldExp", oldExp), zapper.Int("NewExp", int(myLumi.Exp)),
		zapper.Int("NewLv", int(myLv)))

	out := &l2c.FCheatLumiSetExp{
		Exp: packet.Exp,
	}

	c.JSON(http.StatusOK, out)
}

func handleMaCompleteCreate(c *gin.Context) {
	packet := &c2l.FCheatMaCompleteCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy
	if myMa.CreateFinishTime.IsZero() {
		rtutil.JsonSerr(c, serr.CodeNotStarted)
		return
	}

	finishTime, err := wdb.CheatMaCompleteCreate(s.UserId(), myMa)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myMa.IsLoaded = true
	myMa.CreateFinishTime = finishTime

	out := &l2c.FCheatMaCompleteCreate{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(myMa),
	}

	c.JSON(http.StatusOK, out)
}

func handleMaFinishCreate(c *gin.Context) {
	packet := &c2l.FCheatMaFinishCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy
	if myMa.CreateFinishTime.IsZero() {
		rtutil.JsonSerr(c, serr.CodeNotStarted)
		return
	}

	itemDiff, err := witem.CreateMasekiByAlchemy(c, s)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.MaFinishCreate(s.UserId(), myMa, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myMa.IsLoaded = true
	myMa.CreateFinishTime = time.Time{}
	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FCheatMaFinishCreate{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(myMa),
		ItemStatus:    witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleMaEnchant(c *gin.Context) {
	packet := &c2l.FCheatMaEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	grade := int(packet.Grade)
	lv := int(packet.Lv)
	step := int(packet.Step)

	if grade < 1 || grade > int(cms.MaxMasekiAlchemyGrade) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}
	if lv < 1 || lv > int(cms.MaxMasekiAlchemyLv) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}
	if step < 1 || step > int(cms.MaxMasekiAlchemyStep) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy

	if err := wdb.CheatMaEnchant(s.UserId(), myMa, grade, lv, step); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myMa.IsLoaded = true
	myMa.Grade = grade
	myMa.Lv = lv
	myMa.Step = step

	world.UpdateContentStat(s, genv.ContentStatFlagMa)
	world.SetHeroStatDirty(s, genv.UserStatFlagMaseki)

	rtutil.Log(c, zapper.Int("Grade", grade), zapper.Int("Lv", lv), zapper.Int("Step", step))

	out := &l2c.FCheatMaEnchant{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(myMa),
	}

	c.JSON(http.StatusOK, out)
}
*/
