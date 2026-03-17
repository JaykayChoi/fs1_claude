package man

import (
	"fs1/botm/cmd"
	"fs1/botm/genv"
)

func (this *FManager) GetBot(index int) *genv.FBotDetail {
	this.mu.RLock()

	if this.bots == nil {
		return nil
	}

	if index < 0 || index >= this.CountBots() {
		return nil
	}

	resCh := make(chan any)
	defer close(resCh)

	ca := cmd.Detail(resCh)
	ok := this.bots[index].PostCmd(ca)
	this.mu.RUnlock()

	if !ok {
		return nil
	}

	res := <-resCh
	detail := res.(*genv.FBotDetail)
	return detail
}
