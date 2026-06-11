package csvdec

import (
	"fmt"
	"fs1/common/timeop"
	"reflect"
	"strconv"
	"strings"
)

type fDecodeFunc func(s string, v reflect.Value) error

var gCSVUnmarshaler = reflect.TypeOf((*IUnmarshaler)(nil)).Elem()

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

func hasArrayAffix(s string) bool {
	if strings.HasPrefix(s, "[") && strings.HasSuffix(s, "]") {
		return true
	}
	if strings.HasPrefix(s, "(") && strings.HasSuffix(s, ")") {
		return true
	}
	return false
}

func decodeString(s string, v reflect.Value) error {
	v.SetString(s)
	return nil
}

func decodeIntN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		if len(s) > 0 {
			n, err := strconv.ParseInt(s, 10, bits)
			if err != nil {
				return &FUnmarshalTypeError{Value: s, Type: v.Type()}
			}
			v.SetInt(n)
		} else {
			v.SetInt(0)
		}
		return nil
	}
}

func decodeUintN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		if len(s) > 0 {
			n, err := strconv.ParseUint(s, 10, bits)
			if err != nil {
				return &FUnmarshalTypeError{Value: s, Type: v.Type()}
			}
			v.SetUint(n)
		} else {
			v.SetUint(0)
		}
		return nil
	}
}

func decodeFloatN(bits int) fDecodeFunc {
	return func(s string, v reflect.Value) error {
		if len(s) > 0 {
			n, err := strconv.ParseFloat(s, bits)
			if err != nil {
				return &FUnmarshalTypeError{Value: s, Type: v.Type()}
			}
			v.SetFloat(n)
		} else {
			v.SetFloat(0.0)
		}
		return nil
	}
}

func decodeBool(s string, v reflect.Value) error {
	if len(s) > 0 {
		b, err := strconv.ParseBool(s)
		if err != nil {
			return &FUnmarshalTypeError{Value: s, Type: v.Type()}
		}
		v.SetBool(b)
	} else {
		v.SetBool(false)
	}
	return nil
}

func deocdePtrFieldUnmarshaler(s string, v reflect.Value) error {
	return deocdeFieldUnmarshaler(s, v.Addr())
}

func deocdeFieldUnmarshaler(s string, v reflect.Value) error {
	return v.Interface().(IUnmarshaler).Set(s)
}

func decodePtr(typ reflect.Type) (fDecodeFunc, error) {
	next, err := decodeFn(typ.Elem())
	if err != nil {
		return nil, err
	}

	return func(s string, v reflect.Value) error {
		if v.IsNil() {
			v.Set(reflect.New(v.Type().Elem()))
		}
		return next(s, v.Elem())
	}, nil
}

func decodeVector3(s string, v reflect.Value) error {
	if !hasArrayAffix(s) {
		return &FUnmarshalTypeError{Value: s, Type: v.Type()}
	}

	s = strings.Replace(s[1:len(s)-1], " ", " ", -1)
	s = strings.ToUpper(s)

	var x, y, z float64

	n, err := fmt.Sscanf(s, "x=%f,y=%f,z=%f", &x, &y, &z)
	if n != 3 || err != nil {
		return &FUnmarshalTypeError{Value: s, Type: v.Type()}
	}

	v.Field(0).SetFloat(x)
	v.Field(1).SetFloat(y)
	v.Field(2).SetFloat(z)

	return nil
}

func decodeVector2(s string, v reflect.Value) error {
	if !hasArrayAffix(s) {
		return &FUnmarshalTypeError{Value: s, Type: v.Type()}
	}

	s = strings.Replace(s[1:len(s)-1], " ", " ", -1)
	s = strings.ToUpper(s)

	var x, y float64

	n, err := fmt.Sscanf(s, "x=%f,y=%f", &x, &y)
	if n != 2 || err != nil {
		return &FUnmarshalTypeError{Value: s, Type: v.Type()}
	}

	v.Field(0).SetFloat(x)
	v.Field(1).SetFloat(y)

	return nil
}

func decodeTime(s string, v reflect.Value) error {
	if len(s) == 0 {
		return nil
	}

	t, err := timeop.ParseUnityStr(s)
	if err != nil {
		return &FUnmarshalTypeError{Value: s, Type: v.Type()}
	}

	v.Set(reflect.ValueOf(t))
	return nil
}

func decodeSlice(typ reflect.Type) (fDecodeFunc, error) {
	next, err := decodeFn(typ.Elem())
	if err != nil {
		return nil, err
	}

	return func(s string, v reflect.Value) error {
		if len(s) == 0 {
			return nil
		}

		if !hasArrayAffix(s) {
			return &FUnmarshalTypeError{Value: s, Type: v.Type()}
		}
		stripped := s[1 : len(s)-1]
		if len(stripped) == 0 {
			return nil
		}
		strElems := strings.Split(stripped, ",")
		for _, sElem := range strElems {
			elemType := v.Type().Elem()
			// enum 타입은 IUnmarshaler를 구현하고 있으므로, 이를 통해 enum 타입 여부를 확인한다
			if elemType.Kind() == reflect.String || reflect.PointerTo(elemType).Implements(gCSVUnmarshaler) {
				sElem = strings.ReplaceAll(sElem, `""`, `"`)
				sElem = strings.Trim(sElem, `"`)
			}

			item := reflect.New(elemType).Elem()
			if err := next(strings.Trim(sElem, " "), item); err != nil {
				return err
			}
			v.Set(reflect.Append(v, item))
		}
		return nil
	}, nil
}

func decodeFn(typ reflect.Type) (fDecodeFunc, error) {
	if reflect.PtrTo(typ).Implements(gCSVUnmarshaler) {
		return deocdePtrFieldUnmarshaler, nil
	}

	switch typ.Kind() {
	case reflect.Ptr:
		return decodePtr(typ)
	case reflect.Slice:
		return decodeSlice(typ)
	case reflect.String:
		return decodeString, nil
	case reflect.Int, reflect.Int8, reflect.Int16, reflect.Int32, reflect.Int64:
		return gIntDecoders[typ.Bits()], nil
	case reflect.Uint, reflect.Uint8, reflect.Uint16, reflect.Uint32, reflect.Uint64:
		return gUintDecoders[typ.Bits()], nil
	case reflect.Float32:
		return gDecodeFloat32, nil
	case reflect.Float64:
		return gDecodeFloat64, nil
	case reflect.Bool:
		return decodeBool, nil
	case reflect.Struct:
		if typ.Name() == "FVector" {
			return decodeVector3, nil
		} else if typ.Name() == "FVector2D" {
			return decodeVector2, nil
		} else if typ.Name() == "Time" {
			return decodeTime, nil
		}
	}

	return nil, &FUnmarshalTypeError{Type: typ}
}
