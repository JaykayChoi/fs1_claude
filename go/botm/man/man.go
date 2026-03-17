package man

import (
	"fmt"
	"fs1/botm/bot"
	"fs1/botm/cmd"
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"fs1/botm/kaiju"
	"fs1/common/zapper"
	"fs1/proto/botco"
	"net/http"
	"sync"
	"time"
)

type FManager struct {
	mu            sync.RWMutex
	isRunningBots bool
	startFlags    botco.FStartFlags
	bots          []*bot.FBot
	wg            sync.WaitGroup
	summary       *fSummary
	packetReport  *fPacketReport
}

var GMan *FManager

func Init() {
	GMan = &FManager{
		startFlags: botco.FStartFlags{
			Addr:   gconf.LobbydAddr,
			Prefix: gconf.BotPrefix,
			Count:  int32(gconf.BotCount),
		},
	}

	genv.GMan = GMan
	kaiju.Init(gconf.HeaderSessionIdKey)
}

func Terminate() {
	GMan.StopBots()
}

func (this *FManager) IsRunningBots() bool {
	this.mu.Lock()
	defer this.mu.Unlock()
	return this.isRunningBots
}

func (this *FManager) StartBots(flags *botco.FStartFlags) error {
	this.mu.Lock()
	defer this.mu.Unlock()

	if this.isRunningBots {
		return fmt.Errorf("already running")
	}
	this.isRunningBots = true

	if flags != nil {
		this.startFlags = *flags
	}

	this.bots = make([]*bot.FBot, this.startFlags.Count)
	this.summary = newSummary(this.CountBots())
	this.packetReport = newPacketReport(this.CountBots())

	var client *http.Client
	if gconf.BotShouldShareHttpClient {
		client = &http.Client{}
	}

	this.wg.Add(len(this.bots))
	for i := 0; i < this.CountBots(); i++ {
		this.bots[i] = bot.New(&bot.FConfig{
			Index:   i,
			Prefix:  this.startFlags.Prefix,
			BaseUrl: "http://" + this.startFlags.Addr,
			Client:  client,
			Wg:      &this.wg,
		})

		this.summary.init(this.bots[i])

		go this.bots[i].Run()
	}

	ca := cmd.Enter()
	this.fireCmd(ca)

	zapper.Info("Start", "Flags", this.startFlags)

	return nil
}

func (this *FManager) StopBots() {
	this.mu.Lock()
	defer this.mu.Unlock()

	if !this.isRunningBots {
		zapper.Info("Stop", "Bots", this.CountBots())
		return
	}

	quit := cmd.Quit()
	this.fireCmd(quit)

	this.wg.Wait()

	zapper.Info("Stop", "Bots", this.CountBots(), "Elasped", time.Now().Sub(quit.IssuedTime))
	this.isRunningBots = false
	this.bots = nil
}

func (this *FManager) CountBots() int {
	return len(this.bots)
}

func (this *FManager) fireCmd(ca *cmd.FCmdWithArgs) {
	for i := 0; i < this.CountBots(); i++ {
		this.bots[i].PostCmd(ca)
	}
}
