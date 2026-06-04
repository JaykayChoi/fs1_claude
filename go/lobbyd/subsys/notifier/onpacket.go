package notifier

import (
	"encoding/json"
	"errors"
	"fmt"
	"fs1/common/zapper"
	"fs1/proto/p2l"
)

var GErrForbiddenName = errors.New("Name contains forbidden word.")

func onRegisterUser(body []byte) error {
	packet := &p2l.FRegisterUser{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("RegisterUser success", "UserId", int(packet.UserId),
		"SessionId", fmt.Sprintf("%d", packet.SessionId))

	return nil
}

func onUnegisterUser(body []byte) error {
	packet := &p2l.FUnregisterUser{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("UnregisterUser success", "SessionId", fmt.Sprintf("%d", packet.SessionId))

	return nil
}

func onChangeProfile(body []byte) error {
	packet := &p2l.FChangeProfile{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("ChangeProfile success", "UserId", int(packet.UserId), "SessionId", packet.SessionId)

	return nil
}

func onJoinGuildChannel(body []byte) error {
	packet := &p2l.FJoinGuildChannel{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("JoinGuildChannel success", "UserId", int(packet.UserId), "GuildId", packet.GuildId)

	return nil
}

func onLeaveGuildChannel(body []byte) error {
	packet := &p2l.FLeaveGuildChannel{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("LeaveGuildChannel success", "UserId", int(packet.UserId), "GuildId", packet.GuildId)

	return nil
}

func onForbidden(body []byte) error {
	packet := &p2l.FCheckForbiddenName{}

	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("NameCheck", "Passed", packet.Passed)

	if !packet.Passed {
		return GErrForbiddenName
	}

	return nil
}

func onSystemMsg(body []byte) error {
	packet := &p2l.FSystemMsg{}

	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("SystemMsg success", "msg", packet.Msg)

	return nil
}

func onPersonalMsg(body []byte) error {
	packet := &p2l.FPersonalMsg{}

	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("PersonalMsg success", "msg", packet.Msg)

	return nil
}
