package bot

import (
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"time"
)

func (this *FBot) enter() *FError {
	delay := gconf.BotLoginInterval * time.Duration(this.index)
	this.debug("Login delay", "Delay", delay)
	if delay > 0 {
		time.Sleep(delay)
	}

	err := this.try(func() { this.kj.DevLogin(this.name, this.name) })
	if err != nil {
		return newFatalError(err)
	}

	this.initAfterLogin()

	if len(this.kj.Nickname()) == 0 {
		err := this.try(func() { this.kj.RegisterNickname(this.name) })
		if err != nil {
			return newFatalError(err)
		}
	}

	err = this.try(func() { this.kj.ReqStatus() })
	if err != nil {
		return newFatalError(err)
	}

	this.debug("Entered")

	this.initAfterEnter()
	return nil
}

func (this *FBot) initAfterLogin() {
	this.accountId = this.kj.AccountId()
	this.sessionId = this.kj.SessionId()
	this.state = genv.StateLogin
	this.reportSummary()
}

func (this *FBot) initAfterEnter() {
	this.initTick()

	this.state = genv.StateEntered
	this.reportSummary()
}
