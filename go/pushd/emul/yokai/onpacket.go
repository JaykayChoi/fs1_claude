package yokai

import (
	"encoding/json"
	// FS1: cms.ChatCategory 사용 라인 주석되어 unused. 복원 시 주석 해제.
	// "fs1/cms"
	"fs1/proto/p2l"
	"fs1/pushd/hub"
)

func (this *FYokai) onRegisterUser() error {
	packet := &p2l.FRegisterUser{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}

func (this *FYokai) onUnregisterUser() error {
	packet := &p2l.FUnregisterUser{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}

func (this *FYokai) onCreateChannel() error {
	packet := &p2l.FCreateChannel{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	channel := &hub.FChatChannelEx{
		FChatChannel: packet.ChatChannel,
		// FS1: ChatCategoryRow 필드 + cms.ChatCategory 맵 + co.FChatChannel.ChatCategoryNo 모두 미정의. 복원 시 주석 해제.
		// ChatCategoryRow: cms.ChatCategory[packet.ChatChannel.ChatCategoryNo],
	}

	this.Store().AddChannel(channel)

	return nil
}

func (this *FYokai) onDeleteChannel() error {
	packet := &p2l.FDeleteChannel{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	this.Store().DeleteChannelById(packet.ChanId)

	return nil
}
