package zapper_test

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/zapper"
	"os"
	"path/filepath"
	"testing"
)

type dvec2 struct {
	x float64
	y float64
}

func (this *dvec2) MarshalLogObject(enc zapper.IObjectEncoder) error {
	enc.AddFloat64("x", this.x)
	enc.AddFloat64("y", this.y)
	return nil
}

func TestBasic(t *testing.T) {
	dir, err := os.MkdirTemp("", "config")
	if err != nil {
		t.Error("No temp dir")
		return
	}

	defer os.RemoveAll(dir)

	contentStr := `
log: 
  console:
    level: info
  file:
    level: info
    path: "./log/ms-%Y-%m-%d-%H.log"  # rotation log file name with format
    rotationTimeHour: 1               # rotation time in hour
    maxAgeDay: 7                      # max age in day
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
		t.Errorf("Config failed: %v", err)
	}

	// let log file be created in the temp folder
	os.Chdir(dir)

	if err := zapper.Init(config.Sub("log")); err != nil {
		t.Errorf("Init failed: %v", err)
		return
	}

	defer zapper.Cleanup()

	zapper.Debug("Zapper init", config.EnvKey, config.GetRunEnv())
	zapper.Info("Zapper init", "development", config.IsDevelopment())
	wd, _ := os.Getwd()
	zapper.Info("Running", "cwd", wd)
	zapper.Warn("Warm??", "weather-degree", 30.5)

	winterBegins := struct {
		y int32
		m int16
		d int16
	}{2020, 11, 1}

	var dateEnc zapper.FObjectMarshalerFunc = func(enc zapper.IObjectEncoder) error {
		enc.AddInt32("year", winterBegins.y)
		enc.AddInt16("month", winterBegins.m)
		enc.AddInt16("day", winterBegins.d)
		return nil
	}

	zapper.Error("Winter is coming", "when", dateEnc)

	myVec := dvec2{-0.1, 10.1}
	zapper.Warn("Wrong vector", "dvec2", &myVec)
}
