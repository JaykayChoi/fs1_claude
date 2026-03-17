package ctrl

import (
	"fmt"
	"fs1/botv/gconf"
	"fs1/botv/genv"
	"fs1/botv/ui"
	"fs1/common/zapper"
	"fs1/proto/botco"
	"sync"
	"sync/atomic"
	"time"
)

var gClient genv.INetClient
var gWin *ui.FMainWindow

type FController struct {
	isTerminating atomic.Bool
	runningWg     sync.WaitGroup
	botmAddr      string
}

func NewController() *FController {
	return &FController{}
}

func (this *FController) Terminate() {
	this.isTerminating.Store(true)
	this.runningWg.Wait()

	if gClient == nil || !gClient.IsAuthorized() {
		return
	}

	if err := gClient.Logout(); err != nil {
		zapper.Warn("Logout failed", "Error", err)
	}
}

func (this *FController) OnRun(addr string) {
	gClient = genv.GNetClient
	gWin = ui.GMainWin

	if !this.preUiCallback() {
		return
	}

	this.botmAddr = addr

	go func() {
		defer this.postUiCallback()
		this.load()
	}()
}

func (this *FController) OnStartBots(flags *botco.FStartFlags) {
	if !this.preUiCallback() {
		return
	}

	defer this.postUiCallback()

	if err := gClient.Start(flags); err != nil {
		gWin.PopupError(err, ui.ExitToStartFlags)
		return
	}

	this.summary()
}

func (this *FController) OnStopBots() {
	if !this.preUiCallback() {
		return
	}

	defer this.postUiCallback()

	if err := gClient.Stop(); err != nil {
		gWin.PopupError(err, ui.ExitToCurrent)
		return
	}

	gWin.PopupInfo("Bots stopped successfully", ui.ExitToStartFlags)
}

func (this *FController) OnSummary() {
	if !this.preUiCallback() {
		return
	}

	defer this.postUiCallback()

	this.summary()
}

func (this *FController) OnPacketStats() {
	if !this.preUiCallback() {
		return
	}

	defer this.postUiCallback()

	if err := gClient.ListPackets(); err != nil {
		gWin.PopupError(err, ui.ExitToConnectTo)
		return
	}

	gWin.ShowDashboardPacket()
}

func (this *FController) OnGetBot(index int) {
	if !this.preUiCallback() {
		return
	}

	defer this.postUiCallback()

	if err := gClient.GetBot(index); err != nil {
		gWin.PopupError(err, ui.ExitToConnectTo)
		return
	}

	gWin.ShowDashboardBot()
}

func (this *FController) preUiCallback() bool {
	this.runningWg.Add(1)
	if this.isTerminating.Load() {
		this.runningWg.Done()
		return false
	}
	return true
}

func (this *FController) postUiCallback() {
	this.runningWg.Done()
}

func (this *FController) load() {
	time.Sleep(gconf.LoginStepDelay)

	if err := gClient.Login(this.botmAddr); err != nil {
		gWin.PopupError(err, ui.ExitToConnectTo)
		return
	}

	gWin.SetConnectingStatus("Login success, retrieving data...")
	time.Sleep(gconf.LoginStepDelay)

	if err := gClient.GetStartFlags(); err != nil {
		gWin.SetConnectingStatus(fmt.Sprintf("Getting start flags from server: %v", err))
		return
	}

	if gClient.IsRunningBots() {
		this.summary()
		return
	}

	gWin.SetConnectingStatus("Retrieving data success!")
	time.Sleep(gconf.LoginStepDelay)

	gWin.ShowStartFlags()
}

func (this *FController) summary() {
	if err := gClient.ListBots(); err != nil {
		gWin.PopupError(err, ui.ExitToConnectTo)
		return
	}

	gWin.ShowDashboardSummary()
}
