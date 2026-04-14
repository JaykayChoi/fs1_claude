package job

/*
import (
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wjob"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fAwakValidationYard struct {
	s     *session.FSession
	inven *genv.FInven
	hero  *genv.FUser
	awak  *genv.FJobAwak
	job   *genv.FJob
}

func handleOpenAwak(c *gin.Context) {
	packet := &c2l.FJobOpenAwak{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	vYard := validateAwak(c)
	if vYard == nil {
		return
	}

	if !wunlock.IsJobUnlocked(vYard.s.Store()) {
		rtutil.JsonSerr(c, serr.CodeJobAwakLocked)
		return
	}

	indices := wjob.FindAwakEntriesToOpen(vYard.awak, vYard.job)
	if len(indices) == 0 {
		rtutil.JsonSerr(c, serr.CodeJobAwakNoSlotToOpen)
		return
	}

	costNo := cms.JobAwakMaterialRow.ItemNo
	costAmount := int(cms.JobAwakMaterialRow.ItemAmount)
	itemDiff := world.NewConsumedItemDiff(c, vYard.s, costNo, costAmount)
	if itemDiff == nil {
		return
	}

	dice := random.Intn(len(indices))
	entryIndex := indices[dice]
	entry := vYard.awak.Entries[entryIndex]
	rtutil.Log(c, zapper.Int("JaNo", int(entry.Row.No)))

	dbAwak := wjob.PrepareDbOpenAwak(vYard.s.UserId(), vYard.awak, entryIndex, itemDiff)

	if err := wdb.SaveJobAwak(dbAwak); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(vYard.s, itemDiff)
	wjob.ApplyOpenAwak(vYard.awak, dbAwak)

	world.SetHeroStatDirty(vYard.s, genv.UserStatFlagJob)

	out := &l2c.FJobOpenAwak{
		No:         entry.Row.No,
		AttrGroups: genv.ToProtoAwakGroups(entry.Groups),
		ItemDiff:   witem.ItemDiffToProtoItems(vYard.s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleEnchantAwak(c *gin.Context) {
	packet := &c2l.FJobEnchantAwak{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	vYard := validateAwak(c)
	if vYard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("JaNo", int(packet.No)))

	entryIndex, entry := wjob.GetAwakEntry(vYard.awak, packet.No)
	if entry == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if !entry.IsOpened {
		rtutil.JsonSerr(c, serr.CodeJobAwakIsClosedSlot)
		return
	}

	costNo := cms.JobAwakMaterialRow.ExchangeItemNo
	costAmount := cms.GetJobAwakEnchantCost(entry.Groups[0].Lv, entry.Row)
	if costAmount == 0 {
		rtutil.JsonSerr(c, serr.CodeMaxEnchantLv)
		return
	}

	itemDiff := world.NewConsumedItemDiff(c, vYard.s, costNo, costAmount)
	if itemDiff == nil {
		return
	}

	dbAwak := wjob.PrepareDbEnchantAwak(vYard.s.UserId(), vYard.awak, entryIndex,
		costAmount, itemDiff)

	if err := wdb.SaveJobAwak(dbAwak); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(vYard.s, itemDiff)
	wjob.ApplyEnchantAwak(vYard.awak, dbAwak)

	rtutil.Log(c, zapper.Int("Lv", entry.Groups[0].Lv))

	world.SetHeroStatDirty(vYard.s, genv.UserStatFlagJob)

	out := &l2c.FJobEnchantAwak{
		No:           entry.Row.No,
		AttrGroups:   genv.ToProtoAwakGroups(entry.Groups),
		ItemDiff:     witem.ItemDiffToProtoItems(vYard.s, itemDiff),
		EnchantCount: int32(vYard.awak.EnchantCount),
		EnchantCost:  int32(vYard.awak.EnchantCost),
	}

	c.JSON(http.StatusOK, out)
}

func handleExchangeAwak(c *gin.Context) {
	packet := &c2l.FJobExchangeAwak{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	vYard := validateAwak(c)
	if vYard == nil {
		return
	}

	if !wjob.HasAwakAllOpenedSlots(vYard.awak) {
		rtutil.JsonSerr(c, serr.CodeJobAwakHasClosedSlot)
		return
	}

	if !validateExchangeCost(packet) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	rtutil.Log(c, zapper.Int("FromItemAmount", int(packet.From.Amount)),
		zapper.Int("ToItemAmount", int(packet.To.Amount)))

	itemDiff := genv.NewItemDiff()
	costRow := cms.JobAwakMaterialRow

	if !world.ExchangeStackItem(c, vYard.s, costRow.ItemNoRow, int(packet.From.Amount),
		costRow.ExchangeItemNoRow, int(packet.To.Amount), itemDiff) {
		return
	}

	out := l2c.FJobExchangeAwak{
		ItemDiff: witem.ItemDiffToProtoItems(vYard.s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateAwak(c *gin.Context) *fAwakValidationYard {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myInven := s.Store().Inven
	myHero := s.Store().User
	myAwak := s.Store().JobAwak
	myJob := s.Store().Job

	return &fAwakValidationYard{
		s:     s,
		inven: myInven,
		hero:  myHero,
		awak:  myAwak,
		job:   myJob,
	}
}

func validateExchangeCost(packet *c2l.FJobExchangeAwak) bool {
	costRow := cms.JobAwakMaterialRow
	if packet.From.No != costRow.ItemNo {
		return false
	}

	if packet.To.No != costRow.ExchangeItemNo {
		return false
	}

	if packet.From.Amount <= 0 {
		return false
	}

	if packet.To.Amount != packet.From.Amount*cms.FI64Id(costRow.ExchangeItemAmount) {
		return false
	}

	return true
}
*/
