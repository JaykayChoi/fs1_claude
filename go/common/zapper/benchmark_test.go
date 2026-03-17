package zapper

import (
	"fmt"
	"strconv"
	"testing"
)

// 벤치마크 테스트를 위한 샘플 int64 값들
var testValues = []int64{
	0,
	1,
	-1,
	123456789,
	-123456789,
	9223372036854775807,  // int64 최대값
	-9223372036854775808, // int64 최소값
}

func BenchmarkFmtSprintf(b *testing.B) {
	for i := 0; i < b.N; i++ {
		for _, val := range testValues {
			_ = fmt.Sprintf("%d", val)
		}
	}
}

func BenchmarkStrconvFormatInt(b *testing.B) {
	for i := 0; i < b.N; i++ {
		for _, val := range testValues {
			_ = strconv.FormatInt(val, 10)
		}
	}
}

func BenchmarkStrconvItoa(b *testing.B) {
	for i := 0; i < b.N; i++ {
		for _, val := range testValues {
			_ = strconv.Itoa(int(val)) // int로 변환 후 Itoa 사용
		}
	}
}

// 단일 값에 대한 벤치마크
func BenchmarkFmtSprintf_Single(b *testing.B) {
	val := int64(123456789)
	for i := 0; i < b.N; i++ {
		_ = fmt.Sprintf("%d", val)
	}
}

func BenchmarkStrconvFormatInt_Single(b *testing.B) {
	val := int64(123456789)
	for i := 0; i < b.N; i++ {
		_ = strconv.FormatInt(val, 10)
	}
}

// 결과가 동일한지 확인하는 테스트
func TestConversionEquality(t *testing.T) {
	for _, val := range testValues {
		sprintf := fmt.Sprintf("%d", val)
		formatInt := strconv.FormatInt(val, 10)
		
		if sprintf != formatInt {
			t.Errorf("Results differ for %d: fmt.Sprintf=%s, strconv.FormatInt=%s", 
				val, sprintf, formatInt)
		}
	}
}
