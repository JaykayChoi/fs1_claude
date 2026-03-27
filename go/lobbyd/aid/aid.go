package aid

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wdb"
	"sync"
)

var gIdSet map[cms.FAccountId]bool
var gIdCh chan cms.FAccountId
var gQuitCh chan struct{}
var gQuitWg sync.WaitGroup
var gRand *random.FGen

func Init() error {
	gIdSet = make(map[cms.FAccountId]bool)

	err := wdb.LoadAccountId(gIdSet)
	if err != nil {
		return err
	}

	gIdCh = make(chan cms.FAccountId, gconf.AidFetchSize)
	gQuitCh = make(chan struct{}, 1)

	gRand = random.NewUnlocked()

	gQuitWg.Add(1)
	go fetch()

	zapper.Debug("Loaded Account Id", "Size", len(gIdSet),
		"Min", gconf.AidRangeMin, "Max", gconf.AidRangeMax,
		"MaxZeroDigit", gconf.AidMaxZeroDigit,
		"FetchSize", gconf.AidFetchSize)

	return nil
}

func Shutdown() {
	gQuitCh <- struct{}{}
	gQuitWg.Wait()

	zapper.Debug("Shutdown done for Account Id generator")
}

// zero return value indicates the error(maybe shutdown)
func New() cms.FAccountId {
	return <-gIdCh
}

func fetch() {
WAIT:
	for {
		select {
		case gIdCh <- generate():
		case <-gQuitCh:
			close(gIdCh)
			break WAIT
		}
	}

	gQuitWg.Done()
}

func generate() cms.FAccountId {
	for {
		id := gRand.RangeInc(gconf.AidRangeMin, gconf.AidRangeMax)

		count := num.CountZeroDigit(id)
		if count > gconf.AidMaxZeroDigit {
			continue
		}

		digit := gRand.Range(1, 10)
		id += digit * 100000000
		accountId := cms.FAccountId(id)

		if gIdSet[accountId] {
			continue
		}

		gIdSet[accountId] = true
		return accountId
	}
}
*/
