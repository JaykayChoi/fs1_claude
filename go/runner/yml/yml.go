package yml

import (
	"fmt"
	"fs1/runner/gconf"
	"os"
	"path/filepath"

	"fs1/common/file"
	"fs1/common/zapper"
)

type FArgType string

const (
	ArgTypeString FArgType = "Str"
	ArgTypePath   FArgType = "Path"
)

type FArg struct {
	Type FArgType `yaml:"Type"`
	Arg  string   `yaml:"Arg"`
}

type FYmlCmd struct {
	Name   string `yaml:"Name"`
	Wait   bool   `yaml:"Wait"`
	Hidden bool   `yaml:"Hidden"`
	Dir    string `yaml:"Dir"`
	Args   []FArg `yaml:"Args,flow"`
}

type FYmlBat struct {
	Name    string   `yaml:"Name"`
	OnError string   `yaml:"OnError"`
	Cmds    []string `yaml:"Cmds,flow"`
}

type FYmlContent struct {
	Cmds []FYmlCmd `yaml:"Cmds,flow"`
	Bats []FYmlBat `yaml:"Bats,flow"`
}

func (this *FYmlContent) CmdList() []string {
	cmds := make([]string, len(this.Cmds))
	for i, cmd := range this.Cmds {
		cmds[i] = cmd.Name
	}
	return cmds
}

func (this *FYmlContent) BatList() []string {
	bats := make([]string, len(this.Bats))
	for i, bat := range this.Bats {
		bats[i] = bat.Name
	}
	return bats
}

func (this *FYmlContent) FindCmd(cmd string) *FYmlCmd {
	for _, c := range this.Cmds {
		if c.Name == cmd {
			return &c
		}
	}
	return nil
}

func YmlFiles() ([]string, error) {
	files, err := os.ReadDir(gconf.YmlPath)
	zapper.Debug("Read yml path...", "path", gconf.YmlPath, "ymls", files)
	if err != nil {
		return nil, fmt.Errorf("Cannot read yml path: %w", err)
	}

	ymlFiles := []string{}
	for _, f := range files {
		if filepath.Ext(f.Name()) == ".yml" {
			ymlFiles = append(ymlFiles, f.Name())
		}
	}

	zapper.Debug("Yml files...", "ymls", ymlFiles)
	return ymlFiles, nil
}

func LoadYmlFile(ymlFilePath string) (*FYmlContent, error) {
	yf := filepath.Join(gconf.YmlPath, ymlFilePath)
	yc := FYmlContent{}

	err := file.LoadYaml(yf, &yc)

	if err != nil {
		return nil, fmt.Errorf("Cannot unmarshal yml file %s: %w", yf, err)
	}

	zapper.Debug("Yml file successfully loaded...", "ymlFile", yf, "ymlContent", yc)
	return &yc, nil
}
