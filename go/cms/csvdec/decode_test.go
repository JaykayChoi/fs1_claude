package csvdec

import (
	"reflect"
	"testing"
)

// decodeInto runs the decoder for the concrete kind/bits of dst against s.
func decodeInto(t *testing.T, dst any, s string) error {
	t.Helper()
	v := reflect.ValueOf(dst).Elem()
	fn, err := decodeFn(v.Type())
	if err != nil {
		t.Fatalf("decodeFn(%s): %v", v.Type(), err)
	}
	return fn(s, v)
}

// TestDecodeUint_EmptyCell is the T-07 regression: an empty cell for a uint field
// must set the uint to zero (previously it called SetInt(0) on a Uint reflect
// value, which panics).
func TestDecodeUint_EmptyCell(t *testing.T) {
	var u8 uint8
	var u16 uint16
	var u32 uint32
	var u64 uint64
	for _, c := range []any{&u8, &u16, &u32, &u64} {
		if err := decodeInto(t, c, ""); err != nil {
			t.Fatalf("empty uint cell should be zero, got err: %v", err)
		}
	}
	if u8 != 0 || u16 != 0 || u32 != 0 || u64 != 0 {
		t.Fatalf("expected all zero, got %d %d %d %d", u8, u16, u32, u64)
	}
}

func TestDecodeInt_EmptyCell(t *testing.T) {
	var i32 int32
	if err := decodeInto(t, &i32, ""); err != nil || i32 != 0 {
		t.Fatalf("empty int cell: err=%v val=%d", err, i32)
	}
}

func TestDecodeUint8_Valid(t *testing.T) {
	var u8 uint8
	if err := decodeInto(t, &u8, "255"); err != nil || u8 != 255 {
		t.Fatalf("255 -> uint8: err=%v val=%d", err, u8)
	}
}

func TestDecodeUint8_Overflow(t *testing.T) {
	var u8 uint8
	if err := decodeInto(t, &u8, "256"); err == nil {
		t.Fatalf("256 should overflow uint8 (no truncation), got %d", u8)
	}
}

func TestDecodeUint_Negative(t *testing.T) {
	var u16 uint16
	if err := decodeInto(t, &u16, "-1"); err == nil {
		t.Fatalf("-1 should fail to parse as uint")
	}
}

func TestDecodeFloatBoolEmptyDefaults(t *testing.T) {
	var f float64
	var b bool
	if err := decodeInto(t, &f, ""); err != nil || f != 0 {
		t.Fatalf("empty float: err=%v val=%v", err, f)
	}
	if err := decodeInto(t, &b, ""); err != nil || b != false {
		t.Fatalf("empty bool: err=%v val=%v", err, b)
	}
}

func TestDecodeUintSlice_EmptyElement(t *testing.T) {
	var s []uint16
	// "(,)" style empty wrapped slice decodes to no elements (no panic).
	if err := decodeInto(t, &s, "[]"); err != nil {
		t.Fatalf("empty uint16 slice: %v", err)
	}
}

func TestDecodeNonNumeric(t *testing.T) {
	var u32 uint32
	if err := decodeInto(t, &u32, "abc"); err == nil {
		t.Fatalf("non-numeric should error")
	}
}
