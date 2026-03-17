package genv

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/file"
	"fs1/metrics/gconf"
	"os"
	"path/filepath"
)

type FLoginRecord struct {
	AccountId   cms.FAccountId
	Nickname    string
	CreatedTime string
	Timestamp   string
}

type FDateLoginRecords struct {
	DateStr          string
	RecordsByAccount map[cms.FAccountId]*FLoginRecord
	RecordsByDate    map[string][]*FLoginRecord
}

var gLoginCacheDir string

func Init() error {
	gLoginCacheDir = filepath.Join(gconf.CacheDir, "login")
	if err := file.MkdirAll(gLoginCacheDir); err != nil {
		return err
	}

	return nil
}

func SaveLoginRecordsToFile(dateStr string, records map[cms.FAccountId]*FLoginRecord) error {
	path := filepath.Join(gLoginCacheDir, dateStr+".json")
	tmp := make([]*FLoginRecord, 0, len(records))
	for _, v := range records {
		tmp = append(tmp, v)
	}
	f, err := os.Create(path)
	if err != nil {
		return err
	}
	defer f.Close()
	enc := json.NewEncoder(f)
	enc.SetIndent("", "  ") // 들여쓰기 설정
	return enc.Encode(tmp)
}

func LoadLoginRecordsFromFile(dateStr string) (map[cms.FAccountId]*FLoginRecord, error) {
	path := filepath.Join(gLoginCacheDir, dateStr+".json")
	f, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer f.Close()
	tmp := make([]*FLoginRecord, 0)
	if err := json.NewDecoder(f).Decode(&tmp); err != nil {
		return nil, err
	}
	records := make(map[cms.FAccountId]*FLoginRecord, len(tmp))
	for _, v := range tmp {
		records[v.AccountId] = v
	}
	return records, nil
}
