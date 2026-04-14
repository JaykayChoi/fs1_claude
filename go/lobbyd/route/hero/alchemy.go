package hero

/*
import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

type fMaStartCreateYard struct {
	s           *session.FSession
	ma          *genv.FMasekiAlchemy
	startedTime time.Time
	finishTime  time.Time
	duration    time.Duration
}

type fMaFinishCreateYard struct {
	s        *session.FSession
	ma       *genv.FMasekiAlchemy
	itemDiff *genv.FItemDiff
}

type fMaEnchantYard struct {
	s        *session.FSession
	ma       *genv.FMasekiAlchemy
	itemDiff *genv.FItemDiff
}

func handleMasekiAlchemyStartCreate(c *gin.Context) {
	packet := &c2l.FHeroMasekiAlchemyStartCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateMaStartCreate(c)
	if yard == nil {
		return
	}

	if err := wdb.MaStartCreate(yard.s.UserId(),
		yard.ma, yard.startedTime, yard.finishTime); err != nil {

		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.ma.IsLoaded = true
	yard.ma.CreateFinishTime = yard.finishTime

	rtutil.Log(c, zapper.String("Duration", yard.duration.String()))

	out := &l2c.FHeroMasekiAlchemyStartCreate{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(yard.ma),
	}

	c.JSON(http.StatusOK, out)
}

func handleMasekiAlchemyFinishCreate(c *gin.Context) {
	packet := &c2l.FHeroMasekiAlchemyFinishCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateMaFinishCreate(c)
	if yard == nil {
		return
	}

	if err := wdb.MaFinishCreate(yard.s.UserId(), yard.ma, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.ma.IsLoaded = true
	yard.ma.CreateFinishTime = time.Time{}
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	rtutil.Log(c, zapper.Int("Amount", yard.itemDiff.OkCount))

	out := &l2c.FHeroMasekiAlchemyFinishCreate{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(yard.ma),
		ItemStatus:    witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleMasekiAlchemyEnchant(c *gin.Context) {
	packet := &c2l.FHeroMasekiAlchemyEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateMaEnchant(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.MaEnchant(yard.s.UserId(), yard.ma, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.ma.IsLoaded = true
	yard.ma.ApplyEnchant()

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	world.UpdateContentStat(yard.s, genv.ContentStatFlagMa)
	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMaseki)

	rtutil.Log(c, zapper.Int("Grade", yard.ma.Grade), zapper.Int("Lv", yard.ma.Lv),
		zapper.Int("Step", yard.ma.Step))

	out := &l2c.FHeroMasekiAlchemyEnchant{
		MasekiAlchemy: genv.ToProtoMasekiAlchemy(yard.ma),
		ItemStatus:    witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func validateMaStartCreate(c *gin.Context) *fMaStartCreateYard {
	s := validateMaInProgress(c)
	if s == nil {
		return nil
	}

	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy
	if !myMa.CreateFinishTime.IsZero() {
		rtutil.JsonSerr(c, serr.CodeAlreadyStarted)
		return nil
	}

	startedTime := timeop.UnixSecNow()

	// reduction ratio, 0: no stat, 1.0: no change
	ratio := myHero.ContentStat[cms.ContentStatTypeTaliaCreateDurationRatio]
	duration := world.GetMaCreateDuration(ratio)
	finishTime := startedTime.Add(duration)

	return &fMaStartCreateYard{
		s:           s,
		ma:          myMa,
		startedTime: startedTime,
		finishTime:  finishTime,
		duration:    duration,
	}
}

func validateMaFinishCreate(c *gin.Context) *fMaFinishCreateYard {
	s := validateMaInProgress(c)
	if s == nil {
		return nil
	}

	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy
	if myMa.CreateFinishTime.IsZero() {
		rtutil.JsonSerr(c, serr.CodeNotStarted)
		return nil
	}

	if myMa.CreateFinishTime.After(time.Now()) {
		rtutil.JsonSerr(c, serr.CodeNotFinished)
		return nil
	}

	itemDiff, err := witem.CreateMasekiByAlchemy(c, s)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fMaFinishCreateYard{
		s:        s,
		ma:       myMa,
		itemDiff: itemDiff,
	}
}

func validateMaEnchant(c *gin.Context, packet *c2l.FHeroMasekiAlchemyEnchant) *fMaEnchantYard {
	s := validateMaInProgress(c)
	if s == nil {
		return nil
	}

	myMa := s.Store().User.MasekiAlchemy
	if myMa.Grade != int(packet.CurGrade) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return nil
	}
	if myMa.Lv != int(packet.CurLv) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return nil
	}
	if myMa.Step != int(packet.CurStep) {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return nil
	}
	if !myMa.CanEnchant() {
		rtutil.JsonSerr(c, serr.CodeMaxStep)
		return nil
	}

	myInven := s.Store().Inven
	enchantRow := cms.MaEnchantRows[packet.CurGrade-1][packet.CurLv-1][packet.CurStep-1]
	consumeItem := witem.GetStackable(myInven, enchantRow.ItemNo)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(consumeItem, int(enchantRow.Amount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fMaEnchantYard{
		s:        s,
		ma:       s.Store().User.MasekiAlchemy,
		itemDiff: itemDiff,
	}
}

func validateMaInProgress(c *gin.Context) *session.FSession {
	s := validateHeroInProgress(c)
	if s == nil {
		return nil
	}

	if !wunlock.IsMasekiAlchemyUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return s
}
*/
