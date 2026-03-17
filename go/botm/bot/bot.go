package bot

import (
	"fmt"
	"fs1/botm/cmd"
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"net/http"
	"sync"
	"time"
)

type FBot struct {
	index int
	name  string // dev account, password and nickname are the same as this
	kj    *kaiju.FKaiju
	wg    *sync.WaitGroup
	cmdCh chan *cmd.FCmdWithArgs

	accountId cms.FAccountId
	sessionId uint64
	state     genv.EBotState
	err       *FError

	// tick related
	tickNow           time.Time
	pingAfter         time.Duration // 0 means no ping
	pingInterval      time.Duration
	advTick           *fAdvTick
	sbAfter           time.Duration // summon boss in adv
	isHunting         bool
	huntAfter         time.Duration
	createTalentAfter time.Duration
	equipAfter        time.Duration
	summonWasAfter    time.Duration

	// stats
	summary           *genv.FBotSummary
	pingStats         *container.FCircularBuffer[float64]
	pingReportCounter int
	packetHistory     *container.FCircularBuffer[*genv.FPacketStat]
}

type FConfig struct {
	Index   int
	Prefix  string
	BaseUrl string
	Client  *http.Client
	Wg      *sync.WaitGroup
}

func New(config *FConfig) *FBot {
	client := config.Client
	if client == nil {
		client = &http.Client{}
	}

	bot := &FBot{
		index:         config.Index,
		name:          fmt.Sprintf("%s%04d", config.Prefix, config.Index),
		cmdCh:         make(chan *cmd.FCmdWithArgs, 1),
		wg:            config.Wg,
		state:         genv.StateCreated,
		summary:       &genv.FBotSummary{},
		pingStats:     container.NewCircularBuffer[float64](gconf.PingSamples),
		packetHistory: container.NewCircularBuffer[*genv.FPacketStat](gconf.BotMaxPacketHistory),
	}

	kConfig := &kaiju.FConfig{
		BaseUrl:    config.BaseUrl,
		HttpClient: client,
		Owner:      bot,
	}

	bot.kj = kaiju.New(kConfig)

	return bot
}

func (this *FBot) Index() int {
	return this.index
}

func (this *FBot) Name() string {
	return this.name
}

func (this *FBot) State() genv.EBotState {
	return this.state
}

func (this *FBot) Run() {
	defer this.wg.Done()

	this.tickNow = time.Now()
	ticker := time.NewTicker(gconf.BotTickInterval)
	defer ticker.Stop()

	for {
		select {
		case <-ticker.C:
			this.tick(time.Now())

		case ca := <-this.cmdCh:
			if ca.Cmd == cmd.CmdQuit {
				return
			}
			if this.state == genv.StateError {
				continue
			}
			err := this.runCmd(ca)
			if err != nil {
				this.raise("Command failed", err)
			}
		}
	}
}

func (this *FBot) PostCmd(cmd *cmd.FCmdWithArgs) bool {
	select {
	case this.cmdCh <- cmd:
		return true
	default:
		return false
	}
}

func (this *FBot) reportSummary() {
	this.summary.AccountId = this.accountId
	this.summary.SessionId = this.sessionId
	this.summary.State = this.state
	this.summary.Err = this.err

	genv.GMan.UpdateSummary(this.index, this.summary)
}

func (this *FBot) runCmd(ca *cmd.FCmdWithArgs) *FError {
	switch ca.Cmd {
	case cmd.CmdEnter:
		return this.enter()
	case cmd.CmdDetail:
		ca.ResCh <- this.getDetail()
		return nil
	}

	return newFatalError(fmt.Errorf("unhandled: %s", ca.Cmd))
}

func (this *FBot) try(reqFn func()) error {
	var tempDelay time.Duration
	var totalDelay time.Duration

	for {
		reqFn()
		err := this.kj.GetLastErr()
		if err == nil {
			break
		}

		if totalDelay > gconf.BotMaxRetrySleep {
			return err
		}

		_, ok := err.(kaiju.FNetworkError)
		if !ok {
			return err
		}

		if tempDelay == 0 {
			tempDelay = 5 * time.Millisecond
		} else {
			tempDelay *= 2
		}
		if max := 1 * time.Second; tempDelay > max {
			tempDelay = max
		}
		totalDelay += tempDelay
		time.Sleep(tempDelay)
	}

	if totalDelay > 0 {
		this.debug("Retry success", "Bot", this.name, "TotalSleep", totalDelay)
	}

	return nil
}

func (this *FBot) raise(msg string, err *FError) {
	this.error(msg, "Error", err)

	this.err = err
	if err.isFatal {
		this.state = genv.StateError
	}

	this.reportSummary()
}

func (this *FBot) canLog() bool {
	index := gconf.LogBotIndex.Load()
	return index < 0 || index == int32(this.index)
}

func (this *FBot) addDefaultLog(keysAndValues []interface{}) []interface{} {
	keysAndValues = append(keysAndValues, "Name", this.name)
	return keysAndValues
}

func (this *FBot) debug(msg string, keysAndValues ...interface{}) {
	if !this.canLog() {
		return
	}

	kvs := this.addDefaultLog(keysAndValues)
	zapper.Debug(msg, kvs...)
}

func (this *FBot) info(msg string, keysAndValues ...interface{}) {
	if !this.canLog() {
		return
	}

	kvs := this.addDefaultLog(keysAndValues)
	zapper.Info(msg, kvs...)
}

func (this *FBot) warn(msg string, keysAndValues ...interface{}) {
	if !this.canLog() {
		return
	}

	kvs := this.addDefaultLog(keysAndValues)
	zapper.Warn(msg, kvs...)
}

func (this *FBot) error(msg string, keysAndValues ...interface{}) {
	if !this.canLog() {
		return
	}

	kvs := this.addDefaultLog(keysAndValues)
	zapper.Error(msg, kvs...)
}
