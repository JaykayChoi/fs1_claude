package rtutil

import (
	"fs1/common/config"
	"fs1/gatewayd/gconf"
	"sync/atomic"
)

type FAntiSpamLogEntry struct {
	*config.FAntiSpamEntry
	Counter atomic.Int32
}

type FAntiSpamLog []FAntiSpamLogEntry

func NewGlobalAntiSpamLog() FAntiSpamLog {
	log := make(FAntiSpamLog, len(gconf.GlobalAntiSpamLog))
	for i := range log {
		log[i].FAntiSpamEntry = &gconf.GlobalAntiSpamLog[i]
	}
	return log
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
