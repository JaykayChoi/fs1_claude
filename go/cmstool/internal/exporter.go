package internal

import (
	"fmt"
	"fs1/codegen/option"
	"fs1/codegen/schema"
	"fs1/common/config"
	"fs1/common/xlsx"
	"fs1/common/zapper"
	"os"
	"path"

	"github.com/iancoleman/strcase"
)

type FExportFilter interface {
	Filter(name string) bool
}

var gFilterByFile bool

// to log as JSON, the fields should be exporated
var gCmsDataConfig struct {
	SourcePath     string
	ServerPath     string
	ClientPath     string
	ServerDestPath string
	ClientDestPath string
	UnityDestPath  string
}

var gStopReadingSheetOnEmptyKey = false
var gSkipRowOnUnusedSet = false
var gIsTimeFieldGmt = false

var gCreatedClientPath = false
var gCreatedServerPath = false

func Export(filter FExportFilter) error {
	initCmsDataConfig()

	gStopReadingSheetOnEmptyKey = config.GetBool("stopReadingSheetOnEmptyKey")
	gSkipRowOnUnusedSet = config.GetBool("skipRowOnUnusedSet")
	gIsTimeFieldGmt = config.GetBool("isTimeFieldGmt")
	zapper.Debug("Config set", "stopReadingSheetOnEmptyKey", gStopReadingSheetOnEmptyKey,
		"skipRowOnUnusedSet", gSkipRowOnUnusedSet, "isTimeFieldGmt", gIsTimeFieldGmt)

	srcFiles, err := xlsx.Init(gCmsDataConfig.SourcePath)
	if err != nil {
		return fmt.Errorf("failed to init xlsx: %w", err)
	}

	defer xlsx.Close(srcFiles)

	if err := os.RemoveAll(gCmsDataConfig.ClientPath); err != nil {
		return fmt.Errorf("failed to remove client path: %w", err)
	}

	if err := os.RemoveAll(gCmsDataConfig.ServerPath); err != nil {
		return fmt.Errorf("failed to remove server path: %w", err)
	}

	if err := exportAllStructs(srcFiles, filter); err != nil {
		return fmt.Errorf("failed to export structs: %w", err)
	}

	// BlockedText export removed - not needed for Unity testing
	// if err := exportBlockedText(srcFiles); err != nil {
	// 	return fmt.Errorf("failed to export forbidden word: %w", err)
	// }

	// Client output removed - Unity output handles client data

	if option.ShouldOutputGolang() {
		if err := copyFolder(filter, "server",
			gCmsDataConfig.ServerPath, gCmsDataConfig.ServerDestPath); err != nil {
			return fmt.Errorf("failed to copy server folder: %w", err)
		}
	}

	if option.ShouldOutputUnity() {
		// Unity용 클라이언트 데이터 복사
		if gCmsDataConfig.UnityDestPath != "" {
			if err := copyFolder(filter, "unity",
				gCmsDataConfig.ClientPath, gCmsDataConfig.UnityDestPath); err != nil {
				return fmt.Errorf("failed to copy unity folder: %w", err)
			}
		} else {
			// UnityDestPath가 설정되지 않았으면 ClientDestPath 사용 (이전 버전 호환)
			if err := copyFolder(filter, "unity",
				gCmsDataConfig.ClientPath, gCmsDataConfig.ClientDestPath); err != nil {
				return fmt.Errorf("failed to copy unity folder: %w", err)
			}
		}
	}

	return nil
}

func initCmsDataConfig() {
	c := config.Sub("cms")
	gCmsDataConfig.SourcePath = c.GetString("sourcePath")
	gCmsDataConfig.ServerPath = c.GetString("serverPath")
	gCmsDataConfig.ClientPath = c.GetString("clientPath")
	gCmsDataConfig.ServerDestPath = c.GetString("serverDestPath")
	gCmsDataConfig.ClientDestPath = c.GetString("clientDestPath")
	gCmsDataConfig.UnityDestPath = c.GetString("unityDestPath")
	zapper.Debug("Init config", "Cms", &gCmsDataConfig)
}

func checkFilter(fileName, sheetName string, filter FExportFilter) bool {
	if filter == nil {
		return true
	}

	if gFilterByFile {
		if filter.Filter(fileName) {
			return true
		}
		zapper.Debug("Skipping file by filter", "File", fileName)
		return false
	}

	if filter.Filter(sheetName) {
		return true
	}
	zapper.Debug("Skipping sheet by sheet filter", "Sheet", sheetName)
	return false
}

// exportBlockedText 함수 제거됨 - Unity 테스트에는 필요하지 않음
// func exportBlockedText(srcFiles xlsx.FDic) error {
// 	blockedTextFile := config.GetString("blockedTextFile")
//
// 	filePrefix := strings.TrimSuffix(blockedTextFile, path.Ext(blockedTextFile))
// 	sheetName := filePrefix
//
// 	srcFile, ok := srcFiles[filePrefix]
// 	if !ok {
// 		// BlockedText Excel 파일이 없으면 스킵 (테스트용)
// 		zapper.Warn("Skipping BlockedText export", "Reason", "Excel file not found", "File", filePrefix)
// 		return nil
// 	}
//
// 	structSchema := schema.GetBlockedTextSchema(sheetName)
//
// 	if err := exportStruct(srcFile, sheetName, structSchema); err != nil {
// 		return fmt.Errorf("failed to export file %s: %w", srcFile.Path, err)
// 	}
//
// 	return nil
// }

func exportAllStructs(srcFiles xlsx.FDic, filter FExportFilter) error {

	for structName, structSchema := range schema.GetAll().CmsStructs {
		if structSchema.Skip {
			continue
		}

		fileName := strcase.ToCamel(structSchema.File)
		sheetName := strcase.ToCamel(structName)

		if !checkFilter(fileName, sheetName, filter) {
			continue
		}

		if structSchema.Dynamic {
			zapper.Info("Exporting by ExportInfo", "FileName", fileName)
		} else {
			zapper.Info("Exporting by Schema", "FileName", fileName, "SheetName", sheetName)
		}

		srcFile, ok := srcFiles[fileName]
		if !ok {
			return fmt.Errorf("no source xlsx file: %s", fileName)
		}

		if err := exportStruct(srcFile, sheetName, structSchema); err != nil {
			return fmt.Errorf("failed to export file %s: %w", srcFile.Path, err)
		}
	}

	return nil
}

func exportStruct(srcFile *xlsx.FEntry, sheetName string, structSchema *schema.FCmsStructSchema) error {
	if !structSchema.Dynamic {
		return exportSheet(srcFile, sheetName, structSchema)
	}

	csv, err := xlsx.GetSheetCSV("ExportInfo", srcFile)
	if err != nil {
		return fmt.Errorf("failed to get ExportInfo: %w", err)
	}

	if len(csv.Header) == 0 {
		return fmt.Errorf("ExportInfo has no row")
	}

	dynSheets := make([]string, 0)
	if len(csv.Header) == 0 {
		return fmt.Errorf("ExportInfo has no header")
	} else {
		dynSheets = append(dynSheets, csv.Header[0])
	}

	for i := range csv.Cells {
		if len(csv.Cells[i]) == 0 {
			return fmt.Errorf("ExportInfo has no cell")
		} else {
			dynSheets = append(dynSheets, csv.Cells[i][0])
		}
	}

	zapper.Debug("Dynamic sheets", "File", structSchema.File, "Sheet", dynSheets)

	for _, dynName := range dynSheets {
		zapper.Info("-- Exporting dynamic sheet", "Sheet", dynName)

		if err = exportSheet(srcFile, dynName, structSchema); err != nil {
			return err
		}
	}

	return nil
}

func exportSheet(srcFile *xlsx.FEntry, sheetName string, structSchema *schema.FCmsStructSchema) error {
	csvInfo, err := validateSheet(srcFile, sheetName, structSchema)
	if err != nil {
		return fmt.Errorf("cannot validate: %w", err)
	}

	err = saveCSV(csvInfo, sheetName, structSchema)
	if err != nil {
		return fmt.Errorf("cannot save to csv: %w", err)
	}

	return nil
}

func saveCSV(csvInfo *fCsvInfo, sheetName string, structSchema *schema.FCmsStructSchema) error {
	csvbytes := genCSVBytes(csvInfo, sheetName)

	if structSchema.IsClientExportMode() {
		if err := writeCSVFile(csvbytes, gCmsDataConfig.ClientPath, sheetName,
			&gCreatedClientPath); err != nil {
			return err
		}
	}

	if err := writeCSVFile(csvbytes, gCmsDataConfig.ServerPath, sheetName,
		&gCreatedServerPath); err != nil {
		return err
	}

	return nil
}

func writeCSVFile(csvbytes []byte, dir string, sheetName string, createdDir *bool) error {
	if !*createdDir {
		*createdDir = true
		if err := os.MkdirAll(dir, os.ModePerm); err != nil {
			return fmt.Errorf("failed to create directory %s: %w", dir, err)
		}
	}

	fileName := path.Join(dir, sheetName+".csv")
	zapper.Info("Writing CSV file", "File", fileName)
	if err := os.WriteFile(fileName, csvbytes, os.FileMode(0644)); err != nil {
		return fmt.Errorf("failed to write csv file %s: %w", fileName, err)
	}

	return nil
}
