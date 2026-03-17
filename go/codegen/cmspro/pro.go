// cms producer
package cmspro

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/file"
	"fs1/common/zapper"
)

const templatePath string = "./cmspro"

var gGolangDestPath, gUnityDestPath string

func Init() (err error) {
	if gGolangDestPath, err = initDestPath("golangDestPath"); err != nil {
		return err
	}
	if gUnityDestPath, err = initDestPath("unityDestPath"); err != nil {
		return err
	}

	zapper.Debug("Created folder", "Golang", gGolangDestPath, "Unity", gUnityDestPath)
	return nil
}

func initDestPath(entry string) (string, error) {
	cmsConfig := config.Sub("cms")
	path := cmsConfig.GetString(entry)
	if len(path) == 0 {
		return path, fmt.Errorf("no config entry %s", path)
	}

	return path, file.MkdirAll(path)
}
