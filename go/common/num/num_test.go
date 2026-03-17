package num_test

import (
	"fs1/common/num"
	"fs1/common/random"
	"math"
	"testing"
)

func TestCountZeroDigit(t *testing.T) {
	var tests = []struct {
		input  int
		wanted int
	}{
		{0, 1},
		{9, 0},
		{20, 1},
		{101, 1},
		{999, 0},
		{9001, 2},
		{30000, 4},
	}

	for _, tt := range tests {
		got := num.CountZeroDigit(tt.input)
		if got != tt.wanted {
			t.Errorf("%v: wanted %v got %v", tt.input, tt.wanted, got)
		}
	}
}

/*
C:\work\runner_unity3\go\common\num>go test -bench=.
goos: windows
goarch: amd64
pkg: fs1/common/num
cpu: AMD Ryzen 7 7800X3D 8-Core Processor
BenchmarkFormatFloat/FormatLargeFloat64-16               7705371               154.4 ns/op
BenchmarkFormatFloat/FormatLargeFloat64Math-16           7025263               173.2 ns/op
PASS
ok      fs1/common/num      2.832s
*/
func BenchmarkFormatFloat(b *testing.B) {
	const count = 100000
	testVals := make([]float64, count)

	for i := 0; i < count; i++ {
		// 1 yotta ~ 1000 quetta
		testVals[i] = random.RangeFloat64(1e24, 1000e30)
	}

	b.Run("FormatLargeFloat64", func(b *testing.B) {
		for i := 0; i < b.N; i++ {
			_ = num.FormatLargeFloat64(testVals[i%count])
		}
	})

	b.Run("FormatLargeFloat64Math", func(b *testing.B) {
		for i := 0; i < b.N; i++ {
			_ = num.FormatLargeFloat64Math(testVals[i%count])
		}
	})
}

// Benchmark for math.Floor
func BenchmarkFloor(b *testing.B) {
	values := make([]float64, b.N)
	for i := 0; i < b.N; i++ {
		values[i] = float64(i) + 0.123
	}

	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		_ = math.Floor(values[i])
	}
}

// Benchmark for math.RoundToEven
func BenchmarkRoundToEven(b *testing.B) {
	values := make([]float64, b.N)
	for i := 0; i < b.N; i++ {
		values[i] = float64(i) + 0.123
	}

	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		_ = math.RoundToEven(values[i])
	}
}
