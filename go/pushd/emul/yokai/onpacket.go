package yokai

import (
	"encoding/json"
	"fs1/cms"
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
		FChatChannel:    packet.ChatChannel,
		ChatCategoryRow: cms.ChatCategory[packet.ChatChannel.ChatCategoryNo],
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
