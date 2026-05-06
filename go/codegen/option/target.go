package option

import (
	"flag"
	"fmt"
	"fs1/common/zapper"
	"os"
	"strings"
)

type ETargetChoice uint8

const (
	TargetAll ETargetChoice = iota
	TargetCms
	TargetProto
	TargetLocalization
	TargetMax
)

const ETargetMax ETargetChoice = 4

var strsTargetChoice = [...]string{
	"all",
	"cms",
	"proto",
	"localization",
}

var gTargetChoice ETargetChoice

func ChooseTarget(choice string) {
	err := gTargetChoice.Set(choice)
	if err != nil {
		zapper.Error("Invalid target choice", "Error", err)
		flag.Usage()
		os.Exit(1)
	}

	if gTargetChoice != TargetAll {
		zapper.Info("Target restricted", "Choice", gTargetChoice)
	}
}

func ShouldTargetCms() bool {
	return gTargetChoice == TargetAll || gTargetChoice == TargetCms
}

func ShouldTargetProto() bool {
	return gTargetChoice == TargetAll || gTargetChoice == TargetProto
}

func ShouldTargetLocalization() bool {
	return gTargetChoice == TargetLocalization
}

func (this ETargetChoice) String() string {
	if this >= 0 && this < ETargetMax {
		return strsTargetChoice[this]
	}

	return fmt.Sprintf("ETargetChoice(%d)", this)
}

func (this *ETargetChoice) Set(str string) error {
	for i, v := range strsTargetChoice {
		if strings.EqualFold(v, str) {
			*this = ETargetChoice(i)
			return nil
		}
	}

	return fmt.Errorf("ETargetChoice no enum: %v", str)
}
