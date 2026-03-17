package main

import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/pushd/emul"
	"fs1/pushd/emul/tengu"
	"fs1/pushd/emul/yokai"
	"fs1/pushd/gconf"
	"os"
	"testing"
)

type UserSettings struct {
	Theme    string `json:"theme"`
	Language string `json:"language"`
}

func TestPlayerPreferenceInS3(t *testing.T) {
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	userId := cms.FUserId(1)
	sessionId := uint64(100)

	y.RegisterUser("chatTester", sessionId, userId)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatalf(color.Red("No session exists"))
	}

	tConfig := &emul.FConfig{
		SvcName:    gconf.PrefSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	gconf.PrefS3Config.Enabled = true
	testPlayerPreference(t, tg, userId)

	defer deleteFolder(gconf.PrefS3Config.LocalStorage)
}

func TestPlayerPreferenceInLocalStorage(t *testing.T) {
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	userId := cms.FUserId(2)
	sessionId := uint64(200)

	y.RegisterUser("chatTester", sessionId, userId)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatalf(color.Red("No session exists"))
	}

	tConfig := &emul.FConfig{
		SvcName:    gconf.PrefSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	gconf.PrefS3Config.Enabled = false
	testPlayerPreference(t, tg, userId)

	defer deleteFolder(gconf.PrefS3Config.LocalStorage)
}

func testPlayerPreference(t *testing.T, tg *tengu.FTengu, userId cms.FUserId) {
	t.Skip("player preference test is skipped")

	data := UserSettings{
		Theme:    "dark",
		Language: "en",
	}
	jsonData, err := json.Marshal(data)
	if err != nil {
		t.Errorf("failed to marshal data to JSON: %v", err)
	}

	tg.ReadPreference(userId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("ReadPreference failed: %v"), tg.GetLastErr())
	}

	tg.WritePreference(userId, string(jsonData))
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("WritePreference failed: %v"), tg.GetLastErr())
	}

	tg.ReadPreference(userId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("ReadPreference failed: %v"), tg.GetLastErr())
	}
	if tg.Store().Preference != string(jsonData) {
		t.Fatalf(color.Red("preference mismatched"))
	}

	tg.DeletePreference(userId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("DeletePreference failed: %v"), tg.GetLastErr())
	}
}

func deleteFolder(folderPath string) error {
	err := os.RemoveAll(folderPath)
	if err != nil {
		return fmt.Errorf("failed to remove folder %s: %w", folderPath, err)
	}
	return nil
}
