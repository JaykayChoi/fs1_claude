package yokai

import (
	"fs1/cms"
	"fs1/proto/l2p"
	"fs1/pushd/emul"
)

func (this *FYokai) RegisterUser(accountName string, sessionId uint64, userId cms.FUserId) {
	s := &emul.FEmulSession{
		UserId:   userId,
		UserName: accountName,
		SessonId: sessionId,
	}

	this.Store().AddSession(s)

	packet := &l2p.FRegisterUser{
		UserId:    s.UserId,
		SessionId: s.SessonId,
		UserName:  s.UserName,
	}

	this.Request("/register", packet, this.onRegisterUser)
}

func (this *FYokai) UnregisterUser(sessionId uint64) {
	packet := &l2p.FUnregisterUser{
		SessionId: sessionId,
	}
	this.Request("/unregister", packet, this.onUnregisterUser)
}

func (this *FYokai) CreateChannel(chanName string) {
	packet := &l2p.FCreateChannel{
		ChanName: chanName,
	}

	this.Request("/createChannel", packet, this.onCreateChannel)
}

func (this *FYokai) DeleteChannel(chanId cms.FChannelId) {
	packet := &l2p.FDeleteChannel{
		ChanId: chanId,
	}

	this.Request("/deleteChannel", packet, this.onDeleteChannel)
}
