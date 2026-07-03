package schema

import (
	"fmt"
	"fs1/codegen/schema/util"
	"fs1/common/config"
	"fs1/common/xlsx"
	"fs1/common/zapper"
	"sort"

	"reflect"
	"strings"

	"github.com/iancoleman/strcase"
)

const (
	exportModeAll    string = "all"
	exportModeClient string = "client"
	exportModeServer string = "server"
)

type ECmsFieldType int32

const (
	CmsFieldNormal ECmsFieldType = iota
	CmsFieldId
	CmsFieldRef
)

type FEnumSchema struct {
	Name          string
	Elems         []string
	UseScriptName bool `yaml:"use_script_name"`
	GenInvalid    bool `yaml:"gen_invalid"`
	ServerOnly    bool `yaml:"server_only"`
}

type FCmsFieldSchema struct {
	CmsFieldType    ECmsFieldType
	Name            string
	Type            string
	Nullable        bool
	CodeOnly        bool `yaml:"code_only"`
	GolangType      string
	CSharpType      string
	RefEnum         *FEnumSchema
	extra           []string
	isRefTarget     bool
	isBackRef       bool
	isBackRefTarget bool
	backRefIdName   string
}

type FCmsStructSchema struct {
	name             string
	Export           string
	File             string
	Dynamic          bool
	Skip             bool
	Fields           []FCmsFieldSchema
	idField          *FCmsFieldSchema
	hasFK            bool
	hasValForFK      bool
	hasFR            bool
	hasRefTarget     bool
	hasBackRefTarget bool
	hasEnum          bool
}

type FConstElem struct {
	Name  string
	Value string
}

type FConstSchema struct {
	Name                string
	Type                string
	CSharpType          string
	CSharpLiteralSuffix string
	File                string
	Elems               []FConstElem
	isCms               bool
}

type FIdSchema struct {
	Name       string
	Type       string
	CSharpType string
	Arithmetic bool // only for C# (Unity) — gates operator +/- overloads in cmspro/id_gen_cs.tmpl
}

type fPreBackRef struct {
	srcFieldName string // pointer is dangerous because of appending field after creating this
	srcStruct    *FCmsStructSchema
}

type FAllSchema struct {
	enums          map[string]*FEnumSchema
	CmsStructs     map[string]*FCmsStructSchema
	EnumList       []FEnumSchema
	ConstList      []FConstSchema
	IdList         []FIdSchema
	preBackRefList []*fPreBackRef
}

type ESchemaUsage int

const (
	UsageCodegen ESchemaUsage = 1
	UsageExport  ESchemaUsage = 2
)

type fConstDecoder struct {
	ptr    reflect.Value
	parser fDecodeFunc
}

var gAllSchema = FAllSchema{
	map[string]*FEnumSchema{},
	map[string]*FCmsStructSchema{},
	[]FEnumSchema{},
	[]FConstSchema{},
	[]FIdSchema{},
	[]*fPreBackRef{},
}

func Init(path string, usage ESchemaUsage) error {
	util.Init(path)

	if usage == UsageCodegen {
		if err := loadConsts(); err != nil {
			return err
		}
		if err := loadIds(); err != nil {
			return err
		}
	}

	if err := loadEnum(); err != nil {
		return err
	}

	return loadCmsType()
}

func GetAll() *FAllSchema {
	return &gAllSchema
}

func GetSchemaForClient() *FAllSchema {
	schema := gAllSchema
	schema.CmsStructs = map[string]*FCmsStructSchema{}

	for key, value := range gAllSchema.CmsStructs {
		if value.IsClientExportMode() {
			schema.CmsStructs[key] = value
		}
	}

	return &schema
}

func GetSchemaForServer() *FAllSchema {
	schema := gAllSchema
	schema.CmsStructs = map[string]*FCmsStructSchema{}

	for key, value := range gAllSchema.CmsStructs {
		if value.IsServerExportMode() {
			schema.CmsStructs[key] = value
		}
	}

	return &schema
}

func loadConsts() error {
	consts := make([]FConstSchema, 0)
	if err := util.LoadYaml("const", &consts); err != nil {
		return err
	}

	cmsConfig := config.Sub("cms")
	fileDic, err := xlsx.Init(cmsConfig.GetString("sourcePath"))
	if err != nil {
		return fmt.Errorf("cannot initialize xlsx: %w", err)
	}

	defer xlsx.Close(fileDic)

	for i := range consts {
		var err error
		sheetName := strcase.ToCamel(consts[i].Name)
		fileName := sheetName
		if len(consts[i].File) > 0 {
			fileName = strcase.ToCamel(consts[i].File)
		}

		zapper.Info("Exporting const", "Name", sheetName)

		goType := consts[i].Type // this is golang
		typePart := strings.Split(goType, ".")

		dec := fConstDecoder{}
		constType := goType
		if typePart[0] == "cms" {
			constType = "int32"
		}

		var zeroVal interface{}
		dec.parser, zeroVal, err = makeDecodeFunc(constType)
		dec.ptr = reflect.New(reflect.TypeOf(zeroVal))

		if err != nil {
			return fmt.Errorf("file %s(sheet %s): %w", fileName, sheetName, err)
		}

		// expand here you want support more types
		consts[i].CSharpType = goType // 기본값

		if util.IsFloat32(goType) {
			consts[i].CSharpType = "float"
			consts[i].CSharpLiteralSuffix = "f"
		} else if util.IsFloat64(goType) {
			consts[i].CSharpType = "double"
		} else if util.IsInt32(goType) {
			consts[i].CSharpType = "int"
		} else if util.IsInt64(goType) {
			consts[i].CSharpType = "long"
			consts[i].CSharpLiteralSuffix = "L"
		} else if util.IsUint32(goType) {
			consts[i].CSharpType = "uint"
		} else if util.IsUint64(goType) {
			consts[i].CSharpType = "ulong"
			consts[i].CSharpLiteralSuffix = "UL"
		} else if util.IsInt8(goType) || util.IsInt16(goType) {
			consts[i].CSharpType = "short"
		} else if util.IsUint8(goType) || util.IsUint16(goType) {
			consts[i].CSharpType = "ushort"
		} else if util.IsString(goType) {
			consts[i].CSharpType = "string"
		} else if util.IsBool(goType) {
			consts[i].CSharpType = "bool"
		} else if len(typePart) == 2 && typePart[0] == "cms" {
			// process cms key type
			modifiedType := "F" + strcase.ToCamel(typePart[1])
			consts[i].Type = modifiedType
			consts[i].isCms = true
			// C#에서는 해당 CMS 타입 사용
			consts[i].CSharpType = strcase.ToCamel(typePart[1])
		}

		fileEntry, ok := fileDic[fileName]
		if !ok {
			// Skip const loading if Excel file is missing (for testing)
			zapper.Warn("Skipping const", "Name", consts[i].Name, "Reason", "Excel file not found", "File", fileName)
			continue
		}

		if err = exportConstElems(sheetName, fileEntry, &dec, &consts[i]); err != nil {
			return fmt.Errorf("file %s(sheet %s): %w", fileName, sheetName, err)
		}

		zapper.Debug("Const done", "Name", consts[i].Name)
	}

	gAllSchema.ConstList = consts

	return nil
}

func loadIds() error {
	ids := make([]FIdSchema, 0)
	if err := util.LoadYaml("id", &ids); err != nil {
		return err
	}

	for i := range ids {
		goType := ids[i].Type
		if util.IsInteger(goType) {
			// Map C# type for ID schemas
			if util.IsInt32(goType) {
				ids[i].CSharpType = "int"
			} else if util.IsInt64(goType) {
				ids[i].CSharpType = "long"
			} else if util.IsUint32(goType) {
				ids[i].CSharpType = "uint"
			} else if util.IsUint64(goType) {
				ids[i].CSharpType = "ulong"
			} else if util.IsInt8(goType) || util.IsInt16(goType) {
				ids[i].CSharpType = "short"
			} else if util.IsUint8(goType) || util.IsUint16(goType) {
				ids[i].CSharpType = "ushort"
			} else {
				ids[i].CSharpType = goType
			}
		} else {
			return fmt.Errorf("type of id should be number(integer): %s %s", ids[i].Name, goType)
		}
	}

	gAllSchema.IdList = ids

	zapper.Debug("Loading Id done", "Length", len(gAllSchema.IdList))

	return nil
}

func loadCmsType() error {
	if err := util.LoadYaml("cms_type", &gAllSchema.CmsStructs); err != nil {
		return err
	}

	sortedStructSchemas := make([]*FCmsStructSchema, 0, len(gAllSchema.CmsStructs))
	for structName, structSchema := range gAllSchema.CmsStructs {
		structSchema.name = structName
		sortedStructSchemas = append(sortedStructSchemas, structSchema)
	}
	sort.Slice(sortedStructSchemas, func(i, j int) bool {
		return sortedStructSchemas[i].name < sortedStructSchemas[j].name
	})

	if err := preProcessStructs(sortedStructSchemas); err != nil {
		return err
	}

	if err := processBackRefs(gAllSchema.preBackRefList, gAllSchema.CmsStructs); err != nil {
		return err
	}

	if err := postProcessStructs(sortedStructSchemas); err != nil {
		return err
	}

	return nil
}

func loadEnum() error {
	enumSchemas := make([]FEnumSchema, 0)
	if err := util.LoadYaml("enum", &enumSchemas); err != nil {
		return err
	}

	for i := range enumSchemas {
		e := &enumSchemas[i]

		if e.GenInvalid {
			if len(e.Elems) > 255 {
				return fmt.Errorf("enum %s: exceeds 255 elements", e.Name)
			}
		} else {
			if len(e.Elems) > 256 {
				return fmt.Errorf("enum %s: exceeds 256 elements", e.Name)
			}
		}

		gAllSchema.enums[e.Name] = e
	}

	gAllSchema.EnumList = enumSchemas

	return nil
}

func preProcessStructs(CmsStructs []*FCmsStructSchema) error {
	for _, structSchema := range CmsStructs {
		zapper.Debug("Pre-processing", "Name", structSchema.name)
		if err := preProcessFields(structSchema); err != nil {
			return fmt.Errorf("struct %s: %w", structSchema.name, err)
		}
	}
	return nil
}

func preProcessFields(structSchema *FCmsStructSchema) error {
	structName := structSchema.name

	if structSchema.File == "" {
		structSchema.File = structName
	}

	for i := 0; i < len(structSchema.Fields); i++ {
		field := &structSchema.Fields[i]
		typePart := strings.Split(field.Type, ".")
		if typePart[0] == "id" {
			if len(typePart) != 2 {
				return fmt.Errorf("id should have two parts")
			}
			if structSchema.idField == nil {
				field.CmsFieldType = CmsFieldId
				structSchema.idField = field
				field.extra = typePart[1:]
			} else {
				return fmt.Errorf("duplicate id")
			}
		} else if typePart[0] == "ref" {
			field.CmsFieldType = CmsFieldRef
			field.extra = typePart[1:]
		} else if typePart[0] == "backref" {
			if len(typePart) != 2 {
				return fmt.Errorf("backref should have two parts")
			}
			field.CmsFieldType = CmsFieldRef
			field.extra = append(field.extra, "id", typePart[1])
			preBackRef := &fPreBackRef{
				srcFieldName: field.Name,
				srcStruct:    structSchema,
			}
			gAllSchema.preBackRefList = append(gAllSchema.preBackRefList, preBackRef)
		} else {
			field.CmsFieldType = CmsFieldNormal
			if len(typePart) > 1 {
				field.Type = typePart[0]
				field.extra = typePart[1:]
			}
		}
	}

	if structSchema.idField == nil {
		return fmt.Errorf("id not found")
	}
	return nil
}

func processBackRefs(backRefList []*fPreBackRef, cmsStructs map[string]*FCmsStructSchema) error {
	for _, elem := range backRefList {
		srcName := elem.srcStruct.name
		srcField := elem.srcStruct.findField(elem.srcFieldName)
		if srcField == nil {
			return fmt.Errorf("unexpected no srcField %s in %s", elem.srcFieldName, srcName)
		}
		dstName := srcField.extra[1]
		dstStruct, ok := cmsStructs[dstName]
		if !ok {
			return fmt.Errorf("no target struct %s defined in the backref %s in %s",
				dstName, srcField.Name, srcName)
		}

		// src
		srcField.isBackRef = true

		// dst
		dstField := FCmsFieldSchema{
			Name:            fmt.Sprintf("%s_%s", srcName, elem.srcStruct.GetIdName()),
			Type:            fmt.Sprintf("ref.id.%s.array", srcName),
			CmsFieldType:    CmsFieldRef,
			extra:           []string{"id", srcName, "array"},
			CodeOnly:        true,
			isBackRefTarget: true,
			backRefIdName:   elem.srcStruct.GetIdName(),
		}
		dstStruct.hasBackRefTarget = true
		dstStruct.appendField(&dstField)

		zapper.Debug("Added backref", "SrcStruct", srcName, "DstStruct", dstName,
			"DstFieldName", dstField.Name, "DstFieldType", dstField.Type)
	}
	return nil
}

func postProcessStructs(CmsStructs []*FCmsStructSchema) error {
	for _, structSchema := range CmsStructs {
		zapper.Debug("Post-processing", "Name", structSchema.name)
		if err := postProcessFileds(structSchema); err != nil {
			return fmt.Errorf("struct %s: %w", structSchema.name, err)
		}
	}

	return nil
}

func postProcessFileds(structSchema *FCmsStructSchema) error {
	structName := structSchema.name

	for i := 0; i < len(structSchema.Fields); i++ {
		field := &structSchema.Fields[i]
		switch field.CmsFieldType {
		case CmsFieldNormal:
			field.GolangType = field.Type
			field.CSharpType = field.Type
			if util.IsPrimitiveType(field.Type) {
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
		case CmsFieldId:
			field.GolangType = golangIdType(structName, field.Name)
			// Map C# type for ID fields
			if util.IsInt32(field.extra[0]) {
				field.CSharpType = "int"
			} else if util.IsInt64(field.extra[0]) {
				field.CSharpType = "long"
			} else if util.IsUint32(field.extra[0]) {
				field.CSharpType = "uint"
			} else if util.IsUint64(field.extra[0]) {
				field.CSharpType = "ulong"
			} else {
				field.CSharpType = field.extra[0]
			}
		case CmsFieldRef:
			if len(field.extra) < 2 {
				return fmt.Errorf("invalid ref syntax: %s", field.Name)
			}

			if field.extra[0] == "id" {
				s, ok := gAllSchema.CmsStructs[field.extra[1]]
				if !ok {
					return fmt.Errorf("cannot resolve ref :%s", field.Name)
				}
				field.GolangType = golangIdType(field.extra[1], s.GetIdName())
				// Map C# type for ID references
				idType := s.GetIdType()
				if util.IsInt32(idType) {
					field.CSharpType = "int"
				} else if util.IsInt64(idType) {
					field.CSharpType = "long"
				} else if util.IsUint32(idType) {
					field.CSharpType = "uint"
				} else if util.IsUint64(idType) {
					field.CSharpType = "ulong"
				} else {
					field.CSharpType = idType
				}
				structSchema.hasFK = true
				if !field.CodeOnly {
					structSchema.hasValForFK = true
				}
			} else if field.extra[0] == "enum" {
				e, ok := gAllSchema.enums[field.extra[1]]
				if !ok {
					return fmt.Errorf("cannot resolve ref: %s", field.Name)
				}
				field.RefEnum = e
				enumTypeName := fmt.Sprintf("E%s", strcase.ToCamel(e.Name))
				field.GolangType = enumTypeName
				field.CSharpType = enumTypeName
				structSchema.hasEnum = true
			} else {
				if field.IsSequence() {
					return fmt.Errorf("field ref cannot be array or set: %s", field.Name)
				}
				s, ok := gAllSchema.CmsStructs[field.extra[1]]
				if !ok {
					return fmt.Errorf("cannot resolve ref: %s", field.Name)
				}
				f := s.findField(field.extra[0])
				if f == nil {
					return fmt.Errorf("unknown referenced field: %s", field.Name)
				}
				if !util.IsInteger(f.Type) {
					return fmt.Errorf("referenced type should be integer: %s", field.Name)
				}
				if f.IsSequence() {
					return fmt.Errorf("referenced type cannot be array or set: %s", field.Name)
				}
				field.GolangType = f.Type
				field.CSharpType = f.CSharpType
				structSchema.hasFR = true
				s.hasRefTarget = true
				f.isRefTarget = true
			}
		}
		if field.IsArray() {
			field.GolangType = util.GolangArrayType(field.GolangType)
			field.CSharpType = util.CSharpArrayType(field.CSharpType)
		} else if field.IsSet() {
			field.GolangType = util.GolangSetType(field.GolangType)
			field.CSharpType = util.CSharpSetType(field.CSharpType)
		}
	}

	return nil
}

func exportConstElems(sheetName string, fileEntry *xlsx.FEntry, dec *fConstDecoder, constSchema *FConstSchema) error {
	csv, err := xlsx.GetSheetCSV(sheetName, fileEntry)
	if err != nil {
		return err
	}

	if err := validateConstHeader(csv.Header, []string{"Name", "Value"}); err != nil {
		return err
	}

	isFLoat32 := util.IsFloat32(constSchema.Type)

	for _, row := range csv.Cells {
		elem := FConstElem{}
		elem.Name = fmt.Sprintf("%v", row[0])
		srcVal := quoteConstValue(row[1], constSchema)
		if err := dec.parser(srcVal, dec.ptr.Elem()); err != nil {
			return err
		}
		elem.Value = fmt.Sprintf("%v", dec.ptr.Elem())
		if isFLoat32 {
			elem.Value = util.AddFloatDecimalPoint(elem.Value)
		}

		constSchema.Elems = append(constSchema.Elems, elem)
	}

	return nil
}

func quoteConstValue(value interface{}, constSchema *FConstSchema) string {
	switch val := value.(type) {
	case float32:
		fval := float32(val)
		if constSchema.Type == "int32" {
			return fmt.Sprintf("%v", int32(fval))
		} else {
			return fmt.Sprintf("%v", int64(fval))
		}
	case float64:
		fval := float64(val)
		if constSchema.Type == "int32" {
			return fmt.Sprintf("%v", int32(fval))
		} else {
			return fmt.Sprintf("%v", int64(fval))
		}
	default:
		return fmt.Sprintf("%v", val)
	}
}

func validateConstHeader(cols []string, expectName []string) error {
	if len(cols) < len(expectName) {
		return fmt.Errorf("number of header columns should be >= %d", len(expectName))
	}

	for i := range expectName {
		col := cols[i]
		if col != expectName[i] {
			return fmt.Errorf("1st header should be %s", expectName[i])
		}
	}

	return nil
}

func golangIdType(tableName string, idName string) string {
	return strcase.ToCamel(fmt.Sprintf("f_%s_%s", tableName, idName))
}

func (this *FConstSchema) IsCms() bool {
	return this.isCms
}

func (this *FCmsFieldSchema) IsFK() bool {
	if this.CmsFieldType != CmsFieldRef {
		return false
	}
	return this.extra[0] == "id"
}

func (this *FCmsFieldSchema) IsFR() bool {
	if this.CmsFieldType != CmsFieldRef {
		return false
	}
	return this.extra[0] != "id" && this.extra[0] != "enum"
}

func (this *FCmsFieldSchema) IsRefTarget() bool {
	return this.isRefTarget
}

func (this *FCmsFieldSchema) IsBackRef() bool {
	return this.isBackRef
}

func (this *FCmsFieldSchema) IsBackRefTarget() bool {
	return this.isBackRefTarget
}

func (this *FCmsFieldSchema) IsNullable() bool {
	return this.Nullable
}

func (this *FCmsFieldSchema) IsEnum() bool {
	return this.RefEnum != nil
}

func (this *FCmsFieldSchema) IsString() bool {
	return util.IsText(this.Type) || util.IsName(this.Type) || util.IsString(this.Type)
}

func (this *FCmsFieldSchema) IsText() bool {
	return util.IsText(this.Type)
}

func (this *FCmsFieldSchema) IsLocalizableText() bool {
	return util.IsText(this.Type) && !this.IsArray()
}

func (this *FCmsFieldSchema) IsLocalizableTextArray() bool {
	return util.IsText(this.Type) && this.IsArray()
}

func (this *FCmsFieldSchema) IsArray() bool {
	if this.CmsFieldType == CmsFieldId {
		return false
	}

	if len(this.extra) == 0 {
		return false
	}

	return this.extra[len(this.extra)-1] == "array"
}

func (this *FCmsFieldSchema) IsSet() bool {
	if this.CmsFieldType == CmsFieldId {
		return false
	}

	if len(this.extra) == 0 {
		return false
	}

	return this.extra[len(this.extra)-1] == "set"
}

func (this *FCmsFieldSchema) IsSequence() bool {
	return this.IsArray() || this.IsSet()
}

func (this *FCmsFieldSchema) GetFKName() string {
	if this.CmsFieldType != CmsFieldRef {
		return ""
	}
	return this.extra[1]
}

func (this *FCmsFieldSchema) GetFRName() string {
	if this.CmsFieldType != CmsFieldRef {
		return ""
	}
	return this.extra[1]
}

func (this *FCmsFieldSchema) GetFRFieldName() string {
	if this.CmsFieldType != CmsFieldRef {
		return ""
	}
	return this.extra[0]
}

func (this *FCmsFieldSchema) GetBackRefIdName() string {
	return this.backRefIdName
}

func (this *FCmsStructSchema) GetName() string {
	return this.name
}

func (this *FCmsStructSchema) GetIdName() string {

	return this.idField.Name
}

func (this *FCmsStructSchema) GetIdType() string {
	return this.idField.extra[0]
}

func (this *FCmsStructSchema) GetCSharpIdType() string {
	return this.idField.CSharpType
}

func (this *FCmsStructSchema) GetIdSchema() *FCmsFieldSchema {
	return this.idField
}

func (this *FCmsStructSchema) HasFK() bool {
	return this.hasFK
}

func (this *FCmsStructSchema) HasValForFK() bool {
	return this.hasValForFK
}

func (this *FCmsStructSchema) HasFR() bool {
	return this.hasFR
}

func (this *FCmsStructSchema) HasRefTarget() bool {
	return this.hasRefTarget
}

func (this *FCmsStructSchema) HasBackRefTarget() bool {
	return this.hasBackRefTarget
}

func (this *FCmsStructSchema) HasEnum() bool {
	return this.hasEnum
}

func (this *FCmsStructSchema) IsServerExportMode() bool {
	return this.Export == exportModeAll || this.Export == exportModeServer
}

func (this *FCmsStructSchema) IsClientExportMode() bool {
	return this.Export == exportModeAll || this.Export == exportModeClient
}

func (this *FCmsStructSchema) FindField(name string) *FCmsFieldSchema {
	for i := range this.Fields {
		if strings.EqualFold(name, strcase.ToCamel(this.Fields[i].Name)) {
			return &this.Fields[i]
		}
	}
	return nil
}

func (this *FCmsStructSchema) appendField(field *FCmsFieldSchema) {
	this.Fields = append(this.Fields, *field)
	for i := range this.Fields {
		p := &this.Fields[i]
		if p.CmsFieldType == CmsFieldId {
			this.idField = p
			break
		}
	}
}

// by name defined in yml
func (this *FCmsStructSchema) findField(name string) *FCmsFieldSchema {
	for i := range this.Fields {
		if name == this.Fields[i].Name {
			return &this.Fields[i]
		}
	}
	return nil
}
