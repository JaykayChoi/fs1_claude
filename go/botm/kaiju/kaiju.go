package kaiju

import (
	"bytes"
	"compress/gzip"
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"io"
	"maps"
	"net/http"
	"time"

	"github.com/google/uuid"
)

type IHttpClient interface {
	Do(req *http.Request) (*http.Response, error)
}

type IOwner interface {
	OnReqStat(stat *FReqStat)
}

type FNetworkError struct {
	error
}

type FConfig struct {
	BaseUrl    string
	HttpClient IHttpClient
	DeviceId   string // if empty, will be generated
	Owner      IOwner // can be nil
}

type FLastRes struct {
	err        error
	statusCode int
	Error      *co.FError
	body       []byte
}

type FPingStat struct {
	PingTime       time.Time
	Latency        time.Duration
	ServerPongTime time.Time
}

type FReqStat struct {
	Packet  c2l.EC2lType
	ReqTime time.Time
	Latency time.Duration
	Err     error
}

type FKaiju struct {
	// http
	baseUrl    string
	httpClient IHttpClient
	lastRes    FLastRes
	header     map[string]string

	// register chat — ReqRegisterChat 응답에서 set. pushdUrlSet 가 false 면
	// 아직 호출 안 됨 (PushdUrl() 의 (string, bool) 반환으로 caller 가 구분).
	pushdUrl    string
	pushdUrlSet bool

	// lastPushdEvents — 가장 최근 ReqFetchPushd 가 pushd chat 서비스의 /fetch
	// long-poll 로 수신한 push 이벤트(채팅 / 게임이벤트 / 컨트롤). 통합 테스트가
	// pushd per-user RPC 전달을 봇 수신 측에서 검증할 때 사용.
	lastPushdEvents []co.FPushdEvent

	// account
	loginClient       co.FLoginClient
	devAccount        string
	devPassword       string
	sessionId         uint64
	accountId         cms.FAccountId
	userId            cms.FUserId
	isAccountCreated  bool
	cfgSessionTimeout time.Duration
	lastVerified      *l2c.FVerify
	loginTime         time.Time
	// lastPingSentTime is stamped right before each /ping POST and consumed
	// by onPong to compute round-trip latency. Previously kaiju echoed the
	// timestamp through Pong.ClientUnixSec, but that field was removed from the
	// protocol because the production client doesn't need server-side echo
	// for its GameClock diff calculation.
	lastPingSentTime time.Time
	lastPingStat     *FPingStat
	email            string
	accessToken      string

	// game data
	store              *genv.FStore
	summonResetCounter int32
	lastL2cPacket      l2c.IPacket

	owner IOwner
}

var gCommonHeader map[string]string = map[string]string{
	"Content-Type":    "application/json",
	"Accept-Encoding": "gzip",
}

var gHeaderSessionIdKey string
var gTimeZoneUtcOffsetInSec int32

func Init(headerSessionIdKey string) {
	if err := gconf.InitAfterCmsForBot(); err != nil {
		zapper.Fatal("Cannot initialize lobbyd gconf after cms", "Error", err)
	}

	gHeaderSessionIdKey = headerSessionIdKey

	t := time.Now()
	_, offset := t.Zone()
	gTimeZoneUtcOffsetInSec = int32(offset)
}

func New(config *FConfig) *FKaiju {
	deviceId := config.DeviceId
	if len(deviceId) == 0 {
		deviceId = uuid.NewString()
	}

	return &FKaiju{
		baseUrl:    config.BaseUrl,
		httpClient: config.HttpClient,
		header:     maps.Clone(gCommonHeader),
		loginClient: co.FLoginClient{
			C2LVersion: c2l.ProtocolVersion,
			L2CVersion: l2c.ProtocolVersion,
			Platform:   "Bot",
			DeviceId:   deviceId,
			AppVersion: num.ToVersionString(&gconf.RequiredVersions[cms.ClientPlatformBot]),
		},
		owner: config.Owner,
	}
}

func (this *FKaiju) SessionId() uint64 {
	return this.sessionId
}

func (this *FKaiju) AccountId() cms.FAccountId {
	return this.accountId
}

func (this *FKaiju) NumAccountId() int {
	return int(this.accountId)
}

func (this *FKaiju) UserId() cms.FUserId {
	return this.userId
}

func (this *FKaiju) NumUserId() int {
	return int(this.userId)
}

func (this *FKaiju) ServerId() cms.FServerId {
	if this.store == nil {
		return 0
	}
	if this.store.User == nil {
		return 0
	}
	return this.store.User.RegServer.ServerId
}

func (this *FKaiju) NumServerId() int {
	return int(this.ServerId())
}

func (this *FKaiju) Email() string {
	return this.email
}

func (this *FKaiju) AccessToken() string {
	return this.accessToken
}

func (this *FKaiju) Client() *genv.FGameClient {
	gameClient := &genv.FGameClient{
		DeviceId: uuid.MustParse(this.loginClient.DeviceId),
	}
	gameClient.Platform.Set(this.loginClient.Platform)
	return gameClient
}

func (this *FKaiju) AccPlayTimeSec() int {
	if this.accountId == cms.AccountIdInvalid {
		return 0
	}

	return int(time.Since(this.loginTime).Seconds())
}

func (this *FKaiju) CanLogItemDiff() bool {
	return false
}

func (this *FKaiju) UrlPath() string {
	return ""
}

func (this *FKaiju) Store() *genv.FStore {
	return this.store
}

func (this *FKaiju) DevAccount() string {
	return this.devAccount
}

func (this *FKaiju) DevPassword() string {
	return this.devPassword
}

func (this *FKaiju) IsAccountCreated() bool {
	return this.isAccountCreated
}

func (this *FKaiju) CfgSessionTimeout() time.Duration {
	return this.cfgSessionTimeout
}

func (this *FKaiju) DeviceId() string {
	return this.loginClient.DeviceId
}

func (this *FKaiju) LastPingStat() *FPingStat {
	return this.lastPingStat
}

func (this *FKaiju) UserProfile() *genv.FUserProfile {
	if this.store == nil {
		return nil
	}

	return &genv.FUserProfile{
		Name:            this.store.User.Name,
		NameChangeCount: this.store.User.NameChangeCount,
	}
}

func (this *FKaiju) Nickname() string {
	if this.store == nil {
		return ""
	}

	return this.store.User.Name
}

func (this *FKaiju) GetUser() *genv.FUser {
	if this.store == nil {
		return nil
	}

	return this.store.User
}

func (this *FKaiju) GetInven() *genv.FInven {
	if this.store == nil {
		return nil
	}

	return this.store.Inven
}

func (this *FKaiju) SummonResetCounter() int32 {
	return this.summonResetCounter
}

func (this *FKaiju) LastVerified() *l2c.FVerify {
	return this.lastVerified
}

func (this *FKaiju) CountItem(no cms.FItemNo) int {
	myInven := this.GetInven()
	if myInven == nil {
		return 0
	}

	ig := myInven.MapByItemNo[no]
	if ig == nil {
		return 0
	}

	return ig.GetAmount()
}

// CloneSession clones the minimum session state needed for parallel requests
// with the same session id. Call after login success.
func (this *FKaiju) CloneSession() *FKaiju {
	store := genv.NewStore()
	store.User = &genv.FUser{
		Name: this.store.User.Name,
	}

	return &FKaiju{
		httpClient:  this.httpClient,
		header:      maps.Clone(this.header),
		loginClient: this.loginClient,
		sessionId:   this.sessionId,
		accountId:   this.accountId,
		userId:      this.userId,
		store:       store,
	}
}

func (this *FKaiju) ContinueOnNoError(nextFn func()) {
	if this.GetLastErr() == nil {
		nextFn()
	}
}

func (this *FKaiju) DevLogin(account, password string) {
	this.devAccount = account
	this.devPassword = password

	packet := &c2l.FDevLogin{
		Account:  account,
		Password: password,
		Client:   this.loginClient,
	}

	this.request("/login/dev", packet, this.onLogin)
}

func (this *FKaiju) VerifySession() {
	packet := &c2l.FVerify{}

	this.request("/secure/verify", packet, this.onVerifySession)
}

func (this *FKaiju) Logout() {
	packet := &c2l.FLogout{}

	this.request("/logout", packet, this.onLogout)
}

func (this *FKaiju) DeleteAccount() {
	packet := &c2l.FDeleteAccount{}

	this.request("/secure/deleteAccount", packet, this.onDeleteAccount)
}

func (this *FKaiju) Ping() {
	packet := &c2l.FPing{
		CurrentUnixSec: cms.FI64Id(time.Now().Unix()),
	}

	// Stamp send time locally so onPong can compute RTT without relying on
	// the server echoing the request timestamp.
	this.lastPingSentTime = time.Now()
	this.request("/ping", packet, this.onPong)
}

func (this *FKaiju) RegisterNickname(name string) {
	packet := &c2l.FRegisterNickname{
		Nickname: name,
	}

	this.request("/secure/user/registerNickname", packet, this.onRegisterNickname)
}

func (this *FKaiju) ReqStatus() {
	this.ItemStatus()
	if this.GetLastErr() != nil {
		return
	}

	// FS1-LOADTEST: walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1 미러.
	// 새 ReqXxxStatus 추가 시 본 sequence 에 한 줄 추가 → 모든 caller (in-process
	// tests + integration tests + load test 봇) 자동 통합. 정책: `.claude/rules/GO_TEST_POLICY.md`.
	// Order is load-bearing (server RevalidateStoreComplete): item → crew →
	// facility → fleet → mail → track. crew/status MUST come BEFORE facility +
	// fleet because each of those derives its own assigned_crew_no view (facility
	// AssignedCrewNo / ship rosters) from the ALREADY-LOADED crew store.
	// track/status is LAST — it latches IsComplete once every domain store is
	// present, so every subsequent mutation API passes ValidateStoreComplete.
	this.ReqCrewStatus()
	if this.GetLastErr() != nil {
		return
	}
	this.ReqFacilityStatus()
	if this.GetLastErr() != nil {
		return
	}
	this.ReqFleetStatus()
	if this.GetLastErr() != nil {
		return
	}
	this.ReqMailStatus()
	if this.GetLastErr() != nil {
		return
	}
	// port/status loads the user's ports before track/status latches IsComplete —
	// mirrors the server registering port.Route immediately before track.Route.
	this.ReqPortStatus()
	if this.GetLastErr() != nil {
		return
	}
	this.ReqTrackStatus()
	if this.GetLastErr() != nil {
		return
	}

	// trade/port_status — exercise the read API for every bot per the GO_TEST_POLICY
	// single-truth invariant. Query the first CMS port that has a non-empty market
	// (port_status is per-port, unlike the other status calls, so we pick a
	// deterministic market port rather than a fixed id).
	for _, p := range cms.PortArr {
		if len(p.MarketItemNos) > 0 {
			this.ReqTradePortStatus(p.No)
			break
		}
	}
	if this.GetLastErr() != nil {
		return
	}

	// FS1: 아래 Status 함수들 미구현. 구현 시 추가.
}

func (this *FKaiju) CheatItem(no cms.FItemNo, amount int) {
	packet := &c2l.FCheatItem{
		No:     no,
		Amount: cms.FI64Id(amount),
	}

	this.request("/secure/cheat/item", packet, this.onCheatItem)
}

func (this *FKaiju) CheatItemLv(no cms.FItemNo, amount int, lv int) {
	packet := &c2l.FCheatItem{
		No:     no,
		Amount: cms.FI64Id(amount),
		Lv:     int32(lv),
	}

	this.request("/secure/cheat/item", packet, this.onCheatItem)
}

func (this *FKaiju) CheatNewUniqueItem(no cms.FItemNo) {
	packet := &c2l.FCheatNewUniqueItem{
		No: no,
	}

	this.request("/secure/cheat/newUniqueItem", packet, this.onCheatNewUniqueItem)
}

func (this *FKaiju) CheatDelUniqueItem(id cms.FItemId) {
	packet := &c2l.FCheatDelUniqueItem{
		Id: id,
	}

	this.request("/secure/cheat/delUniqueItem", packet, this.onCheatDelUniqueItem)
}

func (this *FKaiju) GetLastErr() error {
	return this.lastRes.err
}

func (this *FKaiju) GetLastStatusCode() int {
	return this.lastRes.statusCode
}

func (this *FKaiju) GetLastSerr() serr.ECodeType {
	if this.lastRes.Error == nil {
		return serr.CodeNoError
	}

	return this.lastRes.Error.Info.Code
}

// GetLastSerrHandle returns the Handle field from the last server error.
// Use this to distinguish HandleNone (no quit) from HandleClose (client quit).
func (this *FKaiju) GetLastSerrHandle() serr.EHandleType {
	if this.lastRes.Error == nil {
		return serr.HandleNone
	}

	return this.lastRes.Error.Info.Handle
}

func (this *FKaiju) LastL2cPacket() l2c.IPacket {
	return this.lastL2cPacket
}

func (this *FKaiju) ItemStatus() {
	packet := &c2l.FItemStatus{}

	this.request("/secure/item/status", packet, this.onItemStatus)
}

// FS1: MateStatus/HeroStatus/AdvStatus/HuntStatus/SummonStatus/JobStatus/MailStatus/
// TrackStatus/CheckInStatus/ShopStatus 미구현. 구현 시 ReqStatus() 에 한 줄 추가.

func (this *FKaiju) ClearRes() {
	this.lastRes.err = nil
	this.lastRes.Error = nil
	this.lastRes.statusCode = 0
	this.lastRes.body = nil
	this.lastL2cPacket = nil
}

func (this *FKaiju) request(path string, packet c2l.IPacket, handler func() (l2c.IPacket, error)) {
	now := time.Now()

	this.ClearRes()

	url := this.baseUrl + path

	out, err := json.Marshal(packet)
	if err != nil {
		this.setError(url, err)
		this.reportReqErr(packet, now)
		return
	}

	req, err := http.NewRequest("POST", url, bytes.NewBuffer(out))
	if err != nil {
		this.setError(url, err)
		this.reportReqErr(packet, now)
		return
	}

	for k, v := range this.header {
		req.Header.Set(k, v)
	}

	res, err := this.httpClient.Do(req)
	this.procError(url, res, err)

	if this.GetLastErr() != nil {
		this.reportReqErr(packet, now)
		return
	}

	if recvPacket, err := handler(); err != nil {
		this.setError(url, fmt.Errorf("%s handler error: %w", path, err))
		this.reportReqErr(packet, now)
	} else {
		this.lastL2cPacket = recvPacket
		if this.owner != nil {
			this.owner.OnReqStat(&FReqStat{
				Packet:  packet.PacketType(),
				ReqTime: now,
				Latency: time.Since(now),
				Err:     nil,
			})
		}
	}
}

func (this *FKaiju) reportReqErr(packet c2l.IPacket, reqTime time.Time) {
	if this.owner == nil {
		return
	}

	this.owner.OnReqStat(&FReqStat{
		Packet:  packet.PacketType(),
		ReqTime: reqTime,
		Err:     this.GetLastErr(),
	})
}

func (this *FKaiju) procError(url string, res *http.Response, err error) {
	if err != nil {
		this.setError(url, FNetworkError{err})
		return
	}

	this.lastRes.statusCode = res.StatusCode

	if res == nil {
		// what is this?
		this.setError(url, fmt.Errorf("no response but no error"))
		return
	}

	if res.ContentLength == 0 {
		code := res.StatusCode
		if code == http.StatusOK {
			// empty success
			zapper.Warn("success, but zero length", "URL", url)
			return
		}
		if code == http.StatusBadRequest {
			// empty failure
			zapper.Warn("failed, but zero length", "URL", url)
			return
		}

		this.setError(url, fmt.Errorf("status %d, zero length", code))
		return
	}

	var reader io.ReadCloser
	var body []byte

	if res.Header.Get("Content-Encoding") == "gzip" {
		reader, err = gzip.NewReader(res.Body)
		if err != nil {
			this.setError(url, fmt.Errorf("cannot create gzip reader: %w", err))
		} else {
			res.Uncompressed = true
		}
	} else {
		reader = res.Body
		err = nil
	}

	if err == nil {
		defer reader.Close()
		body, err = io.ReadAll(reader)
		if err != nil {
			this.setError(url, fmt.Errorf("cannot read body: %w", err))
			return
		}
		this.lastRes.body = body
	}

	if res.StatusCode == http.StatusOK {
		// HandleNone errors (e.g. CodeArriveTooEarly, CodePathUnreachable) arrive
		// as HTTP 200 with a co.FError JSON body. Try to parse it so that
		// GetLastSerr() returns the correct code without tripping the quit path.
		// If parsing fails or Info.Code is CodeNoError the response is a genuine
		// success and we leave lastRes.Error nil.
		candidate := &co.FError{}
		if json.Unmarshal(this.lastRes.body, candidate) == nil &&
			candidate.Info.Code != serr.CodeNoError {
			this.lastRes.Error = candidate
		}
		return
	}

	Error := &co.FError{}
	if err = json.Unmarshal(this.lastRes.body, Error); err != nil {
		this.setError(url, fmt.Errorf("status %d body %s", res.StatusCode, string(this.lastRes.body)))
		return
	}

	this.lastRes.Error = Error
	info := &Error.Info
	this.setError(url,
		fmt.Errorf("%d: %v %v (dev:%v)", res.StatusCode, info.Code, info.Handle, info.Dev))
}

func (this *FKaiju) setError(url string, err error) {
	this.lastRes.err = fmt.Errorf("%s: %v", url, err)
}
