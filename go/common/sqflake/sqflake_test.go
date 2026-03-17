package sqflake

import (
	"fmt"
	"fs1/common/container"
	"sync"
	"testing"
)

func TestCompose(t *testing.T) {
	testCases := []struct {
		ts   int64
		node int64
		seq  int64
	}{
		{0, 0, 0},
		{10000000000, 5, 5000},
		{1<<SqTimestampBits - 1, SqMaxNode, SqMaxSequence},
	}

	for _, tc := range testCases {
		t.Run(fmt.Sprintf("%d-%d-%d", tc.ts, tc.node, tc.seq), func(t *testing.T) {
			id := NewId(tc.ts, tc.node, tc.seq)
			if id.Timestamp() != tc.ts || id.Node() != tc.node || id.Sequence() != tc.seq {
				t.Fatalf("compse fail for: %d", id)
				return
			}
		})
	}
}

func TestGenIncrease(t *testing.T) {

	gen := NewGen(0)

	var x, y Id
	for i := 0; i < 1000000; i++ {
		y = gen.Next()
		if y <= x {
			t.Errorf("new one(%d) is less or equal to previos one(%d)", x, y)
		}
		x = y
	}
}

func TestGenRace(t *testing.T) {
	const times int = 1000000
	const parallel = 4
	const timesPer = times / parallel

	gen := NewGen(0)

	res := make([]map[int64]int, parallel, parallel)
	var wg sync.WaitGroup
	for i := 0; i < parallel; i++ {
		index := i
		wg.Add(1)
		go func(index int) {
			defer wg.Done()
			res[index] = generate(gen, timesPer)
		}(index)
	}
	wg.Wait()

	totalRes := make(map[int64]int)
	for i := 0; i < parallel; i++ {
		container.MergeAddMap(totalRes, res[i])
	}
	for k, v := range totalRes {
		if v != 1 {
			t.Fatalf("duplicate id %d", k)
		}
	}
}

func BenchmarkDefault(b *testing.B) {
	gen := NewGen(1)

	b.ResetTimer()

	for n := 0; n < b.N; n++ {
		_ = gen.Next()
	}
}

func BenchmarkParallel(b *testing.B) {
	gen := NewGen(1)

	b.ResetTimer()

	b.RunParallel(func(pb *testing.PB) {
		for pb.Next() {
			_ = gen.Next()
		}
	})
}

func generate(gen *FGen, times int) map[int64]int {
	res := make(map[int64]int)

	for i := 0; i < times; i++ {
		v := gen.Next()
		res[int64(v)] += 1
	}

	return res
}
