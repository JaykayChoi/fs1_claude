package ui

import (
	"fmt"
	"fs1/runner/yml"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

func RunBatDialog(ymlFile, bat string) {
	ymlContent, err := yml.LoadYmlFile(ymlFile)
	if err != nil {
		GMainWin.Fatal(err)
		return
	}

	var ymlBat *yml.FYmlBat = nil
	for _, b := range ymlContent.Bats {
		if b.Name == bat {
			ymlBat = &b
			break
		}
	}

	if ymlBat == nil {
		GMainWin.Fatal(fmt.Errorf("Cannot find bat: %s", bat))
		return
	}

	cmdList := make([]string, len(ymlBat.Cmds))
	copy(cmdList, ymlBat.Cmds)

	var runCmdList *widget.List
	runCmdList = widget.NewList(
		func() int {
			return len(cmdList)
		},
		func() fyne.CanvasObject {
			return container.New(layout.NewHBoxLayout(), widget.NewButtonWithIcon("", theme.DeleteIcon(), nil), widget.NewLabel("Cmd"))
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			c := o.(*fyne.Container)
			c.Objects[1].(*widget.Label).SetText(cmdList[i])
			c.Objects[0].(*widget.Button).OnTapped = func() {
				cmdList = append(cmdList[:i], cmdList[i+1:]...)
				runCmdList.Refresh()
			}
		})

	runBatDialog := dialog.NewCustomConfirm("Run Bat", "Run", "Cancel", runCmdList, func(b bool) {
		if !b {
			return
		}

		GMainWin.RunBat(ymlFile, bat, cmdList)
	}, GMainWin.window)

	runBatDialog.Resize(fyne.NewSize(600, 800))
	runBatDialog.Show()
}
