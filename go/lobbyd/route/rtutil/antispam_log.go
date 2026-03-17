package rtutil

import (
	"fs1/common/config"
	"fs1/lobbyd/gconf"
	"sync"
	"sync/atomic"
)

type FAntiSpamLogEntry struct {
	*config.FAntiSpamEntry
	Counter atomic.Int32
}

type FAntiSpamLog []FAntiSpamLogEntry

var gSessionAntiSpamLogPool = sync.Pool{
	New: func() interface{} {
		log := make(FAntiSpamLog, len(gconf.SessionAntiSpamLog))
		for i := range log {
			log[i].FAntiSpamEntry = &gconf.SessionAntiSpamLog[i]
		}
		return log
	},
}

func NewGlobalAntiSpamLog() FAntiSpamLog {
	log := make(FAntiSpamLog, len(gconf.GlobalAntiSpamLog))
	for i := range log {
		log[i].FAntiSpamEntry = &gconf.GlobalAntiSpamLog[i]
	}
	return log
}

func NewSessionAntiSpamLog() FAntiSpamLog {
	log := gSessionAntiSpamLogPool.Get().(FAntiSpamLog)
	for i := range log {
		log[i].Counter.Store(0)
	}
	return log
}

func ReleaseSessionAntiSpamLog(log FAntiSpamLog) {
	gSessionAntiSpamLogPool.Put(log)
}

// 1st return value: true if the path should be logged.
// 2nd return value: true if the path is registerd to anti spam
// 3rd return value: log counter if first two return values are true
func (this FAntiSpamLog) Filter(path string) (bool, bool, int) {
	for i := range this {
		entry := &this[i]
		if entry.Path != path {
			continue
		}
		val := entry.Counter.Add(1)
		if val%entry.Interval == 1 {
			return true, true, int(val)
		}
		return false, true, 0
	}
	return true, false, 0
}
