package internal

import (
	"bytes"
	"fmt"
	"fs1/codegen/schema"
	"fs1/codegen/schema/util"
	"fs1/common/file"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"os"
	"regexp"
	"runtime"
	"strings"
	"time"

	"github.com/iancoleman/strcase"
)

var gDefaultEmptyCmsTimeStr = timeop.FormatCms(timeop.ReasonableEndDate)
var gDefaultEmptyUnityTimeStr = timeop.FormatUnity(timeop.ReasonableEndDate)

type fSchemaForGen struct {
	schema *schema.FCmsFieldSchema
	warned bool
}

var gLineFeed *regexp.Regexp

func Init(filterByFile bool) {
	gLineFeed = regexp.MustCompile(`([^\r])\n`)
	gFilterByFile = filterByFile
}

func copyFolder(filter FExportFilter, title, src, dest string) error {
	if !file.Exists(src) {
		zapper.Info("Skipping copy", "Title", title, "Source", src)
		return nil
	}

	if filter == nil {
		if err := os.RemoveAll(dest); err != nil {
			return fmt.Errorf("Failed to remove %s dest path: %v", title, err)
		}
	}

	zapper.Info("Copying", "Title", title, "Source", src, "Dest", dest)
	return file.CopyDir(src, dest)
}

func genCSVBytes(src *fCsvInfo, sheetName string) []byte {
	rows := src.Cells
	var schema []fSchemaForGen

	header := make([]string, len(src.Header)+1)
	header[0] = "OID"
	for i, v := range src.Header {
		header[i+1] = v
	}
	schema = append(schema, fSchemaForGen{src.schema[0], false})
	for _, s := range src.schema {
		schema = append(schema, fSchemaForGen{s, false})
	}

	buffer := new(bytes.Buffer)

	// write BOM
	buffer.Write([]byte{0xEF, 0xBB, 0xBF})

	writeCSVRow(header, schema, buffer, true)

	for i, row := range rows {
		if len(row) == 0 {
			// never happen
			zapper.Panic("Empty row", "Sheet", sheetName, "Row", i+1)
		}

		oidRow := make([]string, len(row)+1)
		oidRow[0] = row[0]
		for i, v := range row {
			oidRow[i+1] = v
		}
		writeCSVRow(oidRow, schema, buffer, false)
	}

	return buffer.Bytes()
}

func writeCSVRow(row []string, schema []fSchemaForGen, buffer *bytes.Buffer, isHeader bool) {
	for i, cell := range row {
		if i > 0 {
			buffer.Write([]byte{','})
		}

		if isHeader {
			buffer.WriteString(cell)
		} else {
			buffer.WriteString(quoteCsv(cell, &schema[i]))
		}
	}

	if runtime.GOOS == "windows" {
		buffer.Write([]byte{'\r', '\n'})
	} else {
		buffer.Write([]byte{'\n'})
	}
}

func canTreatAsString(schema *schema.FCmsFieldSchema) bool {
	if schema.IsSequence() || schema.Type == "text" || schema.Type == "name" || schema.Type == "string" {
		return true
	}
	return false
}

func warnQuote(msg string, schemaGen *fSchemaForGen) {
	if schemaGen.warned {
		return
	}

	schemaGen.warned = true
	zapper.Warn(msg, "Name", schemaGen.schema.Name, "Type", schemaGen.schema.Type)
}

func quoteEmpty(schemaGen *fSchemaForGen) string {
	schema := schemaGen.schema
	var msg string
	var result string

	if canTreatAsString(schema) {
		msg = fmt.Sprintf("empty cell of type %s (name %s) defaults to \"\"", schema.Type, schema.Name)
		result = ""
	} else if util.IsTime(schema.Type) {
		msg = fmt.Sprintf("empty cell of type %s (name %s) defaults to %s", schema.Type, schema.Name,
			gDefaultEmptyCmsTimeStr)
		result = gDefaultEmptyUnityTimeStr
	} else {
		// empty cell of other types defaults to 0(number zero)
		msg = fmt.Sprintf("empty cell of type %s (name %s) defaults to 0", schema.Type, schema.Name)
		if schema.IsEnum() {
			result = strcase.ToCamel(schema.RefEnum.Elems[0])
		} else {
			result = "0"
		}
	}

	if !schemaGen.schema.IsNullable() {
		warnQuote(msg, schemaGen)
	}

	return result
}

func quoteString(val string) string {
	escaped := strings.ReplaceAll(val, `"`, `""`)
	return fmt.Sprintf(`"%s"`, escaped)
}

func replaceBracket(val string) string {
	if val == "[]" {
		return ""
	}

	if strings.HasPrefix(val, "[") && strings.HasSuffix(val, "]") {
		stripped := val[1 : len(val)-1]

		if len(stripped) == 0 {
			val = ""
		} else {
			val = fmt.Sprintf("(%s)", stripped)
		}
	}

	return val
}

func quoteSequenceString(val string) string {

	// Array or set of string does not contain new line
	val = strings.TrimSpace(val)

	// two more elements
	if strings.Contains(val, ",") {
		return quoteString(replaceBracket(val))
	}

	// one element
	return quoteString(replaceBracket(val))
}

func normalizeLineFeed(val string) string {
	val = gLineFeed.ReplaceAllString(val, "${1}\r\n")
	return val
}

func quoteFloat(val float64, schemaGen *fSchemaForGen) string {
	schema := schemaGen.schema

	if schema.Type == "float" || schema.Type == "float32" || schema.Type == "float64" {
		return fmt.Sprintf("%v", val)
	}

	// assumes int
	iVal := int64(val)
	return fmt.Sprintf("%v", iVal)
}

func quoteCsv(cell string, schemaGen *fSchemaForGen) string {
	if len(cell) == 0 {
		return quoteEmpty(schemaGen)
	}

	schema := schemaGen.schema

	if !canTreatAsString(schemaGen.schema) {
		if schema.GolangType == "bool" {
			return strings.ToUpper(cell) // true -> TRUE
		} else if util.IsInteger(schema.Type) {
			cleaned := strings.Replace(cell, ",", "", -1)
			// Excel stores numbers as float64, so large integers can appear as "900000000000000000.00"
			if dotIdx := strings.Index(cleaned, "."); dotIdx != -1 {
				cleaned = cleaned[:dotIdx]
			}
			return cleaned
		} else if util.IsTime(schema.Type) {
			return mustCmsToUnityTimeString(cell)
		}
		return cell
	}

	// string

	//array or set
	if schema.IsSequence() {
		return quoteSequenceString(cell)
	}

	// new line in string
	if strings.Contains(cell, "\n") {
		normalized := normalizeLineFeed(cell)
		return quoteString(normalized)
	}

	// string with comma
	if strings.Contains(cell, ",") {
		return quoteString(cell)
	}

	// string with double quote
	if strings.Contains(cell, "\"") {
		return quoteString(cell)
	}

	return cell
}

func mustCmsToUnityTimeString(str string) string {
	var t time.Time
	var err error

	if gIsTimeFieldGmt {
		t, err = timeop.ParseCmsStrInGmt(str)
		if err != nil {
			panic(fmt.Errorf("failed to parse cms time: %w", err))
		}
	} else {
		t, err = timeop.ParseCmsStr(str)
		if err != nil {
			panic(fmt.Errorf("failed to parse cms time: %w", err))
		}
	}

	return timeop.FormatUnity(t)
}
