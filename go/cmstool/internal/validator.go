package internal

import (
	"fmt"
	"fs1/codegen/schema"
	"fs1/codegen/schema/util"
	"fs1/common/timeop"
	"fs1/common/xlsx"
	"fs1/common/zapper"
	"strconv"
	"strings"

	"github.com/iancoleman/strcase"
)

type fCsvInfo struct {
	*xlsx.FCSV
	schema []*schema.FCmsFieldSchema
}

func validateSheet(srcFile *xlsx.FEntry,
	sheetName string, structSchema *schema.FCmsStructSchema) (*fCsvInfo, error) {

	csv, err := xlsx.GetSheetCSV(sheetName, srcFile)
	if err != nil {
		return nil, err
	}

	if gSkipRowOnUnusedSet {
		filterUnusedRow(&csv)
	}

	pkName := strcase.ToCamel(structSchema.GetIdName())

	// construct new header through filtering and validating
	newHeader := make([]string, 0, len(csv.Header))
	fieldSchema := make([]*schema.FCmsFieldSchema, 0, len(csv.Header))
	filtered := make(map[int]bool)
	const INVALID_INDEX = -1
	pkIndexInSrc := INVALID_INDEX
	for i, col := range csv.Header {
		if col == "Id" || strings.EqualFold(col, structSchema.GetIdName()) {
			if pkIndexInSrc != INVALID_INDEX {
				return nil, fmt.Errorf("duplicate primary key: %s in %s", col, sheetName)
			}
			pkIndexInSrc = i
			col = pkName
			newHeader = append(newHeader, col)
			fieldSchema = append(fieldSchema, structSchema.GetIdSchema())
			filtered[i] = true
			continue
		}
		field := structSchema.FindField(col)
		if field == nil {
			zapper.Debug("Skipping column", "Sheet", sheetName, "Column", col)
			continue
		}
		newHeader = append(newHeader, col)
		fieldSchema = append(fieldSchema, field)
		filtered[i] = true
	}

	if pkIndexInSrc == INVALID_INDEX {
		return nil, fmt.Errorf("no primary key: %s in %s", pkName, sheetName)
	}

SCHEMA_FIELDS:
	for i := range structSchema.Fields {
		elem := &structSchema.Fields[i]
		if elem.CodeOnly {
			zapper.Debug("Skipping code only field", "Field", elem.Name)
			continue
		}
		for j := range fieldSchema {
			if elem == fieldSchema[j] {
				continue SCHEMA_FIELDS
			}
		}
		return nil, fmt.Errorf("no field: %s in %s", strcase.ToCamel(elem.Name), sheetName)
	}

	zapper.Debug("New header", "Header", len(newHeader), "Schema", len(fieldSchema))

	newCells := make([][]string, 0, len(csv.Cells))
	for line, row := range csv.Cells {
		if gStopReadingSheetOnEmptyKey {
			if len(row) <= pkIndexInSrc || len(row[pkIndexInSrc]) == 0 {
				zapper.Debug("Detected empty key value, stop reading", "Row", line+2)
				break
			}
		}

		newRow := make([]string, len(newHeader))
		j := 0
		for i, col := range row {
			if !filtered[i] {
				continue
			}
			if err := validateCell(col, fieldSchema[j]); err != nil {
				return nil, fmt.Errorf("cell validation error: %w", err)
			}
			newRow[j] = col
			j++
		}
		newCells = append(newCells, newRow)
	}

	return &fCsvInfo{
		&xlsx.FCSV{
			Header: newHeader,
			Cells:  newCells,
		},
		fieldSchema,
	}, nil
}

func validateCell(cell string, schema *schema.FCmsFieldSchema) error {
	if util.IsTime(schema.Type) {
		if len(cell) == 0 {
			return nil
		}
		if _, err := timeop.ParseCmsStr(cell); err != nil {
			return fmt.Errorf("time cell validation error: %w", err)
		}
		return nil
	}

	return nil
}

func filterUnusedRow(csv *xlsx.FCSV) {
	// find the header column of "Unused" and fiter the rows which have "true" in the column
	unusedIndex := -1
	for i, col := range csv.Header {
		if strings.EqualFold(col, "Unused") {
			unusedIndex = i
			break
		}
	}
	if unusedIndex == -1 {
		return
	}

	newCells := make([][]string, 0, len(csv.Cells))
	for _, row := range csv.Cells {
		if len(row) > unusedIndex && parseBoolCell(row[unusedIndex]) {
			continue
		}
		newCells = append(newCells, row)
	}
	csv.Cells = newCells
}

func parseBoolCell(cell string) bool {
	if len(cell) == 0 {
		return false
	}

	b, err := strconv.ParseBool(cell)
	if err != nil {
		return false
	}

	return b
}
