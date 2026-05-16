package tengu

import (
	"encoding/json"
	"fmt"
	// FS1: cms.ChatCategory 사용 라인 모두 주석되어 unused. 복원 시 주석 해제.
	// "fs1/cms"
	"fs1/proto/p2c"
	"fs1/proto/pf2c"
	"fs1/pushd/hub"
)

func (this *FTengu) onStatus() error {
	packet := &p2c.FStatus{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	for _, channel := range packet.Channels {
		temp := &hub.FChatChannelEx{
			FChatChannel: channel,
			// FS1: ChatCategoryRow 필드 + cms.ChatCategory 맵 + co.FChatChannel.ChatCategoryNo 모두 미정의. 복원 시 주석 해제.
			// ChatCategoryRow: cms.ChatCategory[channel.ChatCategoryNo],
		}
		this.store.AddChannel(temp)
	}

	return nil
}

func (this *FTengu) onSendMsg() error {
	return nil
}

func (this *FTengu) onChannels() error {
	packet := &p2c.FChannels{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	// 서버가 반환한 채널 목록을 클라 store 에 적재 — GetChannelByName lookup 가능해짐.
	// FS1: ChatCategoryRow 는 proto 에 ChatCategoryNo 가 없어 클라 측에서 역추적 불가 → 빈 상태로 유지.
	// 서버 측 (FChatChannelEx) 만이 ChatCategoryRow 를 알고 있다.
	for _, channel := range packet.ChannelList {
		c := &hub.FChatChannelEx{
			FChatChannel: channel,
		}
		this.store.AddChannel(c)
	}

	return nil
}

func (this *FTengu) onJoin() error {
	packet := &p2c.FJoin{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}

func (this *FTengu) onLeave() error {
	packet := &p2c.FLeave{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}

func (this *FTengu) onReadPreference() error {
	packet := &pf2c.FRead{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	this.store.Preference = packet.Preference
	if len(packet.Preference) > 0 && packet.LastModifiedInSec == 0 {
		return fmt.Errorf("LastModifiedInSec must be greater than zero.")
	}

	return nil
}

func (this *FTengu) onWritePreference() error {
	packet := &pf2c.FWrite{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}

func (this *FTengu) onDeletePreference() error {
	packet := &pf2c.FDelete{}
	if err := json.Unmarshal(this.LastRes.Body, packet); err != nil {
		return err
	}

	return nil
}
