package xlsx

import (
	"fmt"
	"fs1/common/zapper"
	"os"
	"path"
	"path/filepath"
	"strings"

	"github.com/xuri/excelize/v2"
)

type FEntry struct {
	Path  string
	excel *excelize.File
}

type FDic map[string]*FEntry // key is file base name without extension

type FCSV struct {
	Header []string
	Cells  [][]string
}

func Init(srcPath string) (FDic, error) {
	dict := make(FDic)
	err := filepath.Walk(srcPath, func(filePath string, info os.FileInfo, err error) error {
		if err != nil {
			return err
		}

		fileName := info.Name()
		if filepath.Ext(fileName) != ".xlsx" {
			return nil
		}

		entry := &FEntry{}
		entry.Path = path.Join(srcPath, fileName)

		filePrefix := strings.TrimSuffix(fileName, path.Ext(fileName))
		dict[filePrefix] = entry

		return nil
	})

	if err != nil {
		return nil, err
	}

	return dict, nil
}

func Close(dict FDic) {
	for _, entry := range dict {
		if err := entry.Close(); err != nil {
			zapper.Warn("Cannot close excel", "Path", entry.Path, "Error", err)
		}
	}
}

func GetSheetCSV(sheetName string, entry *FEntry) (FCSV, error) {
	file, err := entry.Excel()
	if err != nil {
		return FCSV{}, err
	}

	rows, err := file.GetRows(sheetName)
	if err != nil {
		return FCSV{}, fmt.Errorf("failed to get rows: %w", err)
	}

	// An empty sheet yields zero rows; rows[0]/rows[1:] would panic. A sheet with
	// no header row cannot be decoded — surface it as an error.
	if len(rows) == 0 {
		return FCSV{}, fmt.Errorf("sheet %q has no rows", sheetName)
	}

	data := FCSV{Header: rows[0], Cells: rows[1:]}
	return data, nil
}

func (this *FEntry) Excel() (*excelize.File, error) {
	if this.excel != nil {
		return this.excel, nil
	}

	var err error
	this.excel, err = excelize.OpenFile(this.Path)
	return this.excel, err
}

func (this *FEntry) Close() error {
	if this.excel == nil {
		return nil
	}

	err := this.excel.Close()
	this.excel = nil
	return err
}
