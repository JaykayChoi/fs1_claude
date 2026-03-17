package option

import (
	"flag"
	"fmt"
	"fs1/common/zapper"
	"os"
	"strings"
)

type EOutputChoice uint8

const (
	OutputAll EOutputChoice = iota
	OutputGolang
	OutputUnity
	OutputMax
)

const EOutputMax EOutputChoice = 3

var strsOutputChoice = [...]string{
	"all",
	"golang",
	"unity",
}

var gOutputChoice EOutputChoice
var gGenerateScriptableObjects bool

func ChooseOutputfile(choice string) {
	err := gOutputChoice.Set(choice)
	if err != nil {
		zapper.Error("Invalid output choice", "Error", err)
		flag.Usage()
		os.Exit(1)
	}

	if gOutputChoice != OutputAll {
		zapper.Info("Output restricted", "Choice", gOutputChoice)
	}
}

func ShouldOutputGolang() bool {
	return gOutputChoice == OutputAll || gOutputChoice == OutputGolang
}

func ShouldOutputUnity() bool {
	return gOutputChoice == OutputAll || gOutputChoice == OutputUnity
}

func ShouldGenerateScriptableObjects() bool {
	return ShouldOutputUnity() && gGenerateScriptableObjects
}

func SetGenerateScriptableObjects(enabled bool) {
	gGenerateScriptableObjects = enabled
}

func (this EOutputChoice) String() string {
	if this >= 0 && this < EOutputMax {
		return strsOutputChoice[this]
	}

	return fmt.Sprintf("EOutputChoice(%d)", this)
}

func (this *EOutputChoice) Set(str string) error {
	for i, v := range strsOutputChoice {
		if strings.EqualFold(v, str) {
			*this = EOutputChoice(i)
			return nil
		}
	}

	return fmt.Errorf("EOutputChoice no enum: %v", str)
}
