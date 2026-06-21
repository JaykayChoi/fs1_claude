package ui

import (
	"fmt"
	"fs1/runner/gconf"
	"fs1/runner/yml"
	"strconv"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/data/binding"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/widget"
)

func RunCmdDialog(ymlFile, cmd string) {
	ymlContent, err := yml.LoadYmlFile(ymlFile)
	if err != nil {
		GMainWin.Fatal(err)
		return
	}

	ymlCmd := ymlContent.FindCmd(cmd)
	if ymlCmd == nil {
		GMainWin.Fatal(fmt.Errorf("Cannot find cmd: %s", cmd))
		return
	}

	gconf.ComputeBuildDateTag(gconf.Paths["downloadsbasepath"])

	formItems := []*widget.FormItem{}
	argsStr := []string{}
	dirStr := ConvertActualArg(&yml.FArg{Type: yml.ArgTypePath, Arg: ymlCmd.Dir})
	formItems = append(formItems,
		widget.NewFormItem("Dir", widget.NewEntryWithData(binding.BindString(&dirStr))))
	for i, arg := range ymlCmd.Args {

		argsStr = append(argsStr, ConvertActualArg(&arg))
		formItems = append(formItems,
			widget.NewFormItem(
				strconv.Itoa(i), widget.NewEntryWithData(binding.BindString(&argsStr[i]))))
	}

	dialog := dialog.NewForm(ymlCmd.Name, "Run", "Cancel", formItems,
		func(b bool) {
			if !b {
				return
			}

			GMainWin.RunCmd(ymlCmd.Name, ymlCmd.Wait, dirStr, argsStr,
				func(exitcode int, err error) {
					if err != nil {
						GMainWin.Warn(err, nil)
					}

					if exitcode != 0 {
						GMainWin.Warn(fmt.Errorf("Exit code: %d", exitcode), nil)
					}
				})
		}, GMainWin.window)
	dialog.Resize(fyne.NewSize(600, 800))
	dialog.Show()

}

func ConvertActualArg(arg *yml.FArg) string {
	resultArg := arg.Arg
	switch arg.Type {
	case yml.ArgTypeString:
		for k, v := range gconf.Strs {
			kStr := fmt.Sprintf("{%s}", k)
			resultArg = strings.ReplaceAll(resultArg, kStr, v)
		}
	case yml.ArgTypePath:
		for k, v := range gconf.Paths {
			kStr := fmt.Sprintf("{%s}", k)
			resultArg = strings.ReplaceAll(resultArg, kStr, v)
		}
		resultArg = strings.ReplaceAll(resultArg, "{downloaddatetag}", gconf.BuildDateTag)
	}

	return resultArg
}
