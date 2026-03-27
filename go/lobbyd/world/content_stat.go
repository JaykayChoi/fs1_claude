package world

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"time"
)

func UpdateContentStat(s genv.ISession, flags int) {
	myHero := s.Store().Hero

	updateContentStatByTraining(s.Store(), flags)
	updateContentStatByFacility(s.Store(), flags)
	updateContentStatByMa(s.Store(), flags)
	updateContentStatByItem(s.Store(), flags)

	stat := &myHero.ContentStat
	stat.Assign(&myHero.TrainingContentStat)
	stat.Add(&myHero.FacilityContentStat)
	stat.Add(&myHero.MaContentStat)
	stat.Add(&myHero.ItemContentStat)

	for i := cms.ContentStatTypeNone + 1; i < cms.ContentStatTypeMax; i++ {
		val := num.Min(cms.GetContentStatLimit(i), stat[i])
		stat[i] = val
	}
}

func GetContentStatWithOneMoreTraining(s genv.ISession,
	training *wdb.FDbDgTraining) *cms.FContentStat {

	myHero := s.Store().Hero

	var stat cms.FContentStat
	stat.Assign(&myHero.ContentStat)

	if row, ok := cms.DgTraining[training.No]; ok {
		if row.Attribute == cms.HeroStatTypeNone && row.ContentAttribute != cms.ContentStatTypeNone {
			val := float64(0)
			if training.Lv == 1 {
				val = row.Value2
			} else {
				val = row.IncreaseAmount2
			}
			stat[row.ContentAttribute] += val
			limitContentStat(&stat, row.ContentAttribute)
		}
	}

	return &stat
}

func GetContentStatWithOneMoreFacility(s genv.ISession,
	facility *wdb.FDbDgFacility) *cms.FContentStat {

	myHero := s.Store().Hero

	var stat cms.FContentStat
	stat.Assign(&myHero.ContentStat)

	if row, ok := cms.DgAnt04[facility.No]; ok {
		stat[row.ContentStatType] += row.Value
		limitContentStat(&stat, row.ContentStatType)
	}

	return &stat
}

func GetMaCreateDuration(ratio float64) time.Duration {
	return witem.GetMaCreateDuration(ratio)
}

func GetMaCreateCount(ratio float64) int {
	return witem.GetMaCreateCount(ratio)
}

func updateContentStatByTraining(store *genv.FStore, flags int) {
	if flags&genv.ContentStatFlagTraining == 0 {
		return
	}

	myHero := store.Hero
	myDungeon := store.Dungeon

	stat := &myHero.TrainingContentStat
	stat.Clear()

	for _, training := range myDungeon.Trainings {
		if training.Lv < 1 {
			continue
		}
		row := cms.DgTraining[training.TrainingNo]
		if row.Attribute == cms.HeroStatTypeNone && row.ContentAttribute != cms.ContentStatTypeNone {
			val := row.Value2 + row.IncreaseAmount2*float64(training.Lv-1)
			stat[row.ContentAttribute] += val
		}
	}
}

func updateContentStatByFacility(store *genv.FStore, flags int) {
	if flags&genv.ContentStatFlagFacility == 0 {
		return
	}

	myHero := store.Hero
	myDungeon := store.Dungeon

	stat := &myHero.FacilityContentStat
	stat.Clear()

	for _, facility := range myDungeon.Facilities {
		stat[facility.Row.ContentStatType] += facility.Row.Value
	}
}

func updateContentStatByMa(store *genv.FStore, flags int) {
	if flags&genv.ContentStatFlagMa == 0 {
		return
	}

	myHero := store.Hero
	myMa := store.Hero.MasekiAlchemy

	stat := &myHero.MaContentStat
	stat.Clear()

	index := cms.GetMaEnchantIndex(myMa.Grade, myMa.Lv, myMa.Step)
	maStat := cms.MaEnchantToStat[index]
	for _, s := range maStat.Content {
		stat[s.Type] += s.Val
	}
}

func updateContentStatByItem(store *genv.FStore, flags int) {
	if flags&genv.ContentStatFlagItem == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.ItemContentStat
	stat.Clear()

	for _, packRow := range cms.ContentStatPackArr {
		if !witem.HasContract(store.Inven, packRow.ItemNo) {
			continue
		}
		for _, row := range packRow.ContentStatNoRows {
			stat[row.ContentStat] += row.Value
		}
	}
}

func limitContentStat(stat *cms.FContentStat, typ cms.EContentStatType) {
	if typ == cms.ContentStatTypeNone {
		return
	}
	val := num.Min(cms.GetContentStatLimit(typ), stat[typ])
	stat[typ] = val
}
*/
