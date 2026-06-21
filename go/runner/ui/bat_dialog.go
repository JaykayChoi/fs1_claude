package ui

import (
	"fmt"
	"fs1/runner/gconf"
	"fs1/runner/yml"
	"strings"
	"sync"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

func ShowBatStatusDialog(ymlFile string, bat string, cmds []string) {
	ymlContent, err := yml.LoadYmlFile(ymlFile)
	if err != nil {
		GMainWin.Fatal(err)
		return
	}

	cmdDone := make([]bool, len(cmds))
	for i := range cmdDone {
		cmdDone[i] = false
	}

	var runCmdList *widget.List
	runCmdList = widget.NewList(
		func() int {
			return len(cmds)
		},
		func() fyne.CanvasObject {
			return container.New(layout.NewHBoxLayout(), widget.NewIcon(theme.CancelIcon()), widget.NewLabel("Cmd"))
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			c := o.(*fyne.Container)
			if cmdDone[i] {
				c.Objects[1].(*widget.Label).SetText(fmt.Sprintf("%s (done)", cmds[i]))
				c.Objects[0].(*widget.Icon).SetResource(theme.ConfirmIcon())
			} else {
				c.Objects[1].(*widget.Label).SetText(fmt.Sprintf("%s (not yet)", cmds[i]))
				c.Objects[0].(*widget.Icon).SetResource(theme.CancelIcon())
			}
		})

	stopOnError := false
	for _, b := range ymlContent.Bats {
		if b.Name == bat {
			stopOnError = strings.EqualFold(b.OnError, "stop")
			break
		}
	}

	runBatDialog := dialog.NewCustomWithoutButtons("Bat status", runCmdList, GMainWin.window)
	runBatDialog.Resize(fyne.NewSize(600, 800))
	runBatDialog.Show()

	go func() {
		// Compute once per bat run so all commands in the same batch share the same tag.
		gconf.ComputeBuildDateTag(gconf.Paths["downloadsbasepath"])
		wg := sync.WaitGroup{}
		stopped := false
		for i, cmd := range cmds {
			if stopped {
				break
			}

			ymlCmd := ymlContent.FindCmd(cmd)
			if ymlCmd == nil {
				GMainWin.Warn(fmt.Errorf("Cannot find cmd: %s", cmd), nil)
				return
			}

			dir := ConvertActualArg(&yml.FArg{Type: yml.ArgTypePath, Arg: ymlCmd.Dir})
			args := []string{}
			for _, arg := range ymlCmd.Args {
				args = append(args, ConvertActualArg(&arg))
			}
			if ymlCmd.Wait {
				wg.Add(1)
			}

			GMainWin.RunCmd(cmd, ymlCmd.Wait, dir, args, func(exitcode int, err error) {
				cmdDone[i] = true
				if ymlCmd.Wait {
					wg.Done()
				}

				if err != nil {
					if stopOnError {
						stopped = true
					}
					GMainWin.Warn(err, func() {
						runBatDialog.Hide()
					})
					return
				}

				if exitcode != 0 {
					if stopOnError {
						stopped = true
					}
					GMainWin.Warn(fmt.Errorf("Exit code: %d", exitcode), func() {
						runBatDialog.Hide()
					})
				}
			})

			if ymlCmd.Wait {
				wg.Wait()
			}

			runCmdList.Refresh()
		}

		if !stopped {
			runBatDialog.Hide()
		}
	}()
}
