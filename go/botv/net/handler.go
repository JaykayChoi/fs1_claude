package net

import (
	"encoding/json"
	"fs1/botv/gconf"
	"fs1/common/zapper"
	"fs1/proto/botm2v"
	"strconv"
)

func (this *FClient) onLogin(body []byte) error {
	packet := &botm2v.FLogin{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	if sessionId, err := strconv.ParseUint(packet.SessionId, 10, 64); err != nil {
		return err
	} else {
		this.sessionId = sessionId
	}

	this.serverInfo = packet.Server
	this.isRunningBots = packet.Running
	this.header[gconf.HeaderSessionIdKey] = packet.SessionId
	this.isAuthorized = true

	zapper.Info("Login success", "SessionId", packet.SessionId, "Running", packet.Running,
		"Server", packet.Server)

	return nil
}

func (this *FClient) onLogout(body []byte) error {
	packet := &botm2v.FLogout{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Info("Logout success", "Status", packet.Status)

	this.isAuthorized = false

	return nil
}

func (this *FClient) onGetStartFlags(body []byte) error {
	packet := &botm2v.FGetStartFlags{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	this.startFlags = packet.Flags

	zapper.Debug("GetStartFlags", "Flags", packet.Flags)

	return nil
}

func (this *FClient) onStart(body []byte) error {
	packet := &botm2v.FStart{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("Start success")

	return nil
}

func (this *FClient) onStop(body []byte) error {
	packet := &botm2v.FStop{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	zapper.Debug("Stop success")

	return nil
}

func (this *FClient) onListBots(body []byte) error {
	packet := &botm2v.FListBots{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	this.bots = packet.Bots
	this.botStateCounts = packet.States
	zapper.Debug("ListBots", "Bots", len(packet.Bots), "States", len(packet.States))

	return nil
}

func (this *FClient) onListPackets(body []byte) error {
	packet := &botm2v.FListPackets{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	this.packets = packet.Packets
	zapper.Debug("ListPackets", "Packets", len(packet.Packets))

	return nil
}

func (this *FClient) onGetBot(body []byte) error {
	packet := &botm2v.FGetBot{}
	if err := json.Unmarshal(body, packet); err != nil {
		return err
	}

	this.botDetail = packet
	zapper.Debug("GetBot", "Name", packet.Name, "PacketHistory", len(packet.PacketHistory))

	return nil
}
