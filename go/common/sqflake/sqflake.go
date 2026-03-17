package sqflake

import (
	"runtime"
	"sync/atomic"
	"time"
)

const (
	SqNodeBits      int64      = 8
	SqTimestampBits int64      = 41
	SqSequenceBits  int64      = 14
	SqSignBits      int64      = 1
	SqNodeShift                = SqSequenceBits
	SqTimeShift                = SqSequenceBits + SqNodeBits
	SqMaxNode       int64      = (1 << SqNodeBits) - 1
	SqMaxSequence   int64      = (1 << SqSequenceBits) - 1
	SqEpochYear     int        = 2024 // 2024/4/18 in Korea
	SqEpochMonth    time.Month = time.April
	SqEpochDay      int        = 17
	SqEpochHour     int        = 15
)

type FGen struct {
	epoch  int64
	node   int64
	lastId atomic.Int64
}

type Id int64

func NewGen(node int) *FGen {
	gen := &FGen{}

	epochTime := time.Date(SqEpochYear, SqEpochMonth, SqEpochDay, int(SqEpochHour), 0, 0, 0, time.UTC)
	gen.epoch = epochTime.UnixMilli()

	gen.node = int64(node)

	initialId := newRawId(gen.GetTimestamp(), gen.node, 0)
	gen.lastId.Store(int64(initialId))

	return gen
}

func NewId(timestamp, node, sequence int64) Id {
	return Id(newRawId(timestamp, node, sequence))
}

func (this *FGen) GetTimestamp() int64 {
	return time.Now().UnixMilli() - this.epoch
}

func (this *FGen) Next() Id {
	for {
		old := Id(this.lastId.Load())
		oldTimestamp := old.Timestamp()
		curTimestamp := this.GetTimestamp()

		if curTimestamp > oldTimestamp {
			next := newRawId(curTimestamp, this.node, 0)
			if this.lastId.CompareAndSwap(int64(old), next) {
				return Id(next)
			}
			continue
		}

		oldSequence := old.Sequence()
		if old.Sequence() < SqMaxSequence {
			next := newRawId(oldTimestamp, this.node, oldSequence+1)
			if this.lastId.CompareAndSwap(int64(old), next) {
				return Id(next)
			}
			continue
		}

		runtime.Gosched()
	}
}

func (this Id) Timestamp() int64 {
	return int64(this) >> SqTimeShift
}

func (this Id) Node() int64 {
	return (int64(this) >> SqNodeShift) & SqMaxNode
}

func (this Id) Sequence() int64 {
	return int64(this) & SqMaxSequence
}

func newRawId(timestamp, node, sequence int64) int64 {
	return (timestamp << SqTimeShift) | (node << SqNodeShift) | sequence
}
