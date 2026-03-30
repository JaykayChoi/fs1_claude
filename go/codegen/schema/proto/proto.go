package proto

import (
	"fmt"
	"fs1/codegen/schema/util"
	"fs1/common/config"
	"fs1/common/zapper"
	"os"
	"path"
	"path/filepath"
	"reflect"
	"strings"

	"github.com/iancoleman/strcase"
)

type EFieldKind int32

const (
	FieldPrimitive EFieldKind = iota
	FieldArray
	FieldSet
	FieldTable
	FieldEnum
	FieldCms
	FieldError
)

type FAllSchema struct {
	Protocols map[string]*FProtoSchema
	Error     *FErrorSchema
}

func (this FAllSchema) GetNamespace() string {
	return "FS1.Network.Errors"
}

type FProtoSchema struct {
	Version         int64            `yaml:"version"`
	IncludeFiles    []string         `yaml:"includeFiles"`
	ProtocolStructs []*FStructSchema `yaml:"protocols"`
	GenTypeEnum     bool             `yaml:"genTypeEnum"`
	FileName        string
	UseCms          bool
	UseErr          bool
}

func (this *FProtoSchema) CapitalizeFileName() string {
	if len(this.FileName) == 0 {
		return this.FileName
	}
	return strings.ToUpper(string(this.FileName[0])) + this.FileName[1:]
}

func (this FProtoSchema) GetNamespace() string {
	if this.FileName == "co" {
		return "FS1.Network"
	}
	return "FS1.Network." + strcase.ToCamel(this.FileName)
}

type FStructSchema struct {
	Name       string         `yaml:"name"`
	Fields     []FFieldSchema `yaml:"fields"`
	GolangName string
	FieldCount int
	Key        bool
}

func (this *FStructSchema) CamelName() string {
	return strcase.ToCamel(this.Name)
}

type FFieldSchema struct {
	Kind       EFieldKind
	Name       string
	Type       string
	GolangTag  string `yaml:"go_tag"`
	GolangType string
	CSharpType string
	SubType    string
}

type FErrorSchema struct {
	Handles []string              `yaml:"handles"`
	Errors  []*FErrorStructSchema `yaml:"errors"`
}

type FErrorStructSchema struct {
	Name   string `yaml:"name"`
	Handle string `yaml:"handle"`
}

var GAll = FAllSchema{
	map[string]*FProtoSchema{},
	&FErrorSchema{},
}

var gProtoSchema *FProtoSchema

func Init() error {
	if err := loadProtocol(); err != nil {
		return err
	}

	return nil
}

func ToArrayValueType(s string) string {
	s = strings.TrimLeft(s, "[")
	s = strings.TrimLeft(s, "]")
	s = strings.Trim(s, "*")
	s = strings.Replace(s, "TArray", "", 1)
	s = strings.TrimLeft(s, "<")
	s = strings.TrimRight(s, ">")
	return s
}

func IsFirstElement(i int, e interface{}) bool {
	return i == 0
}

func IsLastElement(i int, e interface{}) bool {
	return i == reflect.ValueOf(e).Len()-1
}

func (this *FProtoSchema) hasInclude(file string) bool {
	if strings.EqualFold(file, this.FileName) {
		return true
	}

	for _, v := range this.IncludeFiles {
		if strings.EqualFold(v, file) {
			return true
		}
	}
	return false
}

func (this *FStructSchema) IsKey() bool {
	return this.Key
}

func (this *FFieldSchema) IsBool() bool {
	return util.IsBool(this.Type)
}

func (this *FFieldSchema) IsUint8() bool {
	return util.IsUint8(this.Type)
}

func (this *FFieldSchema) IsUint16() bool {
	return util.IsUint16(this.Type)
}

func (this *FFieldSchema) IsUint32() bool {
	return util.IsUint32(this.Type)
}

func (this *FFieldSchema) IsUint64() bool {
	return util.IsUint64(this.Type)
}

func (this *FFieldSchema) IsInt8() bool {
	return util.IsInt8(this.Type)
}

func (this *FFieldSchema) IsInt16() bool {
	return util.IsInt16(this.Type)
}

func (this *FFieldSchema) IsInt32() bool {
	return util.IsInt32(this.Type)
}

func (this *FFieldSchema) IsInt64() bool {
	return util.IsInt64(this.Type)
}

func (this *FFieldSchema) IsFloat32() bool {
	return util.IsFloat32(this.Type)
}

func (this *FFieldSchema) IsFloat64() bool {
	return util.IsFloat64(this.Type)
}

func (this *FFieldSchema) IsPrimitive() bool {
	return util.IsUint8(this.Type) || util.IsUint16(this.Type) || util.IsUint32(this.Type) || util.IsUint64(this.Type) ||
		util.IsInt8(this.Type) || util.IsInt16(this.Type) || util.IsInt32(this.Type) || util.IsInt64(this.Type) ||
		util.IsFloat32(this.Type) || util.IsFloat64(this.Type) || util.IsBool(this.Type)
}

func (this *FFieldSchema) IsString() bool {
	return util.IsString(this.Type)
}

func (this *FFieldSchema) IsArray() bool {
	return this.Kind == FieldArray
}

func (this *FFieldSchema) IsSet() bool {
	return this.Kind == FieldSet
}

func (this *FFieldSchema) IsTable() bool {
	return this.Kind == FieldTable
}

func (this *FFieldSchema) IsEnum() bool {
	return this.Kind == FieldEnum
}

func (this *FFieldSchema) IsCms() bool {
	return this.Kind == FieldCms
}

func (this *FFieldSchema) IsError() bool {
	return this.Kind == FieldError
}

func (this *FFieldSchema) IsArrayValueEnumType() bool {
	return this.IsArray() && this.Type == "enum"
}

func (this *FFieldSchema) IsArrayValueCmsType() bool {
	return this.IsArray() && this.Type == "cms"
}

func loadProtocol() error {
	protocolConfig := config.Sub("protocol")
	descPath := protocolConfig.GetString("descPath")
	util.Init(descPath)

	var files []string

	err := filepath.Walk(descPath, func(filePath string, info os.FileInfo, err error) error {
		if err != nil {
			return err
		}

		file := info.Name()

		if filepath.Ext(file) == ".yml" {
			files = append(files, strings.TrimSuffix(file, path.Ext(file)))
		}

		return nil
	})

	if err != nil {
		return err
	}

	for _, file := range files {
		if file == "error" {
			if err := loadProtocolError(); err != nil {
				return err
			}
			continue
		}

		gProtoSchema = &FProtoSchema{
			Version:         0,
			ProtocolStructs: []*FStructSchema{},
			IncludeFiles:    make([]string, 0),
			FileName:        file,
		}

		if err := util.LoadYaml(file, &gProtoSchema); err != nil {
			return err
		}

		for _, structSchema := range gProtoSchema.ProtocolStructs {
			zapper.Debug("Pre-processing", "Name", structSchema.Name)
			if err := preProcessProtocolFields(structSchema); err != nil {
				return fmt.Errorf("pre-process failed: %s", structSchema.Name)
			}

			// in golang, file name becomes the package name
			structSchema.GolangName = "F" + strcase.ToCamel(structSchema.Name)

			structSchema.FieldCount = len(structSchema.Fields)
		}

		for _, structSchema := range gProtoSchema.ProtocolStructs {
			zapper.Debug("Post-processing", "Name", structSchema.Name)
			if err := postProcessProtocolFields(structSchema); err != nil {
				return fmt.Errorf("post-process failed: %s", structSchema.Name)
			}
		}

		GAll.Protocols[file] = gProtoSchema
	}
	return nil
}

func loadProtocolError() error {
	if err := util.LoadYaml("error", GAll.Error); err != nil {
		return err
	}
	return nil
}

func preProcessProtocolFields(structSchema *FStructSchema) error {
	for i := 0; i < len(structSchema.Fields); i++ {
		field := &structSchema.Fields[i]

		if field.Type == "int" || field.Type == "float" {
			return fmt.Errorf("don`t use int or float")
		}

		typePart := strings.Split(field.Type, ".")

		if (len(typePart)) > 1 {
			var err error
			if typePart[0] == "array" {
				field.Kind = FieldArray
				field.Type, field.SubType, err = anaContainerMultipart(field.Name, typePart[1:])
				if err != nil {
					return err
				}
			} else if typePart[0] == "set" {
				field.Kind = FieldSet
				field.Type, field.SubType, err = anaContainerMultipart(field.Name, typePart[1:])
				if err != nil {
					return err
				}
			} else if typePart[0] == "enum" {
				if len(typePart) != 2 {
					return fmt.Errorf("%s enum should have one more part", field.Name)
				}
				field.Kind = FieldEnum
				field.Type = typePart[1]
				gProtoSchema.UseCms = true
			} else if typePart[0] == "cms" {
				if len(typePart) != 2 {
					return fmt.Errorf("%s cms should have one more part", field.Name)
				}
				field.Kind = FieldCms
				field.Type = typePart[1]
				gProtoSchema.UseCms = true
			} else if gProtoSchema.hasInclude(typePart[0]) {
				if len(typePart) != 2 {
					return fmt.Errorf("%s include should have one more part", field.Name)
				}
				field.Kind = FieldTable
				field.Type = typePart[0]
				field.SubType = typePart[1]
			} else {
				return fmt.Errorf("invalid field format %s: %s", field.Name, field.Type)
			}
		} else {
			if util.IsPrimitiveType(field.Type) {
				field.Kind = FieldPrimitive
			} else if field.Type == "error" {
				field.Kind = FieldError
				gProtoSchema.UseErr = true
			} else {
				return fmt.Errorf("invalid field format %s: %s", field.Name, field.Type)
			}
		}
	}
	return nil
}

func postProcessProtocolFields(structSchema *FStructSchema) error {
	for i := 0; i < len(structSchema.Fields); i++ {
		field := &structSchema.Fields[i]

		if len(field.GolangTag) != 0 {
			field.GolangTag = fmt.Sprintf("`%s`", field.GolangTag)
		}

		if util.IsPrimitiveType(field.Type) {
			field.GolangType = field.Type
			field.CSharpType = field.Type
			if util.IsFloat32(field.Type) {
				field.CSharpType = "float"
			} else if util.IsFloat64(field.Type) {
				field.CSharpType = "double"
			} else if util.IsText(field.Type) {
				field.GolangType = "string"
				field.CSharpType = "string"
			} else if util.IsName(field.Type) {
				field.GolangType = "string"
				field.CSharpType = "string"
			} else if util.IsString(field.Type) {
				field.GolangType = "string"
				field.CSharpType = "string"
			} else if util.IsBool(field.Type) {
				field.CSharpType = "bool"
			} else if util.IsTime(field.Type) {
				field.GolangType = "time.Time"
				field.CSharpType = "DateTime"
			} else if util.IsInt32(field.Type) {
				field.CSharpType = "int"
			} else if util.IsInt64(field.Type) {
				field.CSharpType = "long"
			} else if util.IsUint32(field.Type) {
				field.CSharpType = "uint"
			} else if util.IsUint64(field.Type) {
				field.CSharpType = "ulong"
			} else if util.IsInt8(field.Type) || util.IsInt16(field.Type) {
				field.CSharpType = "short"
			} else if util.IsUint8(field.Type) || util.IsUint16(field.Type) {
				field.CSharpType = "ushort"
			}
		} else if util.IsVector3(field.Type) {
			field.GolangType = "FVector"
			field.CSharpType = "Vector3"
		} else if util.IsVector2(field.Type) {
			field.GolangType = "FVector2D"
			field.CSharpType = "Vector2"
		}

		switch field.Kind {
		case FieldPrimitive:
			// nothing to do
		case FieldArray:
			if util.IsPrimitiveType(field.Type) {
				field.GolangType = util.GolangArrayType(field.GolangType)
				field.CSharpType = util.CSharpArrayType(field.CSharpType)
			} else {
				golang := refTypeToLangTypes(field.Type, field.SubType)
				field.GolangType = util.GolangArrayType(golang)
				csharp := refTypeToCSharpTypes(field.Type, field.SubType)
				field.CSharpType = util.CSharpArrayType(csharp)
			}
		case FieldSet:
			if util.IsPrimitiveType(field.Type) {
				field.GolangType = util.GolangSetType(field.GolangType)
				field.CSharpType = util.CSharpSetType(field.CSharpType)
			} else {
				golang := refTypeToLangTypes(field.Type, field.SubType)
				field.GolangType = util.GolangSetType(golang)
				csharp := refTypeToCSharpTypes(field.Type, field.SubType)
				field.CSharpType = util.CSharpSetType(csharp)
			}
		case FieldTable:
			field.GolangType = refTypeToLangTypes(field.Type, field.SubType)
			field.CSharpType = refTypeToCSharpTypes(field.Type, field.SubType)
		case FieldEnum:
			field.GolangType = refTypeToLangTypes("enum", field.Type)
			field.CSharpType = refTypeToCSharpTypes("enum", field.Type)
		case FieldCms:
			field.GolangType = refTypeToLangTypes("cms", field.Type)
			field.CSharpType = refTypeToCSharpTypes("cms", field.Type)
		case FieldError:
			field.GolangType = refTypeToLangTypes("error", "")
			field.CSharpType = refTypeToCSharpTypes("error", "")
		}
	}
	return nil
}

func anaContainerMultipart(name string, typePart []string) (pri, sub string, err error) {
	typeLen := len(typePart)
	if typeLen == 0 {
		return "", "", fmt.Errorf("%s needs more part", name)
	}

	pri = typePart[0]
	sub = ""
	err = nil

	if typeLen == 1 {
		if pri != "error" && !util.IsPrimitiveType(pri) {
			err = fmt.Errorf("%s has unknown part", name)
		}
		return
	}

	if typeLen > 2 {
		err = fmt.Errorf("%s has too many parts", name)
		return
	}

	// typeLen == 2
	if pri == "enum" || pri == "cms" || gProtoSchema.hasInclude(pri) {
		sub = typePart[1]
	} else {
		err = fmt.Errorf("%s has unknown part", name)
	}

	return
}

func refTypeToLangTypes(pri, sub string) string {
	if pri == "cms" {
		return "cms.F" + strcase.ToCamel(sub)
	} else if pri == "enum" {
		return "cms.E" + strcase.ToCamel(sub)
	} else if pri == "error" {
		// error may not be needed
		return "serr.FProto"
	} else {
		// it is included from other files or self
		if gProtoSchema.FileName == pri {
			return "F" + strcase.ToCamel(sub)
		} else {
			return pri + "." + "F" + strcase.ToCamel(sub)
		}
	}
}

func refTypeToCSharpTypes(pri, sub string) string {
	if pri == "cms" {
		return strcase.ToCamel(sub)
	} else if pri == "enum" {
		return "E" + strcase.ToCamel(sub)
	} else if pri == "error" {
		return "Proto"
	} else {
		return strcase.ToCamel(sub)
	}
}
