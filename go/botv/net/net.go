package net

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"fs1/botv/genv"
	"fs1/proto/botco"
	"fs1/proto/botm2v"
	"fs1/proto/botv2m"
	"net/http"

	"github.com/shirou/gopsutil/v4/host"
)

type FClient struct {
	raw           *http.Client
	header        map[string]string
	sessionId     uint64
	serverInfo    botco.FServer
	isRunningBots bool
	isAuthorized  bool
	startFlags    botco.FStartFlags
	botmAddr      string

	bots           []botco.FBotSummary
	botStateCounts []botco.FBotStateCount
	packets        []botco.FPacketStat
	botDetail      *botm2v.FGetBot
}

type fRes struct {
	raw  *http.Response
	body []byte
	err  error
}

var gClient *FClient

var gCommonHeader map[string]string = map[string]string{
	"Content-Type":    "application/json",
	"Accept-Encoding": "gzip",
}

func Init() {
	gClient = &FClient{
		raw:    &http.Client{},
		header: gCommonHeader,
	}

	genv.GNetClient = gClient
}

func (this *FClient) IsRunningBots() bool {
	return this.isRunningBots
}

func (this *FClient) ServerInfo() *botco.FServer {
	return &this.serverInfo
}

func (this *FClient) IsAuthorized() bool {
	return this.isAuthorized
}

func (this *FClient) StartFlags() *botco.FStartFlags {
	return &this.startFlags
}

func (this *FClient) Summary() []botco.FBotSummary {
	return this.bots
}

func (this *FClient) PacketStats() []botco.FPacketStat {
	return this.packets
}

func (this *FClient) BotStateCounts() []botco.FBotStateCount {
	return this.botStateCounts
}

func (this *FClient) BotDetail() *botm2v.FGetBot {
	return this.botDetail
}

func (this *FClient) Login(addr string) error {
	this.botmAddr = addr
	hinfo, _ := host.Info()

	packet := &botv2m.FLogin{
		Client: botco.FClient{
			V2MVersion: botv2m.ProtocolVersion,
			M2VVersion: botm2v.ProtocolVersion,
			Hostname:   hinfo.Hostname,
			Platform:   hinfo.Platform,
		},
	}

	return this.request("/login", packet, this.onLogin)
}

func (this *FClient) Logout() error {
	packet := &botv2m.FLogout{}
	return this.request("/logout", packet, this.onLogout)
}

func (this *FClient) GetStartFlags() error {
	packet := &botv2m.FGetStartFlags{}
	return this.request("/api/getStartFlags", packet, this.onGetStartFlags)
}

func (this *FClient) Start(flags *botco.FStartFlags) error {
	packet := &botv2m.FStart{
		Flags: *flags,
	}
	this.startFlags = *flags
	return this.request("/api/start", packet, this.onStart)
}

func (this *FClient) Stop() error {
	packet := &botv2m.FStop{}
	return this.request("/api/stop", packet, this.onStop)
}

func (this *FClient) ListBots() error {
	packet := &botv2m.FListBots{}
	return this.request("/api/listBots", packet, this.onListBots)
}

func (this *FClient) ListPackets() error {
	packet := &botv2m.FListPackets{}
	return this.request("/api/listPackets", packet, this.onListPackets)
}

func (this *FClient) GetBot(index int) error {
	packet := &botv2m.FGetBot{
		Index: int32(index),
	}
	return this.request("/api/getBot", packet, this.onGetBot)
}

func (this *FClient) request(path string, obj any, handler func([]byte) error) error {
	url := fmt.Sprintf("http://%s%s", this.botmAddr, path)

	out, err := json.Marshal(obj)
	if err != nil {
		return fmt.Errorf("%s json.Marshal failed: %w", url, err)
	}

	req, err := http.NewRequest("POST", url, bytes.NewBuffer(out))
	if err != nil {
		return fmt.Errorf("%s http.NewRequest failed: %w", url, err)
	}

	for k, v := range this.header {
		req.Header.Set(k, v)
	}

	res := this.procRes(this.raw.Do(req))
	if res.err != nil {
		return fmt.Errorf("%s: %w", url, res.err)
	}

	if err = handler(res.body); err != nil {
		return fmt.Errorf("%s: %w", url, err)
	}

	return nil
}

func (this *FClient) procRes(res *http.Response, err error) *fRes {
	myRes := &fRes{raw: res, err: err}
	if err != nil {
		return myRes
	}

	if res == nil {
		myRes.err = fmt.Errorf("response is nil")
		return myRes
	}

	defer res.Body.Close()
	if myRes.body, err = io.ReadAll(res.Body); err != nil {
		myRes.err = fmt.Errorf("io.ReadAll failed: %w", err)
		return myRes
	}

	if res.StatusCode == http.StatusOK {
		return myRes
	}

	if res.StatusCode != http.StatusBadRequest {
		myRes.err = fmt.Errorf("status code: %d", res.StatusCode)
		return myRes
	}

	m2vError := &botm2v.FError{}
	if err = json.Unmarshal(myRes.body, m2vError); err != nil {
		myRes.err = fmt.Errorf("%d: cannot unmarshal error: %w", res.StatusCode, err)
		return myRes
	}

	myRes.err = fmt.Errorf("%d: %s", res.StatusCode, m2vError.Msg)
	return myRes
}
