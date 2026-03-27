package talent

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wjob"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/talent/darkLvUp", handleDarkLvUp)
	secure.POST("/talent/confirm", handleConfirmTalent)
	secure.POST("/talent/create", handleCreateTalent)
	secure.POST("/talent/createAuto", handleCreateTalentAuto)
	secure.POST("/talent/createAutoSet", handleCreateTalentAutoSet)
	secure.POST("/talent/setPresetName", handleSetPresetName)
	secure.POST("/talent/unsetPresetName", handleUnsetPresetName)
}

func MakeTalentReward(s *session.FSession, itemDiff *genv.FItemDiff, questDiff *genv.FQuestDiff,
	reward *co.FReward) {

	reward.OkItems = witem.ItemDiffToProtoItems(s, itemDiff)
	reward.NgItems = itemDiff.OverflowItems
	reward.Lv = s.Store().Hero.LvRow.Lv
	reward.JobQuests = wjob.QuestDiffToProto(questDiff)
}

func ToTalentPresets(src []co.FTalentPreset) genv.FTalentPresets {
	ret := make(genv.FTalentPresets)

	for preset, val := range src {
		if len(val.Talents) == 0 {
			continue
		}
		talentPresetEx := genv.NewTalentPresetEx(int32(preset))
		talentPresetEx.Preset = val.Preset
		talentPresetEx.Name = val.Name
		// Array indices do not represent talent slots. Talent slots are defined within a Talent.
		for _, val2 := range val.Talents {
			talentPresetEx.Talents[val2.Slot] = &val2
		}
		ret[int32(preset)] = talentPresetEx
	}
	return ret
}

func ToProtoTalentAutoCfg(src genv.FTalentAutoCfgEx) co.FTalentAutoCfg {
	ret := co.FTalentAutoCfg{
		Grade: src.Grade,
		Batch: src.Batch,
	}
	for _, cfg := range src.Cfgs {
		ret.Cfgs = append(ret.Cfgs, cfg)
	}
	return ret
}

func ToTalentAutoCfg(src co.FTalentAutoCfg) *genv.FTalentAutoCfgEx {
	ret := genv.NewFTalentAutoCfgEx()

	ret.Batch = src.Batch
	for _, val := range src.Cfgs {
		ret.Cfgs[val.Preset] = val
	}
	return ret
}

func GetTalentPresetInfos(userId cms.FUserId) (*genv.FTalentPresetInfo, error) {
	talentPresetInfo, err := wdb.GetTalentPresetInfo(userId)
	if err == nil {
		return talentPresetInfo, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	ret := genv.NewTalentPresetInfo()
	return ret, nil
}

func checkDarkLvUpCost(darkLv int, paidInstallment int, myInven *genv.FInven) (genv.IItemGroup, int, int, int, error) {
	row := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(darkLv)]
	if row == nil || row.Divide == 0 {
		err := fmt.Errorf("Invalid TalentCreateRatioPack data: %d", darkLv)
		return nil, 0, 0, 0, err
	}

	// Adjust cost value
	if paidInstallment == int(row.Divide) {
		err := fmt.Errorf("Already leveled up")
		return nil, 0, 0, 0, err
	}

	cost := int(row.ReqGold)

	// Check inventory gold
	ig := myInven.MapByItemNo[cms.ItemNoGold]
	if ig == nil {
		err := fmt.Errorf("Insufficient gold")
		return nil, 0, 0, 0, err
	}

	if err := ig.CanDecAmount(cost); err != nil {
		return nil, 0, 0, 0, err
	}

	// Calculate results
	newPaidInstallment := paidInstallment + 1
	if newPaidInstallment == int(row.Divide) {
		return ig, cost, 0, darkLv + 1, nil
	} else {
		return ig, cost, newPaidInstallment, darkLv, nil
	}
}

func createTalent(rng *random.FGen, heroLv int32, darkLv int32) (*co.FTalent, *[]cms.EHeroStatType, error) {
	// 1. Decide on the talent grade
	// 1-1. Select the TalentCreateRatio record based on the dark level.
	pack, ok := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(darkLv)]
	if !ok {
		err := fmt.Errorf("Invalid dark level: %d", darkLv)
		return nil, nil, err
	}
	// 1-2. Randomly decide on the grade
	createIndex := rng.IndexWithTotal(int(pack.CreateTotalWeight), pack.CreateWeights)
	grade := pack.TalentCreateRatioNoRows[createIndex].Grade

	// 2. Decide on the TalentCreate record
	slotDiceVal := rng.Index(cms.TalentCreateWeights)
	createRow := cms.TalentCreateArr[slotDiceVal]

	// 3. Fill the talent data
	talentLevel := heroLv + int32(rng.RangeInc(int(cms.TalentLevelDeltaMin), int(cms.TalentLevelDeltaMax)))
	if talentLevel < 1 {
		talentLevel = 1
	}
	talent := &co.FTalent{}
	talent.No = createRow.TalentNo
	talent.Level = talentLevel
	// Set talent grade
	talent.Grade = grade
	// Decide on the talent slot
	talent.Slot = createRow.SlotNo
	// Create base stats
	baseStats := createBaseStats(talentLevel, createRow, grade, rng)
	if baseStats == nil {
		return nil, nil, fmt.Errorf("no matching talent base stat table at slot: %d", talent.Slot)
	}
	talent.Base = *baseStats
	// Create random stats
	randomStats, randomStatTypes, err := createRandStats(createRow, grade, rng)
	if err != nil {
		zapper.Warn("Call createRandStats()", "Error", err, "Slot", talent.Slot)
	} else if randomStats != nil {
		talent.Rand = *randomStats
	}

	return talent, randomStatTypes, nil
}

func createBaseStats(talentLv int32, createRow *cms.FTalentCreateRow, grade cms.ETalentGradeType, rng *random.FGen) *[]co.FHeroStat {
	ret := make([]co.FHeroStat, 0)

	pack := createRow.TalentBaseAttrPackNoRow
	for _, gRow := range pack.TalentBaseAttributeGroupNoRows {
		baseStat := calStatByLv(gRow, talentLv, grade, rng)
		if baseStat != nil {
			ret = append(ret, *baseStat)
		}
	}

	return &ret
}

func calStatByLv(gRow *cms.FTalentBaseAttributeGroupRow, talentLv int32, grade cms.ETalentGradeType, rng *random.FGen) *co.FHeroStat {
	intervalLen := len(gRow.TalentBaseAttributeNo)
	if intervalLen == 0 {
		return nil
	}

	// Calculate stat value
	// Assign a default value if the interval length is one or if the level surpasses the last recorded value.
	val := gRow.TalentBaseAttributeNoRows[intervalLen-1].Value
	// Find the value for normal expected cases.
	llv := gRow.TalentBaseAttributeNoRows[0].Lv
	lval := gRow.TalentBaseAttributeNoRows[0].Value
	for i := 1; i < intervalLen; i++ {
		rlv := gRow.TalentBaseAttributeNoRows[i].Lv
		rval := gRow.TalentBaseAttributeNoRows[i].Value
		if talentLv <= rlv {
			val = lval + (float64(talentLv-llv)/float64(rlv-llv))*(rval-lval)
			// Calculate random variation
			temp := gRow.TalentBaseAttributeNoRows[i].ValueVariance
			perturbation := rng.RangeFloat64(-temp, temp)
			val += val * perturbation
			break
		}
		llv = rlv
		lval = rval
	}

	// Adjustment based on the talent grade.
	if gRow.Multiplier == 0 {
		val *= cms.TalentGradeMult[cms.FTalentGradeMultNo(grade)].Multiplier
	} else {
		val *= float64(gRow.Multiplier)
	}

	ret := &co.FHeroStat{
		StatType: gRow.StatType,
		StatVal:  val,
	}

	return ret
}

func createRandStats(createRow *cms.FTalentCreateRow, grade cms.ETalentGradeType, rng *random.FGen) (*[]co.FHeroStat, *[]cms.EHeroStatType, error) {
	randomRow := createRow.TalentRandAttrPackNoRow

	var multRow *cms.FTalentGradeMultRow
	for _, row := range cms.TalentGradeMultArr {
		if row.Grade == grade {
			multRow = row
		}
	}
	if multRow == nil {
		err := fmt.Errorf("no TalentGradeMulti record for grade(%d)", grade)
		return nil, nil, err
	}

	// Prepare probabilities for rolling the dice.
	packWeights := cms.TalentRandomWeights[randomRow.No]
	if packWeights == nil {
		err := fmt.Errorf("no Talent random weights for randomRow no (%d)", randomRow.No)
		return nil, nil, err
	}
	packGradeWeights := packWeights[grade]
	if packGradeWeights == nil {
		return nil, nil, nil
	}
	weights := make([]int32, 0, len(packGradeWeights))
	rows := make([]*cms.FTalentRandomAttributeRow, 0, len(packGradeWeights))
	for _, drop := range packGradeWeights {
		weights = append(weights, drop.Weight)
		rows = append(rows, drop.Row)
	}

	ret := make([]co.FHeroStat, 0)
	ret2 := make([]cms.EHeroStatType, 0)
	ignore := container.NewSet[cms.EHeroStatType]()
	// Roll the dice multiple times
	for i := 0; i < int(multRow.AddAttributeCount) && len(weights) > 0; {
		index := rng.Index(weights)
		row := rows[index]
		if !multRow.UseSameAttribute && !ignore.Add(row.StatType) {
			weights = append(weights[:index], weights[index+1:]...)
			rows = append(rows[:index], rows[index+1:]...)
			continue
		}
		count := int((row.StatMax - row.StatMin) / row.Range)
		val := row.StatMin + float64(rng.RangeInc(0, count))*row.Range
		stat := &co.FHeroStat{
			StatType: cms.EHeroStatType(row.StatType),
			StatVal:  val,
		}
		ret = append(ret, *stat)
		ret2 = append(ret2, row.StatType)
		i++
	}

	return &ret, &ret2, nil
}

func validateTalentInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myHero := s.Store().Hero

	if myHero.TalentStatus == nil || myHero.TalentStatus.PresetInfo.TalentPresets == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}

	return s
}

func countTalentOption(slice []cms.EHeroStatType) int {
	count := 0
	for _, value := range slice {
		if value != cms.HeroStatTypeNone {
			count++
		}
	}
	return count
}

func checkAutoSetting(autoSettingGrade cms.ETalentGradeType, autoSetting co.FTalentAutoCfgProperty, talent *co.FTalent,
	randStatTypes *[]cms.EHeroStatType) bool {

	grade := talent.Grade

	if grade < autoSettingGrade {
		return false
	}

	if !autoSetting.Use {
		return true
	}

	cond := getMatchingAutoSettingCond(autoSetting, talent.Slot)
	if cond == nil {
		return true
	}

	reqCnt := countTalentOption(cond)
	foundCnt := 0

	// 옵션이 안 붙은 경우
	if randStatTypes == nil || len(*randStatTypes) == 0 {
		return reqCnt == 0
	}

	for _, condStatType := range cond {
		for _, randStatType := range *randStatTypes {
			if condStatType == randStatType {
				foundCnt++
				break
			}
		}
	}
	return foundCnt >= reqCnt
}

func getMatchingAutoSettingCond(autoSetting co.FTalentAutoCfgProperty, slot int32) []cms.EHeroStatType {
	if slot >= 1 && slot <= 3 {
		return autoSetting.Cond1
	}
	if slot >= 4 && slot <= 6 {
		return autoSetting.Cond2
	}
	if slot >= 7 && slot <= 9 {
		return autoSetting.Cond3
	}

	return nil
}

// 3. Decompose automatically created abandoned talents.
func decomposeAbanbondedTalents(c *gin.Context, s *session.FSession, grades *[]cms.ETalentGradeType, diff *genv.FItemDiff, trackDiff *genv.FTrackDiff) *serr.FError {
	if grades != nil {
		for _, grade := range *grades {
			if err := decomposeTalent(c, s, grade, diff); err != nil {
				return err
			}
			wtrack.AccumulateToDiff(s, cms.TrackingTypeCreateTalent, 1, int(grade), 0, trackDiff)
		}
	}
	*grades = make([]cms.ETalentGradeType, 0)
	return nil
}

// Decompose talent
func decomposeTalent(c *gin.Context, s *session.FSession, grade cms.ETalentGradeType,
	itemDiff *genv.FItemDiff) *serr.FError {

	for _, row := range cms.TalentDecomposeArr {
		if row.Grade == grade {
			witem.IncItemGroupToDiff(s, &genv.FItem{
				Row:    row.GetItemNo1Row,
				Amount: int(row.Amount1),
			}, itemDiff)
			witem.IncItemGroupToDiff(s, &genv.FItem{
				Row:    row.GetItemNo2Row,
				Amount: int(row.Amount2),
			}, itemDiff)

			if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
				return err
			}
			return nil
		}
	}

	return nil
}
*/
