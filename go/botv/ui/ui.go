package ui

import (
	"fmt"
	"image/color"
	"fs1/botv/gconf"
	"fs1/botv/genv"
	"fs1/common/zapper"
	"fs1/proto/botco"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/app"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/data/validation"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

type IController interface {
	OnRun(addr string)
	OnStartBots(flags *botco.FStartFlags)
	OnStopBots()
	OnSummary()
	OnPacketStats()
	OnGetBot(index int)
}

type FMainWindow struct {
	fyneApp fyne.App
	window  fyne.Window

	connectTo  *fConnectToContainer
	connecting *fConnectingContainer
	startFlags *fStartFlagsContainer
	dashboard  *fDashboard
}

type fConnectingContainer struct {
	container *fyne.Container
	status    *widget.Label
}

type fConnectToContainer struct {
	container *fyne.Container
	addr      *widget.Entry
}

type EExitTo uint8

const (
	ExitToCurrent EExitTo = iota
	ExitToConnectTo
	ExitToStartFlags
	MaxExitTo
)

var GMainWin *FMainWindow
var gController IController

var gClient genv.INetClient

var gStrsExitTo = [...]string{
	"Current",
	"ConnectTo",
	"StartFlags",
}

func Run(controller IController) {
	gClient = genv.GNetClient

	createMainWindow()
	GMainWin.window.Show()

	gController = controller

	GMainWin.fyneApp.Run()
}

func (this *FMainWindow) PopupError(err error, exitTo EExitTo) {
	popup := dialog.NewError(err, this.window)
	popup.SetOnClosed(func() {
		this.ExitTo(exitTo)
	})
	popup.Show()
}

func (this *FMainWindow) PopupInfo(msg string, exitTo EExitTo) {
	if this == nil {
		panic("FMainWindow is nil")
	}
	if this.window == nil {
		panic("FMainWindow.window is nil")
	}

	popup := dialog.NewInformation("Info", msg, this.window)
	popup.SetOnClosed(func() {
		this.ExitTo(exitTo)
	})
	popup.Show()
}

func (this *FMainWindow) ExitTo(exitTo EExitTo) {
	switch exitTo {
	case ExitToCurrent:
	case ExitToConnectTo:
		this.ShowConnectTo()
	case ExitToStartFlags:
		this.ShowStartFlags()
	}
}

func (this *FMainWindow) SetConnectingStatus(status string) {
	this.connecting.status.SetText(status)
}

func (this *FMainWindow) ShowStartFlags() {
	if this.startFlags == nil {
		this.startFlags = newStartFlagsContainer()
	} else {
		this.startFlags.refresh()
	}

	this.window.SetContent(this.startFlags.container)
}

func (this *FMainWindow) ShowConnectTo() {
	if this.connectTo == nil {
		this.connectTo = newConnectToContainer()
	} else {
		this.connectTo.container.Refresh()
	}

	this.window.SetContent(this.connectTo.container)
}

func (this *FMainWindow) ShowDashboardSummary() {
	if this.dashboard == nil {
		this.dashboard = newDashboard()
	} else {
		this.dashboard.refreshSummary()
	}

	this.window.SetContent(this.dashboard.tabs)
}

func (this *FMainWindow) ShowDashboardPacket() {
	if this.dashboard == nil {
		this.dashboard = newDashboard()
	}

	this.dashboard.refreshPacket()
	this.window.SetContent(this.dashboard.tabs)
}

func (this *FMainWindow) ShowDashboardBot() {
	if this.dashboard == nil {
		this.dashboard = newDashboard()
	}

	this.dashboard.refreshBot()
	this.window.SetContent(this.dashboard.tabs)
}

func (this *FMainWindow) init() {
	windowWidth := this.fyneApp.Preferences().IntWithFallback("windowWidth", 800)
	windowHeight := this.fyneApp.Preferences().IntWithFallback("windowHeight", 600)

	zapper.Debug("Load preference", "Width", windowWidth, "Height", windowHeight)

	this.connecting = newConnectingContainer()
	this.connectTo = newConnectToContainer()

	this.window.SetContent(this.connectTo.container)
	this.window.Resize(fyne.NewSize(float32(windowWidth), float32(windowHeight)))
	this.window.SetCloseIntercept(this.onCloseIntercept)
}

func (this *FMainWindow) onCloseIntercept() {
	size := this.window.Canvas().Size()
	this.fyneApp.Preferences().SetInt("windowWidth", int(size.Width))
	this.fyneApp.Preferences().SetInt("windowHeight", int(size.Height))

	zapper.Debug("Save preference", "Width", size.Width, "Height", size.Height)

	this.window.Close()
}

func (this *FMainWindow) connectToBotm() {
	this.window.SetTitle(fmt.Sprintf("%s - %s", gconf.AppName, this.connectTo.addr.Text))
	this.window.SetContent(this.connecting.container)
	gController.OnRun(this.connectTo.addr.Text)
}

func (this EExitTo) String() string {
	if this >= 0 && this < MaxExitTo {
		return gStrsExitTo[this]
	}

	return fmt.Sprintf("EExitTo(%d)", this)
}

func createMainWindow() {
	myApp := app.NewWithID(gconf.AppFyneId)
	myWindow := myApp.NewWindow(fmt.Sprintf("%s - %s", gconf.AppName, gconf.BotmConnectAddr))

	GMainWin = &FMainWindow{
		fyneApp: myApp,
		window:  myWindow,
	}

	GMainWin.init()
}

func newConnectingContainer() *fConnectingContainer {
	connecting := &fConnectingContainer{}
	connecting.init()
	return connecting
}

func newConnectToContainer() *fConnectToContainer {
	connectTo := &fConnectToContainer{}
	connectTo.init()
	return connectTo
}

func (this *fConnectingContainer) init() {
	status := widget.NewLabel("Connecting to bot manager...")
	status.Alignment = fyne.TextAlignCenter
	status.TextStyle.Bold = true
	addr := canvas.NewText(gconf.BotmConnectAddr, color.NRGBA{0, 0x80, 0, 0xff})
	addr.Alignment = fyne.TextAlignCenter
	addr.TextStyle.Italic = true
	vbox := container.NewVBox(status, addr)
	this.container = container.NewCenter(vbox)
	this.status = status
}

func (this *fConnectToContainer) init() {
	intro := widget.NewRichTextFromMarkdown(`
### Connect to bot manager!

First, connecting to bot manager is required.
	`)

	this.addr = widget.NewEntry()
	this.addr.SetPlaceHolder("lobbyd address")
	this.addr.Validator = validation.NewRegexp(`^[^\s/$.?#].[^\s]*:[[:digit:]]{4}$`, "invalid URL")

	button := &widget.Button{
		Text:       "Connect",
		Importance: widget.HighImportance,
		Icon:       theme.ConfirmIcon(),
		OnTapped: func() {
			GMainWin.connectToBotm()
		},
	}

	resetButton := &widget.Button{
		Text:       "Reset To Default",
		Importance: widget.MediumImportance,
		Icon:       theme.ViewRefreshIcon(),
		OnTapped: func() {
			this.resetToDefault()
		},
	}

	form := &widget.Form{
		Items: []*widget.FormItem{
			{Text: "Address of bot manager", Widget: this.addr, HintText: "URL root of bot manager"},
		},
	}

	form.SetOnValidationChanged(func(err error) {
		if err == nil {
			button.Enable()
		} else {
			button.Disable()
		}
	})

	this.container = container.NewVBox(intro, widget.NewSeparator(), layout.NewSpacer(), form,
		layout.NewSpacer(), container.NewGridWithColumns(2, button, resetButton))

	this.resetToDefault()
}

func (this *fConnectToContainer) resetToDefault() {
	this.addr.SetText(gconf.BotmConnectAddr)
}
