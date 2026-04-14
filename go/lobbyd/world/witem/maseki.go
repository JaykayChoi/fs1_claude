package witem

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/proto/co"
	"fs1/serr"
	"slices"
	"time"

	"github.com/gin-gonic/gin"
)

type fGenMasekiAttrYard struct {
	// input
	rng         *random.FGen
	count       int
	useSameAttr bool
	attrPackRow *cms.FMasekiAttrPackRow

	// intermediate
	attrRow *cms.FMasekiAttrRow
	// for distinct pick
	candiTotalWeight int
	candiWeights     []int32

	// output
	attrs []co.FHeroStat
}

func EnchantMaseki(itemRow *cms.FItemRow, rng *random.FGen, opt *co.FUniqueItemOptMs) {
	masekiRow := itemRow.MasekiNoRow
	optionRow := cms.GetMasekiOptionByItemGrade(itemRow.ItemGrade)

	yard := &fGenMasekiAttrYard{
		rng:         rng,
		count:       int(optionRow.OptionCount3),
		useSameAttr: optionRow.UseSameAttribute3,
		attrPackRow: masekiRow.MasekiAttrPack3NoRow,
	}
	genMasekiAttr(yard)
	opt.Enchant = yard.attrs
}

func CreateMasekiByAlchemy(c *gin.Context, s *session.FSession) (*genv.FItemDiff, *serr.FError) {
	myHero := s.Store().User
	myMa := myHero.MasekiAlchemy
	itemDiff := genv.NewItemDiff()

	gain := myHero.ContentStat[cms.ContentStatTypeTaliaCreateGain]
	tryCount := GetMaCreateCount(gain)

	for range tryCount {
		item, dropRow := DropMaseki(cms.GetMaDropPackRow(), myMa, s.Rng())
		if cms.IsUniqueType(dropRow.ItemNoRow.ItemType) {
			for range item.Amount {
				opt := TryNewSimpleUniqueItemOpt(dropRow.ItemNoRow)
				IncItemGroupToDiff(s, &genv.FItem{
					Row: dropRow.ItemNoRow,
					Opt: opt,
				}, itemDiff)
			}
		} else {
			IncItemGroupToDiff(s, &genv.FItem{
				Row:    dropRow.ItemNoRow,
				Amount: int(item.Amount),
			}, itemDiff)
		}
	}

	if err := ValidateDiff(c, s, itemDiff); err != nil {
		return nil, err
	}

	return itemDiff, nil
}

func GetMaCreateDuration(ratio float64) time.Duration {
	base := time.Duration(cms.TaliaMasekiAlchemyPackRow.MasekiCreateDuration) * time.Second
	return time.Duration(float64(base) * (1.0 - ratio))
}

func GetMaCreateCount(ratio float64) int {
	return int(cms.TaliaMasekiAlchemyPackRow.MasekiCreateGain) + int(ratio)
}

func finalizeUniqueItemOptMs(action *genv.FItemActionIncUnique, rng *random.FGen) {
	itemRow := action.Row()

	for _, entry := range action.Entries {
		opt := entry.OptObj.(*co.FUniqueItemOptMs)
		genMasekiInitialOpt(itemRow, rng, opt)
		entry.OptStr = mustMarshalUniqueItemOpt(opt)
	}
}

func genMasekiInitialOpt(itemRow *cms.FItemRow, rng *random.FGen, opt *co.FUniqueItemOptMs) {
	masekiRow := itemRow.MasekiNoRow
	optionRow := cms.GetMasekiOptionByItemGrade(itemRow.ItemGrade)

	yard := &fGenMasekiAttrYard{
		rng:         rng,
		count:       int(optionRow.OptionCount),
		useSameAttr: optionRow.UseSameAttribute,
		attrPackRow: masekiRow.MasekiAttrPackNoRow,
	}
	genMasekiAttr(yard)
	opt.Native = yard.attrs

	yard.count = int(optionRow.OptionCount2)
	yard.useSameAttr = optionRow.UseSameAttribute2
	yard.attrPackRow = masekiRow.MasekiAttrPack2NoRow
	genMasekiAttr(yard)
	opt.Bonus = yard.attrs
}

func genMasekiAttr(yard *fGenMasekiAttrYard) {
	yard.attrs = make([]co.FHeroStat, 0, yard.count)
	if yard.useSameAttr {
		genRepeatedMasekiAttr(yard)
	} else {
		genDistinctMasekiAttr(yard)
	}
}

func genRepeatedMasekiAttr(yard *fGenMasekiAttrYard) {
	for i := 0; i < yard.count; i++ {
		pickRepeatedMasekiAttr(yard)
		addRangedMasekiAttr(yard)
	}
}

func genDistinctMasekiAttr(yard *fGenMasekiAttrYard) {
	if yard.count == 0 {
		return
	}
	if yard.count == 1 {
		pickRepeatedMasekiAttr(yard)
		addRangedMasekiAttr(yard)
		return
	}

	yard.candiTotalWeight = 10_000
	yard.candiWeights = slices.Clone(yard.attrPackRow.Weights)

	for i := 0; i < yard.count; i++ {
		pickDistinctMasekiAttr(yard)
		addRangedMasekiAttr(yard)
	}
}

func pickRepeatedMasekiAttr(yard *fGenMasekiAttrYard) {
	count := len(yard.attrPackRow.MasekiAttrNoRows)
	// count == 0 is already error while loading
	if count == 1 {
		yard.attrRow = yard.attrPackRow.MasekiAttrNoRows[0]
		return
	}

	dice := yard.rng.Index10K(yard.attrPackRow.Weights)
	yard.attrRow = yard.attrPackRow.MasekiAttrNoRows[dice]
}

func pickDistinctMasekiAttr(yard *fGenMasekiAttrYard) {
	count := len(yard.attrPackRow.MasekiAttrNoRows)
	// count == 0 is already error while loading
	if count == 1 {
		yard.attrRow = yard.attrPackRow.MasekiAttrNoRows[0]
		return
	}

	dice := yard.rng.IndexWithTotal(yard.candiTotalWeight, yard.candiWeights)
	yard.attrRow = yard.attrPackRow.MasekiAttrNoRows[dice]
	yard.candiTotalWeight -= int(yard.candiWeights[dice])
	yard.candiWeights[dice] = 0
}

func addRangedMasekiAttr(yard *fGenMasekiAttrYard) {
	count := int(yard.attrRow.StepsInRange)
	val := yard.attrRow.StatMin + float64(yard.rng.Intn(count+1))*yard.attrRow.Range
	val = num.Min(val, yard.attrRow.StatMax)

	stat := co.FHeroStat{
		StatType: yard.attrRow.StatType,
		StatVal:  val,
	}

	yard.attrs = append(yard.attrs, stat)
}
*/
