package hero

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrAllSlotsLocked = errors.New("all slots are locked")
var gErrMismatchNumSlots = errors.New("mismatch number of slots")
var gErrOutOfBoundsLumiSlot = errors.New("out of bounds lumi slot index")
var gErrEmptyLumiSlot = errors.New("empty lumi slot")
var gErrInvalidLumiLv = errors.New("invalid lumi level")
var gErrLumiLvOutOfOrder = errors.New("lumi level out of order")
var gErrInvalidCollectionNo = errors.New("invalid collection no")

var gLumiFirstRng *random.FGen
var gLumiSecondRng *random.FGen
var gLumiThirdRng *random.FGen

type fLumiGazuaYard struct {
	c              *gin.Context
	s              *session.FSession
	inven          *genv.FInven
	lumi           *genv.FLumi
	gachaRow       *cms.FStatGachaRow
	itemDiff       *genv.FItemDiff
	trackDiff      *genv.FTrackDiff
	costItemRow    *cms.FItemRow
	costAmount     int
	numLockedSlots int

	resPreset *co.FLumiPreset
	resExp    int
}

type fLumiGetLvRewardYard struct {
	s        *session.FSession
	lumi     *genv.FLumi
	gachaRow *cms.FStatGachaRow
	itemDiff *genv.FItemDiff
}

func init() {
	gLumiFirstRng = random.NewLocked()
	gLumiSecondRng = random.NewLocked()
	gLumiThirdRng = random.NewLocked()
}

func handleLumiSetPresetName(c *gin.Context) {
	packet := &c2l.FHeroLumiSetPresetName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateLumiSetPresetName(c, packet)
	if s == nil {
		return
	}

	myLumi := s.Store().Hero.Lumi

	ensureLumiPresetSlots(&myLumi.Presets[packet.Preset])
	dbPreset := myLumi.Presets[packet.Preset] // copy
	dbPreset.Name = packet.Name

	if err := wdb.LumiSavePreset(s.UserId(), myLumi, &dbPreset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myLumi.Presets[packet.Preset].Name = packet.Name
	myLumi.IsLoaded = true

	world.SetHeroStatDirty(s, genv.HeroStatFlagMastery)

	rtutil.Log(c, zapper.Int("Preset", int(packet.Preset)), zapper.String("Name", packet.Name))

	out := &l2c.FHeroLumiSetPresetName{
		Preset: packet.Preset,
		Name:   packet.Name,
	}

	c.JSON(http.StatusOK, out)
}

func handleLumiGazua(c *gin.Context) {
	packet := &c2l.FHeroLumiGazua{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateLumiGazuaPacket(c, packet)
	if yard == nil {
		return
	}

	if err := consumeLumiGazua(yard); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	lumiGazua(yard)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItemLumi, int(yard.costAmount),
		0, 0, yard.trackDiff)

	if err := wdb.LumiSaveGazua(&wdb.FLumiSaveGazua{
		UserId:    yard.s.UserId(),
		Lumi:      yard.lumi,
		ItemDiff:  yard.itemDiff,
		TrackDiff: yard.trackDiff,
		DbPreset:  yard.resPreset,
		Exp:       yard.resExp,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	applyLumiGazua(yard)
	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMastery)

	myLv := int(cms.GetLumiLvByExp(int(yard.lumi.Exp)).Lv)

	rtutil.Log(c, zapper.Int("Preset", int(packet.Preset)),
		zapper.Int("Slots", int(packet.NumUnlockedSlots)),
		zapper.Int("Lv", myLv), zapper.Int("Exp", yard.resExp))

	out := &l2c.FHeroLumiGazua{
		LumiLv:     yard.lumi.FLumiLv,
		LumiPreset: yard.lumi.Presets[yard.resPreset.Preset],
		ItemDiff:   witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:  genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleLumiChangeLock(c *gin.Context) {
	packet := &c2l.FHeroLumiChangeLock{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateLumiChangeLock(c, packet)
	if s == nil {
		return
	}

	myLumi := s.Store().Hero.Lumi

	dbPreset := myLumi.Presets[packet.Preset]
	dbPreset.Slots[packet.SlotIndex].Locked = packet.Locked

	if err := wdb.LumiSavePreset(s.UserId(), myLumi, &dbPreset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myLumi.Presets[packet.Preset].Slots[packet.SlotIndex].Locked = packet.Locked
	myLumi.IsLoaded = true

	out := &l2c.FHeroLumiChangeLock{
		Preset:    packet.Preset,
		SlotIndex: packet.SlotIndex,
		Locked:    packet.Locked,
	}

	rtutil.Log(c, zapper.Int("Preset", int(packet.Preset)),
		zapper.Int("SlotIndex", int(packet.SlotIndex)),
		zapper.Bool("Locked", packet.Locked))

	c.JSON(http.StatusOK, out)
}

func handleLumiGetLvReward(c *gin.Context) {
	packet := &c2l.FHeroLumiGetLvReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateLumiGetLvReward(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.LumiSaveLvReward(yard.s.UserId(), yard.lumi, yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.lumi.RewardedLv = packet.LvToReward
	yard.lumi.IsLoaded = true
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	rtutil.Log(c, zapper.Int("RewardedLv", int(yard.lumi.RewardedLv)))

	out := &l2c.FHeroLumiGetLvReward{
		LumiLv:   yard.lumi.FLumiLv,
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateLumiSetPresetName(c *gin.Context,
	packet *c2l.FHeroLumiSetPresetName) *session.FSession {

	s := validateLumiPreset(c, packet.Preset, false)
	if s == nil {
		return nil
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return nil
	}

	return s
}

func validateLumiGazuaPacket(c *gin.Context, packet *c2l.FHeroLumiGazua) *fLumiGazuaYard {
	s := validateLumiPreset(c, packet.Preset, true)
	if s == nil {
		return nil
	}

	myLumi := s.Store().Hero.Lumi

	gachaRow := cms.GetLumiLvByExp(int(myLumi.Exp))
	numOpenSlots := int(gachaRow.NumOpenSlots)
	numLockedSlots := countLumiLockedSlots(&myLumi.Presets[packet.Preset], numOpenSlots)
	numUnlockedSlots := int(gachaRow.NumOpenSlots) - numLockedSlots
	if numUnlockedSlots != int(packet.NumUnlockedSlots) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrMismatchNumSlots)
		return nil
	}
	if numUnlockedSlots == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, gErrAllSlotsLocked)
		return nil
	}

	costItemRow := cms.LumiStatGachaPackRow.EnchantItemNoRow
	costAmount := cms.GetLumiEnchantCostAmount(numLockedSlots)

	resPreset := cloneLumiPreset(&myLumi.Presets[packet.Preset], numOpenSlots)

	return &fLumiGazuaYard{
		c:              c,
		s:              s,
		inven:          s.Store().Inven,
		lumi:           myLumi,
		gachaRow:       gachaRow,
		itemDiff:       genv.NewItemDiff(),
		trackDiff:      genv.NewTrackDiff(s, cms.QuestDomainGlobal),
		costItemRow:    costItemRow,
		costAmount:     costAmount,
		numLockedSlots: numLockedSlots,

		resPreset: resPreset,
		resExp:    int(myLumi.Exp),
	}
}

func validateLumiChangeLock(c *gin.Context, packet *c2l.FHeroLumiChangeLock) *session.FSession {
	s := validateLumiPreset(c, packet.Preset, true)
	if s == nil {
		return nil
	}

	myLumi := s.Store().Hero.Lumi

	gachaRow := cms.GetLumiLvByExp(int(myLumi.Exp))
	if packet.SlotIndex < 0 || packet.SlotIndex >= gachaRow.NumOpenSlots {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrOutOfBoundsLumiSlot)
		return nil
	}

	preset := &myLumi.Presets[packet.Preset]
	slots := preset.Slots
	if int(packet.SlotIndex) >= len(slots) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrEmptyLumiSlot)
		return nil
	}

	targetSlot := &slots[packet.SlotIndex]
	if targetSlot.Locked && packet.Locked {
		rtutil.JsonSerr(c, serr.CodeAlreadyLocked)
		return nil
	}
	if !targetSlot.Locked && !packet.Locked {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnlocked)
		return nil
	}

	return s
}

func validateLumiGetLvReward(c *gin.Context,
	packet *c2l.FHeroLumiGetLvReward) *fLumiGetLvRewardYard {

	s := validateLumiInProgress(c, true)
	if s == nil {
		return nil
	}

	myLumi := s.Store().Hero.Lumi
	myLv := cms.GetLumiLvByExp(int(myLumi.Exp)).Lv
	if packet.LvToReward >= myLv || packet.LvToReward < 1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidLumiLv)
		return nil
	}
	if packet.LvToReward != myLumi.RewardedLv+1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrInvalidLumiLv)
		return nil
	}

	gachaRow := cms.LumiStatGachaPackRow.StatGachaNoRows[packet.LvToReward-1]
	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    gachaRow.RewardItemNoRow,
		Amount: int(gachaRow.RewardItemAmount),
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fLumiGetLvRewardYard{
		s:        s,
		lumi:     myLumi,
		gachaRow: gachaRow,
		itemDiff: itemDiff,
	}
}

func validateLumiPreset(c *gin.Context, preset int32, shouldUnlock bool) *session.FSession {
	s := validateLumiInProgress(c, shouldUnlock)
	if s == nil {
		return nil
	}

	if !cms.IsPresetInBounds(preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	return s
}

func validateLumiInProgress(c *gin.Context, shouldUnlock bool) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if shouldUnlock && !wunlock.IsLumiUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return s
}

func ensureLumiPresetSlots(preset *co.FLumiPreset) {
	if preset.Slots == nil {
		preset.Slots = make([]co.FLumiSlot, 0)
	}
}

func countLumiLockedSlots(preset *co.FLumiPreset, maxSlots int) int {
	count := 0
	for i := range preset.Slots {
		if i >= maxSlots {
			break
		}
		if preset.Slots[i].Locked {
			count++
		}
	}
	return count
}

func cloneLumiPreset(preset *co.FLumiPreset, maxSlots int) *co.FLumiPreset {
	clone := &co.FLumiPreset{
		Preset: preset.Preset,
		Name:   preset.Name,
		Slots:  make([]co.FLumiSlot, maxSlots),
	}

	for i := range preset.Slots {
		if i >= maxSlots {
			break
		}
		clone.Slots[i] = preset.Slots[i]
	}

	return clone
}

func consumeLumiGazua(yard *fLumiGazuaYard) *serr.FError {
	consumeItem := witem.GetStackable(yard.inven, yard.costItemRow.No)
	if consumeItem == nil {
		return serr.New(serr.CodeInsufficientItem, nil)
	}

	witem.ConsumeStackItemToDiff(consumeItem, yard.costAmount, yard.itemDiff)
	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem,
		int(yard.costAmount), int(consumeItem.Row.No), 0, yard.trackDiff)

	return nil
}

func lumiGazua(yard *fLumiGazuaYard) {
	for i := range yard.resPreset.Slots {
		slot := &yard.resPreset.Slots[i]
		if slot.Locked {
			continue
		}
		lumiGazuaSlot(yard, slot)
	}

	yard.resExp = yard.resExp + yard.costAmount
}

func applyLumiGazua(yard *fLumiGazuaYard) {
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	yard.lumi.Exp = int32(yard.resExp)

	preset := &yard.lumi.Presets[yard.resPreset.Preset]
	preset.Slots = yard.resPreset.Slots

	yard.lumi.IsLoaded = true
}

func lumiGazuaSlot(yard *fLumiGazuaYard, slot *co.FLumiSlot) {
	attrPackRow := yard.gachaRow.StatGachaAttrPackNoRow
	dice := gLumiFirstRng.Index10K(attrPackRow.Weights)
	ratioRow := attrPackRow.StatGachaAttrRatioNoRows[dice]

	dice = gLumiSecondRng.Intn(len(attrPackRow.StatGachaAttrNoRows))
	attrRow := attrPackRow.StatGachaAttrNoRows[dice]

	gradeRow := cms.GetLumiAttrGradeRow(ratioRow.Grade)

	minVal := int(gradeRow.Min * attrRow.Value / attrRow.Range)
	maxVal := int(gradeRow.Max * attrRow.Value / attrRow.Range)
	// cms test에서 ratioRow.Min <= ratioRow.Max임을 보장하고 있다. 따라서 오차에 의해 값이 역전되는 경우 min 값에 맞춘다.
	if minVal > maxVal {
		maxVal = minVal
	}
	normVal := gLumiThirdRng.RangeInc(minVal, maxVal)

	slot.Stat = co.FHeroStat{
		StatType: attrRow.StatName,
		StatVal:  float64(normVal) * attrRow.Range,
	}
	slot.MaxStatVal = float64(maxVal) * attrRow.Range
	slot.Grade = ratioRow.Grade
}
*/
