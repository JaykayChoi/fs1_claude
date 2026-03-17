package config_test

import (
	"fmt"
	"fs1/common/config"
	"os"
	"path/filepath"
	"testing"
)

func TestInitFail(t *testing.T) {
	if err := config.Init("TEST"); err == nil {
		t.Error("It should fail")
	} else {
		fmt.Printf("Expected error: %v", err)
	}
}

func TestDefault(t *testing.T) {
	dir, err := os.MkdirTemp("", "config")
	if err != nil {
		t.Error("No temp dir")
		return
	}

	defer os.RemoveAll(dir)

	contentStr := `
max: 10
zero: 0.0
fool: false
log:
  level: 2
  name: test
`
	content := []byte(contentStr)
	tmpConfig := filepath.Join(dir, "default.yml")
	fmt.Printf("Temp config file name: %s\n", tmpConfig)
	err = os.WriteFile(tmpConfig, content, 0666)
	if err != nil {
		t.Errorf("WriteFile failed: %v", err)
		return
	}

	if err = config.Init("TEST", dir); err != nil {
		t.Errorf("Init failed: %v", err)
	}

	if config.GetInt("max") != 10 {
		t.Error("Wrong max")
	}

	if config.GetFloat64("zero") != 0.0 {
		t.Error("Wrong zero")
	}

	if config.GetBool("foo") != false {
		t.Error("Wrong foo")
	}

	logConfig := config.Sub("log")
	if logConfig == nil {
		t.Error("Config sub failed")
		return
	}

	if logConfig.GetInt("level") != 2 {
		t.Error("Level is not 1")
	}

	if !config.IsDevelopment() || config.IsProduction() {
		t.Error("It should be development GORUN_ENV")
	}
}

func TestOverride(t *testing.T) {
	dir, err := os.MkdirTemp("", "config")
	if err != nil {
		t.Error("No temp dir")
		return
	}

	defer os.RemoveAll(dir)

	content := `
log:
  level: 2
  name: cooler
`
	if err = writeConfig(filepath.Join(dir, "default.yml"), content); err != nil {
		t.Error("Cannot write")
		return
	}

	content = `
log:
  level: 3
  name: loveev
`

	if err = writeConfig(filepath.Join(dir, "development.yml"), content); err != nil {
		t.Error("Cannot write")
		return
	}

	content = `
log:
  name: hidden
`

	if err = writeConfig(filepath.Join(dir, "local.yml"), content); err != nil {
		t.Error("Cannot write")
		return
	}

	if err = config.Init("TEST", dir); err != nil {
		t.Errorf("Init failed: %v", err)
	}

	logConfig := config.Sub("log")
	if logConfig == nil {
		t.Error("Config sub failed")
		return
	}

	if logConfig.GetInt("level") != 3 {
		t.Error("Wrong: level is not 3")
	}

	if logConfig.GetString("name") != "hidden" {
		t.Error("Wrong: name is not hidden")
	}
}

func writeConfig(path, content string) error {
	bytes := []byte(content)
	fmt.Printf("Temp config file name: %s\n", path)
	return os.WriteFile(path, bytes, 0666)
}
