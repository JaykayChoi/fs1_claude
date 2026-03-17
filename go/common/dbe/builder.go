package dbe

import (
	"fmt"
	"strings"
)

type FInsUpdBuilder struct {
	tableName      string
	columns        []string
	values         []interface{}
	rowPlaceHolder string
	placeholders   string
	updates        []string
	rowCount       int
}

func NewInsUpdBuilder(tableName string, columns []string) *FInsUpdBuilder {
	rowPlaceHolder := strings.Repeat("?,", len(columns))
	rowPlaceHolder = rowPlaceHolder[:len(rowPlaceHolder)-1] // remove the last comma

	return &FInsUpdBuilder{
		tableName:      tableName,
		columns:        columns,
		rowPlaceHolder: fmt.Sprintf("(%s),", rowPlaceHolder),
	}
}

func (this *FInsUpdBuilder) RowCount() int {
	return this.rowCount
}

func (this *FInsUpdBuilder) AddValues(values ...interface{}) {
	if len(values) != len(this.columns) {
		panic(fmt.Sprintf("values count mismatch: %d != %d", len(values), len(this.columns)))
	}
	this.values = append(this.values, values...)
	this.placeholders += this.rowPlaceHolder
	this.rowCount++
}

func (this *FInsUpdBuilder) AddUpdate(column string) {
	this.updates = append(this.updates, column)
}

func (this *FInsUpdBuilder) Build() (string, []interface{}) {
	if len(this.values) == 0 {
		return "", nil
	}

	this.placeholders = this.placeholders[:len(this.placeholders)-1] // remove the last comma

	query := fmt.Sprintf("INSERT INTO %s (%s) VALUES ", this.tableName,
		strings.Join(this.columns, ", "))

	query += this.placeholders

	if len(this.updates) > 0 {
		query += fmt.Sprintf(" ON DUPLICATE KEY UPDATE %s", strings.Join(this.updates, ", "))
	}

	return query, this.values
}
