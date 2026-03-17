package util

import (
	"fmt"
	"fs1/common/file"
	"path"
	"strings"
)

var gSchemaPath string

func Init(schemaPath string) {
	gSchemaPath = schemaPath
}

func LoadYaml(name string, out interface{}) error {
	return file.LoadYaml(path.Join(gSchemaPath, name), out)
}

func GolangArrayType(basicType string) string {
	return "[]" + basicType
}

func GolangSetType(basicType string) string {
	return GolangArrayType(basicType)
}

func CSharpArrayType(basicType string) string {
	return fmt.Sprintf("List<%s>", basicType)
}

func CSharpSetType(basicType string) string {
	return CSharpArrayType(basicType)
}

func IsBool(t string) bool {
	return t == "bool"
}

func IsUint8(t string) bool {
	return t == "uint8"
}

func IsUint16(t string) bool {
	return t == "uint16"
}

func IsUint32(t string) bool {
	return t == "uint32"
}

func IsUint64(t string) bool {
	return t == "uint64"
}

func IsInt8(t string) bool {
	return t == "int8"
}

func IsInt16(t string) bool {
	return t == "int16"
}

func IsInt32(t string) bool {
	return t == "int32"
}

func IsInt64(t string) bool {
	return t == "int64"
}

func IsFloat32(t string) bool {
	return t == "float32"
}

func IsFloat64(t string) bool {
	return t == "float64"
}

func IsText(t string) bool {
	return t == "text"
}

func IsName(t string) bool {
	return t == "name"
}

func IsString(t string) bool {
	return t == "string"
}

func IsTime(t string) bool {
	return t == "time"
}

func IsVector3(t string) bool {
	return t == "vector3"
}

func IsVector2(t string) bool {
	return t == "vector2"
}

func IsInteger(t string) bool {
	return IsUint8(t) || IsUint16(t) || IsUint32(t) || IsUint64(t) ||
		IsInt8(t) || IsInt16(t) || IsInt32(t) || IsInt64(t)
}

func IsPrimitiveType(t string) bool {
	return IsUint8(t) || IsUint16(t) || IsUint32(t) || IsUint64(t) ||
		IsInt8(t) || IsInt16(t) || IsInt32(t) || IsInt64(t) ||
		IsFloat32(t) || IsFloat64(t) || IsBool(t) ||
		IsText(t) || IsName(t) || IsString(t) || IsTime(t)
}

// Given the string of float value, appeend '.0' if it does not have decimal point
func AddFloatDecimalPoint(value string) string {
	if strings.Contains(value, ".") {
		return value
	}

	return value + ".0"
}
