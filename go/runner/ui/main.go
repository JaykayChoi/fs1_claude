package ui

import (
	"fs1/common/zapper"
	"fs1/runner/process"
	"fs1/runner/resource"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/app"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
)

var GMainWin *FMainWindow

type FMainWindow struct {
	fyneApp       fyne.App
	window        fyne.Window
	appTab        *container.AppTabs
	runContent    *FRunTabContent
	zengaContent  *FZengaContent
	unlockContent *FUnlockContent
}

func (this *FMainWindow) SetContent() error {
	this.window.Resize(fyne.NewSize(800, 600))

	err := this.runContent.SetContent()
	if err != nil {
		return err
	}
	err = this.zengaContent.SetContent()
	if err != nil {
		return err
	}
	err = this.unlockContent.SetContent()
	if err != nil {
		return err
	}

	this.appTab = container.NewAppTabs(
		container.NewTabItem("Run", this.runContent.Content()),
		container.NewTabItem("Zenga", this.zengaContent.Content()),
		container.NewTabItem("Unlock", this.unlockContent.Content()),
	)

	this.window.SetContent(this.appTab)
	return nil
}

func (this *FMainWindow) ShowAndRun() {
	this.window.ShowAndRun()
}

func (this *FMainWindow) Cleanup() {
	if this.runContent != nil {
		this.runContent.Cleanup()
	}
	if this.zengaContent != nil {
		this.zengaContent.Cleanup()
	}
	if this.unlockContent != nil {
		this.unlockContent.Cleanup()
	}
}

func (this *FMainWindow) Fatal(err error) error {
	zapper.Debug("Fatal", "err", err)
	errDial := dialog.NewError(err, this.window)
	errDial.SetOnClosed(func() {
		this.window.Close()
	})
	errDial.Show()
	return err
}

func (this *FMainWindow) Warn(err error, onClose func()) {
	zapper.Debug("Warn", "err", err)
	errDial := dialog.NewError(err, this.window)
	if onClose != nil {
		errDial.SetOnClosed(onClose)
	}
	errDial.Show()
}

func (this *FMainWindow) RunCmd(name string, wait bool, dir string, args []string,
	callback process.FOnFinished) {

	this.runContent.running = true
	this.runContent.RunCmd(name, wait, dir, args, callback)
}

func (this *FMainWindow) RunBat(ymlFile, bat string, cmds []string) {
	this.runContent.running = true
	this.runContent.RunBat(ymlFile, bat, cmds)
}

func (this *FMainWindow) RefreshGitLFS() {
	this.unlockContent.RefreshContent(true)
}

func CreateMainWindow(title string) *FMainWindow {
	fApp := app.New()
	fApp.Settings().SetTheme(&AppTheme{})

	window := fApp.NewWindow(title)
	mainWindow := &FMainWindow{fApp, window, nil, nil, nil, nil}
	mainWindow.runContent = CreateRunContent(mainWindow)
	mainWindow.zengaContent = CreateZengaContent(mainWindow)
	mainWindow.unlockContent = CreateUnlockContent(mainWindow)

	window.SetIcon(resource.ResourceRunnerPng)

	GMainWin = mainWindow
	return mainWindow
}
