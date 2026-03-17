package schema

import (
	"fmt"
	"reflect"
	"strconv"
)

type fDecodeFunc func(s string, v reflect.Value) error

var gIntDecoders = map[int]fDecodeFunc{
	8:  decodeIntN(8),
	16: decodeIntN(16),
	32: decodeIntN(32),
	64: decodeIntN(64),
}

var gUintDecoders = map[int]fDecodeFunc{
	8:  decodeUintN(8),
	16: decodeUintN(16),
	32: decodeUintN(32),
	64: decodeUintN(64),
}

var (
	gDecodeFloat32 = decodeFloatN(32)
	gDecodeFloat64 = decodeFloatN(64)
)

func decodeIntN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		n, err := strconv.ParseInt(s, 10, bits)
		if err != nil {
			return fmt.Errorf("cannot parse %s as int", s)
		}
		v.SetInt(n)
		return nil
	}
}

func decodeUintN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		n, err := strconv.ParseUint(s, 10, bits)
		if err != nil {
			return fmt.Errorf("cannot parse %s as uint", s)
		}
		v.SetUint(n)
		return nil
	}
}

func decodeFloatN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		n, err := strconv.ParseFloat(s, bits)
		if err != nil {
			return fmt.Errorf("cannot parse %s as float or double", s)
		}
		v.SetFloat(n)
		return nil
	}
}

func decodeBool(s string, v reflect.Value) error {
	b, err := strconv.ParseBool(s)
	if err != nil {
		return fmt.Errorf("cannot parse %s as bool", s)
	}
	v.SetBool(b)
	return nil
}

func makeDecodeFunc(typ string) (fDecodeFunc, interface{}, error) {
	switch typ {
	case "int8":
		return gIntDecoders[8], int8(0), nil
	case "int16":
		return gIntDecoders[16], int16(0), nil
	case "int32":
		return gIntDecoders[32], int32(0), nil
	case "int64":
		return gIntDecoders[64], int64(0), nil
	case "uint8":
		return gUintDecoders[8], uint8(0), nil
	case "uint16":
		return gUintDecoders[16], uint16(0), nil
	case "uint32":
		return gUintDecoders[32], uint32(0), nil
	case "uint64":
		return gUintDecoders[64], uint64(0), nil
	case "float32":
		fallthrough
	case "float":
		return gDecodeFloat32, float32(0), nil
	case "float64":
		fallthrough
	case "double":
		return gDecodeFloat64, float64(0), nil
	case "bool":
		return decodeBool, false, nil
	}

	return nil, 0, fmt.Errorf("unsupported type by decoder: %s", typ)
}
