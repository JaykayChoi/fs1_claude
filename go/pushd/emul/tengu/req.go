package tengu

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/c2p"
	"fs1/proto/c2pf"
	"fs1/proto/p2c"
	"fs1/pushd/route/chat"
)

func (this *FTengu) Status() {
	packet := &c2p.FStatus{}

	this.Request("/chat/status", packet, this.onStatus)
}

func (this *FTengu) Fetch(idx int) error {
	packet := &c2p.FFetch{
		ReqTime: int64(idx),
	}

	for {
		old := this.store.SendFetchCnt.Load()
		new := old + 1
		if this.store.SendFetchCnt.CompareAndSwap(old, new) {
			break
		}
	}

	return this.RequestThreadSafe("/chat/fetch", packet, func(body []byte) error {
		retRacket := &p2c.FFetch{}
		if err := json.Unmarshal(body, retRacket); err != nil {
			return err
		}

		logStr := ""
		for _, event := range retRacket.Events {
			if event.Category == cms.PushdCategoryControl && event.Type == int8(cms.ControlEventTypeFetchCanceled) {
				logStr += "canceled\n"
				continue
			}
			if event.Category == cms.PushdCategoryControl && event.Type == int8(cms.ControlEventTypeFetchTimeout) {
				logStr += "timeout\n"
				continue
			}
			this.store.AddRecvMessage(event.Msg.Payload)
			logStr += event.Msg.Payload
		}
		zapper.Debug("on fetch", "evts", logStr)

		for {
			old := this.store.RecvFetchCnt.Load()
			new := old + 1
			if this.store.RecvFetchCnt.CompareAndSwap(old, new) {
				break
			}
		}

		return nil
	})
}

// Msg sends a chat message to the given channel.
// 패킷 구조: c2p.FMessage { ChanId, Msg string } 인데 Msg 필드는 클라 원문이 아니라
// chat.FClientMsg 를 JSON 으로 한 번 더 감싼 봉투. (서버 측 handleMsg 가 다시 디코드함.)
// FS1: 레거시 c2p.FMsg → 현재 c2p.FMessage 로 rename.
func (this *FTengu) Msg(chanId cms.FChannelId, m string) {
	packet := &c2p.FMessage{
		ChanId: chanId,
	}

	clientMsg := &chat.FClientMsg{
		Msg: m,
	}
	payload, _ := json.Marshal(clientMsg)
	packet.Msg = string(payload)

	this.Request("/chat/msg", packet, this.onSendMsg)
}

func (this *FTengu) Channels(all bool) {
	packet := &c2p.FChannels{
		All: all,
	}

	this.Request("/chat/channels", packet, this.onChannels)
}

func (this *FTengu) Join(chanId cms.FChannelId) {
	packet := &c2p.FJoin{
		ChanId: chanId,
	}

	this.Request("/chat/join", packet, this.onJoin)
}

func (this *FTengu) Leave(chanId cms.FChannelId) {
	packet := &c2p.FLeave{
		ChanId: chanId,
	}

	this.Request("/chat/leave", packet, this.onLeave)
}

func (this *FTengu) ReadPreference(userId cms.FUserId) {
	packet := &c2pf.FRead{}
	this.Request("/preference/read", packet, this.onReadPreference)
}

func (this *FTengu) WritePreference(userId cms.FUserId, preference string) {
	packet := &c2pf.FWrite{
		Preference: preference,
	}
	this.Request("/preference/write", packet, this.onWritePreference)
}

func (this *FTengu) DeletePreference(userId cms.FUserId) {
	packet := &c2pf.FDelete{}
	this.Request("/preference/delete", packet, this.onDeletePreference)
}
