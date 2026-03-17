package man

import (
	"fs1/botm/bot"
	"fs1/botm/genv"
)

type FBotListEntry struct {
	Name string
	genv.FBotSummary
	LastPacket genv.FPacketStat
}

type fSummary struct {
	entries []*genv.FBotSummary
}

func (this *FManager) ListBots() []*FBotListEntry {
	this.mu.RLock()
	defer this.mu.RUnlock()

	if this.bots == nil {
		return nil
	}

	out := make([]*FBotListEntry, this.CountBots())

	for i := 0; i < this.CountBots(); i++ {
		out[i] = &FBotListEntry{
			Name: this.bots[i].Name(),
		}
		this.summary.load(i, &out[i].FBotSummary)
		this.packetReport.loadLastPacket(i, &out[i].LastPacket)
	}

	return out
}

func (this *FManager) UpdateSummary(index int, summary *genv.FBotSummary) {
	this.mu.Lock()
	defer this.mu.Unlock()
	this.summary.update(index, summary)
}

func (this *fSummary) init(bot *bot.FBot) {
	this.entries[bot.Index()] = &genv.FBotSummary{
		State: bot.State(),
	}
}

func (this *fSummary) update(index int, src *genv.FBotSummary) {
	dst := this.entries[index]
	copyBotSummary(src, dst)
}

func (this *fSummary) load(index int, dst *genv.FBotSummary) {
	src := this.entries[index]
	copyBotSummary(src, dst)
}

func newSummary(count int) *fSummary {
	return &fSummary{
		entries: make([]*genv.FBotSummary, count),
	}
}

func copyBotSummary(src *genv.FBotSummary, dst *genv.FBotSummary) {
	dst.AccountId = src.AccountId
	dst.SessionId = src.SessionId
	dst.State = src.State
	dst.Err = src.Err
}
