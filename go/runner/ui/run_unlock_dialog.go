package ui

import (
	"fmt"
	"fs1/runner/gitop"
	"sync"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

func ShowUnlockStatusDialog(lfsLocks []gitop.FLFSLock, force bool) {
	unlockDones := make([]bool, len(lfsLocks))
	for i := range unlockDones {
		unlockDones[i] = false
	}

	var unlockList *widget.List
	unlockList = widget.NewList(
		func() int {
			return len(lfsLocks)
		},
		func() fyne.CanvasObject {
			return container.New(layout.NewHBoxLayout(), widget.NewIcon(theme.CancelIcon()), widget.NewLabel("Lock"))
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			c := o.(*fyne.Container)
			if unlockDones[i] {
				c.Objects[1].(*widget.Label).SetText(fmt.Sprintf("%s (done)", lfsLocks[i].Path))
				c.Objects[0].(*widget.Icon).SetResource(theme.ConfirmIcon())
			} else {
				c.Objects[1].(*widget.Label).SetText(fmt.Sprintf("%s (not yet)", lfsLocks[i].Path))
				c.Objects[0].(*widget.Icon).SetResource(theme.CancelIcon())
			}
		})

	runUnlockDialog := dialog.NewCustomWithoutButtons("Unlock status", unlockList, GMainWin.window)
	runUnlockDialog.Resize(fyne.NewSize(600, 800))
	runUnlockDialog.Show()

	go func() {
		wg := sync.WaitGroup{}
		for i, lfsLock := range lfsLocks {
			wg.Add(1)
			go func(i int, lfsLock gitop.FLFSLock) {
				defer wg.Done()
				defer unlockList.Refresh()

				gitop.UnlockLFS(lfsLock, force)
				unlockDones[i] = true
			}(i, lfsLock)
		}

		wg.Wait()
		runUnlockDialog.Hide()
		GMainWin.RefreshGitLFS()
	}()
}
