package random

import (
	"encoding/hex"
	"fs1/common/container"
	"maps"
	"sync"
	"sync/atomic"
	"testing"
)

func TestUnlockedSameSeq(t *testing.T) {
	gen1 := NewUnlocked()
	gen1.SetSeed(1, 2)
	gen2 := NewUnlocked()
	gen2.SetSeed(1, 2)

	res1 := generate(gen1, 1000)
	res2 := generate(gen2, 1000)

	if !maps.Equal(res1, res2) {
		t.Fail()
	}

	res3 := generate(gen1, 5)
	t.Logf("1: %v\n", res3)
	res4 := generate(gen2, 5)
	t.Logf("2: %v\n", res4)

	if !maps.Equal(res3, res4) {
		t.Fail()
	}
}

func TestLockedSameSeq(t *testing.T) {
	const times int = 500000
	const parallel int = 4
	const timesPer = times / parallel

	gen1 := NewLocked()
	gen1.SetSeed(1000, 2000)
	gen2 := NewUnlocked()
	gen2.SetSeed(1000, 2000)

	res1 := make([]map[uint32]int, parallel)
	var wg sync.WaitGroup
	for i := 0; i < parallel; i++ {
		index := i
		wg.Add(1)
		go func(index int) {
			defer wg.Done()
			res1[index] = generate(gen1, timesPer)
		}(index)
	}
	wg.Wait()
	totalRes1 := make(map[uint32]int)
	for i := 0; i < parallel; i++ {
		container.MergeAddMap(totalRes1, res1[i])
	}

	res2 := generate(gen2, times)
	if !maps.Equal(totalRes1, res2) {
		t.Fail()
	}
}

func TestLockedSameSeqCh(t *testing.T) {
	const times int = 100000
	const parallel int = 4
	const timesPer = times / parallel

	gen1 := NewLockedWith(10000, 20000)
	gen2 := NewUnlockedWith(10000, 20000)

	res1 := make(map[uint32]int)
	ch := make(chan uint32, parallel)
	var done atomic.Uint32

	for i := 0; i < parallel; i++ {
		go func(outCh chan<- uint32) {
			for j := 0; j < timesPer; j++ {
				outCh <- gen1.Uint32()
			}
			if done.Add(1) == uint32(parallel) {
				close(outCh)
			}
		}(ch)
	}

	for v := range ch {
		res1[v] += 1
	}

	res2 := generate(gen2, times)
	if !maps.Equal(res1, res2) {
		t.Fail()
	}
}

func TestUnlockedUnsameSeq(t *testing.T) {
	const times int = 100000

	gen1 := NewUnlockedWith(10000, 20000)
	gen2 := NewUnlockedWith(10000, 20000)

	const parallel int = 4
	res1 := make([]map[uint32]int, parallel)
	var wg sync.WaitGroup
	for i := 0; i < parallel; i++ {
		index := i
		wg.Add(1)
		go func(index int) {
			defer wg.Done()
			defer func() {
				// unlocked access may cause panic
				if r := recover(); r != nil {
					t.Logf("Recovered from %v", r)
				}
			}()
			res1[index] = generate(gen1, times/parallel)
		}(index)
	}
	wg.Wait()
	totalRes1 := make(map[uint32]int)
	for i := 0; i < parallel; i++ {
		container.MergeAddMap(totalRes1, res1[i])
	}

	res2 := generate(gen2, times)
	// unlocked parallel access cannot produce properly
	if maps.Equal(totalRes1, res2) {
		t.Fail()
	}
}

func TestResetSeed(t *testing.T) {
	gen1 := NewUnlocked()

	_ = generate(gen1, 1000)

	gen1.ResetSeed()
	gen2 := NewUnlockedWith(gen1.Seed())

	res1 := generate(gen1, 1000)
	res2 := generate(gen2, 1000)
	if !maps.Equal(res1, res2) {
		t.Fail()
	}
}

func TestRandomIndex(t *testing.T) {
	gen1 := NewUnlocked()

	for i := 0; i < 100000; i++ {
		length := gen1.RangeInc(1, 20)
		weights := gen1.Integer32(length, 1, 1000)

		// if it fails, it will panic
		gen1.Index(weights)
	}
}

func TestPcgMarshal(t *testing.T) {
	gen1 := NewUnlocked()
	gen1.SetSeed(1, 2)
	data := gen1.State()

	if len(data) != 20 || string(data[:4]) != "pcg:" {
		t.Fatalf("pcg binary: %v\n", data)
	}

	// write code to print data as hex string
	hexString := hex.EncodeToString(data)

	t.Logf("state: 0x%v\n", hexString)
}

func generate(gen *FGen, times int) map[uint32]int {
	res := make(map[uint32]int)

	for i := 0; i < times; i++ {
		v := gen.Uint32()
		res[v] += 1
	}

	return res
}
