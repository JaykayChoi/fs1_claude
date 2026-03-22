// protocol producer
package protopro

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/file"
	"fs1/common/zapper"
	"text/template"

	"github.com/iancoleman/strcase"

	"fs1/codegen/schema/proto"
)

const templatePath string = "./protopro/template"

var gGolangDestPath string
var gUnityDestPath string
var gTmpl *template.Template
var gGolangTargets []string
var gUnityTargets []string

func Init() (err error) {
	if gGolangDestPath, err = initDestPath("protocol.golangDestPath"); err != nil {
		return err
	}

	if gUnityDestPath, err = initDestPath("protocol.unityDestPath"); err != nil {
		return err
	}

	gGolangTargets = config.GetStringSlice("protocol.golangTargets")
	gUnityTargets = config.GetStringSlice("protocol.unityTargets")

	if err = file.MkdirAll("../serr"); err != nil {
		return err
	}

	gTmpl = template.New("master").Funcs(template.FuncMap{
		"upper":            strcase.ToCamel,
		"camel":            strcase.ToLowerCamel,
		"snake":            strcase.ToScreamingSnake,
		"toArrayValueType": proto.ToArrayValueType,
		"isLastElement":    proto.IsLastElement,
		"isFirstElement":   proto.IsFirstElement,
		"inc": func(i int) int {
			return i + 1
		},
		"add": func(base int, add int) int {
			return base + add
		},
	})

	zapper.Debug("Created folder", "Golang", gGolangDestPath, "Unity", gUnityDestPath)
	return nil
}

func initDestPath(entry string) (string, error) {
	path := config.GetString(entry)
	if len(path) == 0 {
		return path, fmt.Errorf("no config entry %s", path)
	}

	return path, file.MkdirAll(path)
}

func getTargetProtocols(files []string) (map[string]*proto.FProtoSchema, error) {
	target := make(map[string]*proto.FProtoSchema)
	allProtocols := proto.GAll.Protocols

	for _, file := range files {
		protocol, ok := allProtocols[file]
		if !ok {
			return nil, fmt.Errorf("protocol not found: %s", file)
		}
		target[file] = protocol
		for _, incFile := range protocol.IncludeFiles {
			if incProtocol, ok := allProtocols[incFile]; ok {
				target[incFile] = incProtocol
			}
		}
	}

	return target, nil
}
