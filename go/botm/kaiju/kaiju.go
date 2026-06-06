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

// type FArenaRecord struct {
// 	IsWin        bool
// 	MyScoreDiff  co.FArenaScoreDiff
// 	OppScoreDiff co.FArenaScoreDiff
// }

// type FDgGuildRaidInfo struct {
// 	l2c.FDgGuildRaidStatus
// 	GuildRaidRow      *cms.FGuildRaidRow
// 	IsKiller          bool
// 	UnrewardedBossCnt int32
// 	RewardedRaidNo    cms.FGuildRaidNo
// }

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
	// timestamp through Pong.ClientUs, but that field was removed from the
	// protocol because the production client doesn't need server-side echo
	// for its GameClock diff calculation.
	lastPingSentTime  time.Time
	lastPingStat      *FPingStat
	email             string
	accessToken       string

	// game data
	store              *genv.FStore
	summonResetCounter int32
	lastL2cPacket      l2c.IPacket
	// lastCheckInStatus  *l2c.FCheckInStatus
	// lastArenaRecord    FArenaRecord
	// lastGuildStatus    *l2c.FSocialGuildStatus

	// client only data
	// DgGuildRaidInfo FDgGuildRaidInfo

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

func (this *FKaiju) AccountIsComeback() bool {
	return false
}

func (this *FKaiju) Comeback() *genv.FComebackAccount {
	return nil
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

// func (this *FKaiju) GetAdv() *genv.FAdv {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.Adv
// }

// func (this *FKaiju) GetCommonAdv(advType cms.EAdvType) *genv.FAdvCommon {
// 	if this.store == nil {
// 		return nil
// 	}

// 	if advType == cms.AdvTypeMate {
// 		return &this.store.MateReg.Adv.FAdvCommon
// 	}

// 	return &this.store.Adv.FAdvCommon
// }

// func (this *FKaiju) GetHunt() *genv.FHunt {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.HuntContent.Hunt
// }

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

// func (this *FKaiju) GetSummon() *genv.FSummon {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.Summon
// }

// func (this *FKaiju) GetShop() *genv.FShop {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.Shop
// }

// func (this *FKaiju) GetCheckIn() *genv.FCheckIn {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.CheckIn
// }

// func (this *FKaiju) GetLastCheckInStatus() *l2c.FCheckInStatus {
// 	return this.lastCheckInStatus
// }

// func (this *FKaiju) GetLastArenaRecord() *FArenaRecord {
// 	return &this.lastArenaRecord
// }

// func (this *FKaiju) GetLastGuildStatus() *l2c.FSocialGuildStatus {
// 	return this.lastGuildStatus
// }

// func (this *FKaiju) GetJob() *genv.FJob {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.Job
// }

// func (this *FKaiju) GetJobAwak() *genv.FJobAwak {
// 	if this.store == nil {
// 		return nil
// 	}

// 	return this.store.JobAwak
// }

// func (this *FKaiju) HeroLv() int {
// 	myHero := this.GetUser()
// 	if myHero == nil {
// 		return 0
// 	}

// 	return int(myHero.LvRow.Lv)
// }

func (this *FKaiju) SummonResetCounter() int32 {
	return this.summonResetCounter
}

// func (this *FKaiju) IsAreaBossEncountered() bool {
// 	myAdv := this.GetAdv()
// 	if myAdv == nil {
// 		return false
// 	}

// 	return (myAdv.AreaFlag & genv.AreaFlagEncounterBoss) != 0
// }

// func (this *FKaiju) FindEvent(packNo cms.FEventTemplatePackNo) *genv.FEvent {
// 	if this.store == nil {
// 		return nil
// 	}

// 	ret := this.store.Track.EventMap[packNo]
// 	return ret
// }

// func (this *FKaiju) FindSummonEventBoard(packNo cms.FSummonEventPackNo) *genv.FSummonEventBoard {
// 	if this.store == nil {
// 		return nil
// 	}

// 	packRow := cms.SummonEventPack[packNo]
// 	etPackRow := packRow.EventTemplateNoRow.EventTemplatePackNoRow

// 	myEvent := this.FindEvent(etPackRow.No)
// 	if myEvent == nil {
// 		return nil
// 	}

// 	index := slices.IndexFunc(myEvent.Summon.Boards, func(b *genv.FSummonEventBoard) bool {
// 		return b.Row.No == packRow.No
// 	})

// 	if index == -1 {
// 		return nil
// 	}

// 	return myEvent.Summon.Boards[index]
// }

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

// func (this *FKaiju) GetItemById(id cms.FItemId) genv.IItem {
// 	myInven := this.GetInven()
// 	if myInven == nil {
// 		return nil
// 	}

// 	return myInven.MapByItemId[id]
// }

// func (this *FKaiju) GetEquipItem(no cms.FEquipNo) *genv.FStackItem {
// 	myInven := this.GetInven()
// 	if myInven == nil {
// 		return nil
// 	}

// 	return myInven.MapByEquipNo[no]
// }

// func (this *FKaiju) CountTotalItems() int {
// 	myInven := this.GetInven()
// 	if myInven == nil {
// 		return 0
// 	}

// 	total := 0
// 	for _, ig := range myInven.MapByItemNo {
// 		total += ig.GetAmount()
// 	}

// 	return total
// }

// func (this *FKaiju) CountAdvMon() int {
// 	myAdv := this.GetAdv()
// 	if myAdv == nil {
// 		return 0
// 	}

// 	total := 0
// 	for i := range myAdv.CurrentStageSpawns {
// 		total += len(myAdv.CurrentStageSpawns[i].Monsters)
// 	}
// 	return total
// }

// // test purpose only - parallel requests by same session id
// // call after login success
// // it clones only fields set until login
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

func (this *FKaiju) GuestLogin() {
	packet := &c2l.FDevLogin{
		Client: this.loginClient,
	}

	this.request("/login/guest", packet, this.onLogin)
}

// func (this *FKaiju) AppleLogin(idToken string) {
// 	packet := &c2l.FAppleLogin{
// 		IdToken: idToken,
// 		Client:  this.loginClient,
// 	}

// 	this.request("/login/apple", packet, this.onLogin)
// }

// func (this *FKaiju) GoogleLogin(idToken string) {
// 	packet := &c2l.FGoogleLogin{
// 		IdToken: idToken,
// 		Client:  this.loginClient,
// 	}

// 	this.request("/login/google", packet, this.onLogin)
// }

// func (this *FKaiju) EmailLogin(email string) {
// 	packet := &c2l.FEmailLogin{
// 		Email:  email,
// 		Client: this.loginClient,
// 	}

// 	this.request("/login/email", packet, this.onEmailLogin)
// }

// func (this *FKaiju) EmailLoginConfirm(email string, code string) {
// 	packet := &c2l.FEmailLoginConfirm{
// 		Email:  email,
// 		Code:   code,
// 		Client: this.loginClient,
// 	}

// 	this.request("/login/confirmEmail", packet, this.onLogin)
// }

// func (this *FKaiju) EmailLoginAuto(accessToken string) {
// 	packet := &c2l.FEmailLoginAuto{
// 		AccessToken: accessToken,
// 		Client:      this.loginClient,
// 	}

// 	this.request("/login/emailAuto", packet, this.onLogin)
// }

// func (this *FKaiju) AppleLink(idToken string) {
// 	packet := &c2l.FAppleLink{
// 		IdToken: idToken,
// 	}

// 	this.request("/secure/link/apple", packet, this.onAppleLink)
// }

// func (this *FKaiju) GoogleLink(idToken string) {
// 	packet := &c2l.FGoogleLink{
// 		IdToken: idToken,
// 	}

// 	this.request("/secure/link/google", packet, this.onGoogleLink)
// }

// func (this *FKaiju) AppleRelink(idToken string, accountId cms.FAccountId) {
// 	packet := &c2l.FAppleRelink{
// 		IdToken:   idToken,
// 		AccountId: accountId,
// 	}

// 	this.request("/secure/relink/apple", packet, this.onAppleRelink)
// }

// func (this *FKaiju) GoogleRelink(idToken string, accountId cms.FAccountId) {
// 	packet := &c2l.FGoogleRelink{
// 		IdToken:   idToken,
// 		AccountId: accountId,
// 	}

// 	this.request("/secure/relink/google", packet, this.onGoogleRelink)
// }

// func (this *FKaiju) EmailLink(email string) {
// 	packet := &c2l.FEmailLink{
// 		Email: email,
// 	}

// 	this.request("/secure/link/email", packet, this.onEmailLink)
// }

// func (this *FKaiju) EmailLinkConfirm(email string, code string) {
// 	packet := &c2l.FEmailLinkConfirm{
// 		Email: email,
// 		Code:  code,
// 	}

// 	this.request("/secure/link/confirmEmail", packet, this.onConfirmEmailLink)
// }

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
		CurrentUs: cms.FI64Id(time.Now().Unix()),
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

// func (this *FKaiju) ChangeNickname(name string) {
// 	packet := &c2l.FChangeNickname{
// 		Nickname: name,
// 	}

// 	this.request("/secure/user/changeNickname", packet, this.onChangeNickname)
// }

// func (this *FKaiju) ChangeProfile(chatProfileImageNo cms.FChatProfileImageNo) {
// 	packet := &c2l.FChangeProfile{
// 		ChatProfileImageNo: chatProfileImageNo,
// 	}

// 	this.request("/secure/user/changeProfile", packet, this.onChangeProfile)
// }

// func (this *FKaiju) AuthChangeServer(serverId cms.FServerId) {
// 	packet := &c2l.FAuthChangeServer{
// 		ServerId: serverId,
// 	}

// 	this.request("/secure/auth/changeServer", packet, this.onAuthChangeServer)
// }

// func (this *FKaiju) PlayerGetServersForComeback() {
// 	packet := &c2l.FGetServersForComeback{}

// 	this.request("/secure/user/getServersForComeback", packet, this.onGetServersForComeback)
// }

// func (this *FKaiju) PlayerConfirmServerForComeback(isEventApplied bool, serverId cms.FServerId) {
// 	packet := &c2l.FConfirmServerForComeback{
// 		IsEventApplied: isEventApplied,
// 		ServerId:       serverId,
// 	}

// 	this.request("/secure/user/confirmServerForComeback", packet, this.onConfirmServerForComeback)
// }

func (this *FKaiju) ReqStatus() {
	this.ItemStatus()
	if this.GetLastErr() != nil {
		return
	}

	// FS1-LOADTEST: walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1 미러.
	// 새 ReqXxxStatus 추가 시 본 sequence 에 한 줄 추가 → 모든 caller (in-process
	// tests + integration tests + load test 봇) 자동 통합. 정책: `.claude/rules/GO_TEST_POLICY.md`.
	this.ReqFacilityStatus()
	if this.GetLastErr() != nil {
		return
	}
	this.ReqCrewStatus()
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
	this.ReqMainQuestStatus()
	if this.GetLastErr() != nil {
		return
	}

	// FS1: 아래 Status 함수들 미구현. 구현 시 주석 해제.
	// this.HeroStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.MateStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.JobStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.HuntStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.SummonStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.MailStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.ShopStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.ReqDgStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.TrackStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// // this depends on content stat
	// this.CheckInStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// // this should be last
	// this.AdvStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// // exceptional requests to do more like a client
	// this.TrackStatus()
	// if this.GetLastErr() != nil {
	// 	return
	// }

	// this.SocialGuildStatus()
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

// func (this *FKaiju) CheatNewSeasonPass(passGroupNo cms.FPassGroupNo) {
// 	packet := &c2l.FCheatNewSeasonPass{
// 		PassGroupNo: passGroupNo,
// 	}

// 	this.request("/secure/cheat/newSeasonPass", packet, this.onCheatNewSeasonPass)
// }

// func (this *FKaiju) CheatDarkLvUp(lv int) {
// 	packet := &c2l.FCheatDarkLvUp{
// 		Lv: int32(lv),
// 	}

// 	this.request("/secure/cheat/darkLvUp", packet, this.onCheatDarkLvUp)
// }

// func (this *FKaiju) CheatAdvGoTo(difficulty, area, stage int) {
// 	packet := &c2l.FCheatAdvGoTo{
// 		Difficulty: int32(difficulty),
// 		AreaSeq:    int32(area),
// 		StageSeq:   int32(stage),
// 	}

// 	this.request("/secure/cheat/advGoTo", packet, this.onCheatSet)
// }

// func (this *FKaiju) CheatClearHunt() {
// 	packet := &c2l.FCheatClearHunt{}

// 	this.request("/secure/cheat/clearHunt", packet, this.onHuntStatus)
// }

// func (this *FKaiju) CheatResetContent(content cms.EResetContent) {
// 	packet := &c2l.FCheatResetContent{
// 		Content: content,
// 	}

// 	this.request("/secure/cheat/resetContent", packet, this.onCheatSet)
// }

// func (this *FKaiju) CheatWasSetExp(no cms.FSummonWasPackNo, exp int) {
// 	packet := &c2l.FCheatWasSetExp{
// 		No:  no,
// 		Exp: int32(exp),
// 	}

// 	this.request("/secure/cheat/wasSetExp", packet, this.onCheatWasSet)
// }

// func (this *FKaiju) CheatWasSetPity(no cms.FSummonWasPackNo, lv, count int) {
// 	packet := &c2l.FCheatWasSetPity{
// 		No:        no,
// 		PityLv:    int32(lv),
// 		PityCount: int32(count),
// 	}

// 	this.request("/secure/cheat/wasSetPity", packet, this.onCheatSet)
// }

// func (this *FKaiju) CheatLumiSetExp(exp int32) {
// 	packet := &c2l.FCheatLumiSetExp{
// 		Exp: exp,
// 	}

// 	this.request("/secure/cheat/lumiSetExp", packet, this.onCheatLumiSetExp)
// }

// func (this *FKaiju) CheatMaCompleteCreate() {
// 	packet := &c2l.FCheatMaCompleteCreate{}

// 	this.request("/secure/cheat/maCompleteCreate", packet, this.onCheatMaCompleteCreate)
// }

// func (this *FKaiju) CheatMaFinishCreate() {
// 	packet := &c2l.FCheatMaFinishCreate{}

// 	this.request("/secure/cheat/maFinishCreate", packet, this.onCheatMaFinishCreate)
// }

// func (this *FKaiju) CheatMaEnchant(grade, lv, step int) {
// 	packet := &c2l.FCheatMaEnchant{
// 		Grade: int32(grade),
// 		Lv:    int32(lv),
// 		Step:  int32(step),
// 	}

// 	this.request("/secure/cheat/maEnchant", packet, this.onCheatMaEnchant)
// }

// func (this *FKaiju) CheatJobCompleteQuest(stance cms.EHeroStance) {
// 	packet := &c2l.FCheatJobCompleteQuest{
// 		Stance: stance,
// 	}

// 	this.request("/secure/cheat/jobCompleteQuest", packet, this.onCheatJobCompleteQuest)
// }

// func (this *FKaiju) CheatEventStepForward(packNo cms.FEventTemplatePackNo,
// 	toStep cms.EEventStep, delaySec int) {

// 	packet := &c2l.FCheatEventStepForward{
// 		PackNo:   packNo,
// 		ToStep:   toStep,
// 		DelaySec: int32(delaySec),
// 	}

// 	this.request("/secure/cheat/eventStepForward", packet, this.onCheatEventStepForward)
// }

// func (this *FKaiju) CheatGuideQuestGoTo(questNo cms.FGuideQuestNo) {
// 	packet := &c2l.FCheatGuideQuestGoTo{
// 		QuestNo: questNo,
// 	}

// 	this.request("/secure/cheat/guideQuestGoTo", packet, this.onCheatGuideQuestGoTo)
// }

// func (this *FKaiju) CheatServerAge(serverId cms.FServerId, age int32) {
// 	packet := &c2l.FCheatServerAge{
// 		ServerId: serverId,
// 		Age:      age,
// 	}

// 	this.request("/secure/cheat/serverAge", packet, this.onCheatServerAge)
// }

// func (this *FKaiju) AdvCreate() {
// 	packet := &c2l.FAdvCreate{}

// 	this.request("/secure/adv/create", packet, this.onAdvCreate)
// }

// func (this *FKaiju) AdvCreateWithType(advType cms.EAdvType) {
// 	packet := &c2l.FAdvCreate{AdvType: advType}

// 	this.request("/secure/adv/create", packet, this.onAdvCreate)
// }

// func (this *FKaiju) AdvWin(stageNo cms.FAdvStageNo, stay bool) {
// 	packet := &c2l.FAdvWin{
// 		StageNo: stageNo,
// 		Stay:    stay,
// 	}

// 	this.request("/secure/adv/win", packet, this.onAdvWin)
// }

// func (this *FKaiju) AdvWinWithType(advType cms.EAdvType, stageNo cms.FAdvStageNo, stay bool) {
// 	packet := &c2l.FAdvWin{
// 		AdvType: advType,
// 		StageNo: stageNo,
// 		Stay:    stay,
// 	}

// 	this.request("/secure/adv/win", packet, this.onAdvWin)
// }

// func (this *FKaiju) AdvWinWithCombatPower(stageNo cms.FAdvStageNo, stay bool,
// 	girlCombatPower, lordCombatPower float64) {
// 	packet := &c2l.FAdvWin{
// 		StageNo:         stageNo,
// 		Stay:            stay,
// 		GirlCombatPower: girlCombatPower,
// 		LordCombatPower: lordCombatPower,
// 	}

// 	this.store.User.GirlCombatPower = girlCombatPower
// 	this.store.User.LordCombatPower = lordCombatPower

// 	this.request("/secure/adv/win", packet, this.onAdvWin)
// }

// func (this *FKaiju) AdvEncounterAreaBoss(stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {
// 	packet := &c2l.FAdvEncounterAreaBoss{
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/encounterAreaBoss", packet, this.onAdvEncounterAreaBoss)
// }

// func (this *FKaiju) AdvEncounterAreaBossWithType(advType cms.EAdvType,
// 	stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {

// 	packet := &c2l.FAdvEncounterAreaBoss{
// 		AdvType: advType,
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/encounterAreaBoss", packet, this.onAdvEncounterAreaBoss)
// }

// func (this *FKaiju) AdvLose(stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {
// 	if waveNo == cms.AdvWaveNoInvalid {
// 		stage := cms.AdvStage[stageNo]
// 		waveNo = stage.AdvWaveNoRows[0].No
// 	}

// 	packet := &c2l.FAdvLose{
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/lose", packet, this.onAdvLose)
// }

// func (this *FKaiju) AdvMoveTo(advType cms.EAdvType, difficulty int, stageNo cms.FAdvStageNo) {
// 	packet := &c2l.FAdvMoveTo{
// 		AdvType:    advType,
// 		Difficulty: int32(difficulty),
// 		StageNo:    stageNo,
// 	}

// 	this.request("/secure/adv/moveTo", packet, this.onAdvMoveTo)
// }

// func (this *FKaiju) AdvLoseWithType(advType cms.EAdvType,
// 	stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {

// 	if waveNo == cms.AdvWaveNoInvalid {
// 		stage := cms.AdvStage[stageNo]
// 		waveNo = stage.AdvWaveNoRows[0].No
// 	}

// 	packet := &c2l.FAdvLose{
// 		AdvType: advType,
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/lose", packet, this.onAdvLose)
// }

// func (this *FKaiju) AdvChallengeAreaBoss(stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {
// 	packet := &c2l.FAdvChallengeAreaBoss{
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/challengeAreaBoss", packet, this.onAdvChallengeAreaBoss)
// }

// func (this *FKaiju) AdvMateChallengeAreaBoss(stageNo cms.FAdvStageNo, waveNo cms.FAdvWaveNo) {
// 	packet := &c2l.FAdvChallengeAreaBoss{
// 		AdvType: cms.AdvTypeMate,
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/challengeAreaBoss", packet, this.onAdvChallengeAreaBoss)
// }

// func (this *FKaiju) AdvSummonAreaBoss(no cms.FMonSpawnNo, count int) {
// 	packet := &c2l.FAdvSummonAreaBoss{
// 		MonSpawnNo:  no,
// 		RepeatCount: int32(count),
// 	}

// 	this.request("/secure/adv/summonAreaBoss", packet, this.onAdvSummonAreaBoss)
// }

// func (this *FKaiju) AdvWinAreaBoss(stageNo cms.FAdvStageNo, stay bool) {
// 	packet := &c2l.FAdvWinAreaBoss{
// 		StageNo: stageNo,
// 		Stay:    stay,
// 	}

// 	this.request("/secure/adv/winAreaBoss", packet, this.onAdvWinAreaBoss)
// }

// func (this *FKaiju) AdvLoseAreaBoss(stageNo cms.FAdvStageNo) {
// 	stage := cms.AdvStage[stageNo]
// 	waveNo := stage.AdvWaveNoRows[0].No

// 	packet := &c2l.FAdvLoseAreaBoss{
// 		StageNo: stageNo,
// 		WaveNo:  waveNo,
// 	}

// 	this.request("/secure/adv/loseAreaBoss", packet, this.onAdvLoseAreaBoss)
// }

// func (this *FKaiju) HuntCreate(packet *c2l.FHuntCreate) {
// 	myHunt := this.Store().HuntContent.Hunt
// 	myHunt.HuntConditionRow, _ = cms.HuntCond[packet.HuntCondNo]
// 	myHunt.Area1No = packet.Area1No
// 	myHunt.Area2No = packet.Area2No
// 	myHunt.Area3No = packet.Area3No

// 	this.request("/secure/hunt/create", packet, this.onHuntCreate)
// }

// func (this *FKaiju) HuntChange(packet *c2l.FHuntChange) {
// 	this.request("/secure/hunt/change", packet, this.onHuntChange)
// }

// func (this *FKaiju) HuntWin(packet *c2l.FHuntWin) {
// 	this.request("/secure/hunt/win", packet, this.onHuntWin)
// }

// func (this *FKaiju) HuntLose(packet *c2l.FHuntLose) {
// 	this.request("/secure/hunt/lose", packet, this.onHuntLose)
// }

// func (this *FKaiju) HuntPause(stageNo cms.FAdvStageNo) {
// 	packet := &c2l.FHuntPause{
// 		StageNo: stageNo,
// 	}
// 	this.request("/secure/hunt/pause", packet, this.onHuntPause)
// }

// func (this *FKaiju) HuntResume(stageNo cms.FAdvStageNo) {
// 	packet := &c2l.FHuntResume{
// 		StageNo: stageNo,
// 	}
// 	this.request("/secure/hunt/resume", packet, this.onHuntResume)
// }

// func (this *FKaiju) ReqHuntTraining(packNo cms.FHuntTrainingPackNo) {
// 	packet := &c2l.FHuntTrain{
// 		PackNo: packNo,
// 	}
// 	this.request("/secure/hunt/train", packet, this.onHuntTraining)
// }

// func (this *FKaiju) SummonWasGazua(packet *c2l.FSummonWasGazua) {
// 	this.request("/secure/summon/was/gazua", packet, this.onSummonWasGazua)
// }

// func (this *FKaiju) SummonWasExchange(no cms.FSummonWasPackNo, btnNo cms.FSummonCostNo,
// 	from, to *co.FStackDropItem) {
// 	packet := &c2l.FSummonWasExchange{
// 		ResetCounter: this.summonResetCounter,
// 		No:           no,
// 		BtnNo:        btnNo,
// 		From:         *from,
// 		To:           *to,
// 	}
// 	this.request("/secure/summon/was/exchange", packet, this.onSummonWasExchange)
// }

// func (this *FKaiju) SummonGlobalGazua(packRow *cms.FSummonGlobalPackRow, tryOne bool) {
// 	var packet *c2l.FSummonGlobalGazua
// 	if tryOne {
// 		packet = &c2l.FSummonGlobalGazua{
// 			PackNo:     packRow.No,
// 			CostItemNo: packRow.ItemNo,
// 			CostAmount: packRow.Amount,
// 		}
// 	} else {
// 		packet = &c2l.FSummonGlobalGazua{
// 			PackNo:     packRow.No,
// 			CostItemNo: packRow.Item2No,
// 			CostAmount: packRow.Amount2,
// 		}
// 	}

// 	this.request("/secure/summon/global/gazua", packet, this.onSummonGlobalGazua)
// }

// func (this *FKaiju) SummonGlobalSelectSummonItem(packRow *cms.FSummonGlobalPackRow,
// 	selectedNo cms.FSummonEventItemNo) {

// 	packet := &c2l.FSummonGlobalSelectSummonItem{
// 		PackNo:     packRow.No,
// 		SelectedNo: selectedNo,
// 	}

// 	this.request("/secure/summon/global/selectSummonItem", packet,
// 		this.onSummonGlobalSelectSummonItem)
// }

// func (this *FKaiju) SocialRegisterRanking() {
// 	packet := &c2l.FSocialRegisterRanking{}

// 	this.request("/secure/social/registerRanking", packet, this.onSocialRegisterRanking)
// }

// func (this *FKaiju) SocialGetAdvRanking() {
// 	packet := &c2l.FSocialGetAdvRanking{}

// 	this.request("/secure/social/getAdvRanking", packet, this.onSocialGetAdvRanking)
// }

// func (this *FKaiju) SocialGetAntRanking(packNo cms.FRankingPackNo) {
// 	packet := &c2l.FSocialGetAntRanking{PackNo: packNo}

// 	this.request("/secure/social/getAntRanking", packet, this.onSocialGetAntRanking)
// }

// func (this *FKaiju) SocialGetDgMainRanking(packNo cms.FRankingPackNo) {
// 	packet := &c2l.FSocialGetDgMainRanking{PackNo: packNo}

// 	this.request("/secure/social/getDgMainRanking", packet, this.onSocialGetDgMainRanking)
// }

// func (this *FKaiju) SocialGetEventRanking(packNo cms.FEventTemplatePackNo, rankingPackNo cms.FRankingPackNo) {
// 	packet := &c2l.FSocialGetEventRanking{
// 		PackNo:        packNo,
// 		RankingPackNo: rankingPackNo,
// 	}

// 	this.request("/secure/social/getEventRanking", packet, this.onSocialGetEventRanking)
// }

// func (this *FKaiju) SocialGetFestivalRanking(rankingType cms.ERankingType) {
// 	packet := &c2l.FSocialGetFestivalRanking{RankingType: rankingType}

// 	this.request("/secure/social/getFestivalRanking", packet, this.onSocialGetFestivalRanking)
// }

// func (this *FKaiju) SocialGetFestivalStageRanking() {
// 	packet := &c2l.FSocialGetFestivalStageRanking{}

// 	this.request("/secure/social/getFestivalStageRanking", packet, this.onSocialGetFestivalStageRanking)
// }

// func (this *FKaiju) SocialFriendAccept(invitorUserId cms.FUserId) {
// 	packet := &c2l.FSocialFriendAccept{
// 		InvitorUserId: invitorUserId,
// 	}

// 	this.request("/secure/social/friend/accept", packet, this.onSocialFriendAccept)
// }

// func (this *FKaiju) SocialLookupPlayer(userId cms.FUserId) {
// 	packet := &c2l.FSocialLookupPlayer{
// 		UserId: userId,
// 	}

// 	this.request("/social/lookupPlayer", packet, this.onSocialLookupPlayer)
// }

// func (this *FKaiju) SocialLookupPlayerByNickname(nickname string) {
// 	packet := &c2l.FSocialLookupPlayerByNickname{
// 		Nickname: nickname,
// 	}

// 	this.request("/social/lookupPlayerByNickname", packet, this.onSocialLookupPlayer)
// }

// func (this *FKaiju) SocialTranslateChat(message string, targetLang cms.EClientLanguage) {
// 	packet := &c2l.FSocialTranslateChat{
// 		Message:    message,
// 		TargetLang: targetLang,
// 	}

// 	this.request("/social/translateChat", packet, this.onSocialTranslateChat)
// }

// func (this *FKaiju) SocialGuildStatus() {
// 	packet := &c2l.FSocialGuildStatus{}

// 	this.request("/secure/social/guild/status", packet, this.onSocialGuildStatus)
// }

// func (this *FKaiju) SocialGuildCreate(name string, policy cms.EGuildJoinPolicy) {
// 	packet := &c2l.FSocialGuildCreate{
// 		GuildName:  name,
// 		JoinPolicy: policy,
// 	}

// 	this.request("/secure/social/guild/create", packet, this.onSocialGuildCreate)
// }

// func (this *FKaiju) SocialGuildJoin(guildId cms.FGuildId) {
// 	packet := &c2l.FSocialGuildJoin{
// 		GuildId: guildId,
// 	}

// 	this.request("/secure/social/guild/join", packet, this.onSocialGuildJoin)
// }

// func (this *FKaiju) SocialGuildChangeEmblem(guildId cms.FGuildId, emblemNo cms.FGuildEmblemNo) {
// 	packet := &c2l.FSocialGuildChangeEmblem{
// 		GuildId:  guildId,
// 		EmblemNo: emblemNo,
// 	}

// 	this.request("/secure/social/guild/changeEmblem", packet, this.onSocialGuildChangeEmblem)
// }

// func (this *FKaiju) SocialGuildDisband() {
// 	packet := &c2l.FSocialGuildDisband{
// 		GuildId: this.store.User.UserGuild.GuildId,
// 	}

// 	this.request("/secure/social/guild/disband", packet, this.onSocialGuildDisband)
// }

// func (this *FKaiju) SocialGuildGetRanking(packNo cms.FRankingPackNo) {
// 	packet := &c2l.FSocialGuildGetRanking{
// 		PackNo: packNo,
// 	}

// 	this.request("/secure/social/guild/getRanking", packet, this.onSocialGuildGetRanking)
// }

// func (this *FKaiju) SocialGuildGetMemberRanking(guildId cms.FGuildId, packNo cms.FRankingPackNo) {
// 	packet := &c2l.FSocialGuildGetMemberRanking{
// 		GuildId: guildId,
// 		PackNo:  packNo,
// 	}

// 	this.request("/secure/social/guild/getMemberRanking", packet, this.onSocialGuildGetMemberRanking)
// }

// func (this *FKaiju) SocialGetArenaRanking(rtype cms.ERankingType) {
// 	packet := &c2l.FSocialGetArenaRanking{
// 		RankingType: rtype,
// 	}

// 	this.request("/secure/social/getArenaRanking", packet, this.onSocialGetArenaRanking)
// }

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

// FS1: walking-skeleton 의 status sequence wrapper 는 ReqStatus(). Item/Facility/
// Crew/Fleet 4 status 가 본 sequence 에 묶임. 새 status 추가 시 sender + handler 를
// 각 domain 파일 (facility.go / crew.go 등) 에 두고 ReqStatus() 에 한 줄만 wiring.
// 자세한 규약은 .claude/rules/GO_TEST_POLICY.md.

// func (this *FKaiju) MateStatus() {
// 	packet := &c2l.FMateStatus{}

// 	this.request("/secure/mate/status", packet, this.onMateStatus)
// }

// func (this *FKaiju) HeroStatus() {
// 	packet := &c2l.FHeroStatus{}

// 	this.request("/secure/hero/status", packet, this.onHeroStatus)
// }

// func (this *FKaiju) AdvStatus() {
// 	packet := &c2l.FAdvStatus{}

// 	this.request("/secure/adv/status", packet, this.onAdvStatus)
// }

// func (this *FKaiju) HuntStatus() {
// 	packet := &c2l.FHuntStatus{}

// 	this.request("/secure/hunt/status", packet, this.onHuntStatus)
// }

// func (this *FKaiju) SummonStatus() {
// 	packet := &c2l.FSummonStatus{}

// 	this.request("/secure/summon/status", packet, this.onSummonStatus)
// }

// func (this *FKaiju) JobStatus() {
// 	packet := &c2l.FJobStatus{}

// 	this.request("/secure/job/status", packet, this.onJobStatus)
// }

// func (this *FKaiju) MailStatus() {
// 	packet := &c2l.FMailStatus{}

// 	this.request("/secure/mail/status", packet, this.onMailStatus)
// }

// func (this *FKaiju) TrackStatus() {
// 	packet := &c2l.FTrackStatus{}

// 	this.request("/secure/track/status", packet, this.onTrackStatus)
// }

// func (this *FKaiju) CheckInStatus() {
// 	packet := &c2l.FCheckInStatus{}

// 	this.request("/secure/checkin/status", packet, this.onCheckInStatus)
// }

// func (this *FKaiju) ShopStatus() {
// 	packet := &c2l.FShopStatus{}

// 	this.request("/secure/shop/status", packet, this.onShopStatus)
// }

// func (this *FKaiju) ReqMailReceiveItems(mailId cms.FMailId) {
// 	if mailId == cms.MailIdInvalid {
// 		return
// 	}

// 	packet := &c2l.FMailReceiveItems{
// 		MailId: mailId,
// 	}

// 	this.request("/secure/mail/receiveItems", packet, this.onMailReceiveItems)
// }

// func (this *FKaiju) ReqMailReceiveAllItems() {
// 	packet := &c2l.FMailReceiveAllItems{}

// 	this.request("/secure/mail/receiveAllItems", packet, this.onMailReceiveAllItems)
// }

// func (this *FKaiju) ReqMailDelete() {
// 	packet := &c2l.FMailDelete{}

// 	this.request("/secure/mail/delete", packet, this.onMailDelete)
// }

// func (this *FKaiju) JobRewardQuest(questNo cms.FJobQuestNo) {
// 	packet := &c2l.FJobRewardQuest{
// 		No: questNo,
// 	}

// 	this.request("/secure/job/rewardQuest", packet, this.onJobRewardQuest)
// }

// func (this *FKaiju) JobPromote(stance cms.EHeroStance, no cms.FJobNo) {
// 	packet := &c2l.FJobPromote{
// 		Stance: stance,
// 		No:     no,
// 	}

// 	this.request("/secure/job/promote", packet, this.onJobPromote)
// }

// func (this *FKaiju) JobReset(stance cms.EHeroStance) {
// 	packet := &c2l.FJobReset{
// 		Stance: stance,
// 	}

// 	this.request("/secure/job/reset", packet, this.onJobReset)
// }

// func (this *FKaiju) JobOpenAwak() {
// 	packet := &c2l.FJobOpenAwak{}

// 	this.request("/secure/job/openAwak", packet, this.onJobOpenAwak)
// }

// func (this *FKaiju) JobEnchantAwak(no cms.FJobAwakeningNo) {
// 	packet := &c2l.FJobEnchantAwak{
// 		No: no,
// 	}

// 	this.request("/secure/job/enchantAwak", packet, this.onJobEnchantAwak)
// }

// func (this *FKaiju) JobExchangeAwak(fromAmount, toAmount int64) {
// 	costRow := cms.JobAwakMaterialRow
// 	packet := &c2l.FJobExchangeAwak{
// 		From: co.FStackDropItem{
// 			No:     costRow.ItemNo,
// 			Amount: cms.FI64Id(fromAmount),
// 		},
// 		To: co.FStackDropItem{
// 			No:     costRow.ExchangeItemNo,
// 			Amount: cms.FI64Id(toAmount),
// 		},
// 	}

// 	this.request("/secure/job/exchangeAwak", packet, this.onJobExchangeAwak)
// }

// func (this *FKaiju) PresetSetCpSubType(preset int32, subType cms.ECpSubType, subPreset int32) {
// 	packet := &c2l.FPresetSetCpSubType{
// 		Sub: co.FCpSub{
// 			Preset:    preset,
// 			SubType:   subType,
// 			SubPreset: subPreset,
// 		},
// 	}

// 	this.request("/secure/preset/setCpSubType", packet, this.onPresetSetCpSubType)
// }

// func (this *FKaiju) PresetSetCpContent(ctype cms.ECpContent, preset int32) {
// 	packet := &c2l.FPresetSetCpContent{
// 		Content: co.FCpContent{
// 			ContentType: ctype,
// 			Preset:      preset,
// 		},
// 	}

// 	this.request("/secure/preset/setCpContent", packet, this.onPresetSetCpContent)
// }

// func (this *FKaiju) PresetSetCpName(preset int32, name string) {
// 	packet := &c2l.FPresetSetCpName{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/preset/setCpName", packet, this.onPresetSetCpName)
// }

// func (this *FKaiju) PresetSetMasekiName(preset int32, name string) {
// 	packet := &c2l.FPresetSetMasekiName{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/preset/setMasekiName", packet, this.onPresetSetMasekiName)
// }

// func (this *FKaiju) PresetBindMaseki(preset, slotIndex int32, itemid cms.FItemId) {
// 	packet := &c2l.FPresetBindMaseki{
// 		Preset:    preset,
// 		SlotIndex: slotIndex,
// 		ItemId:    itemid,
// 	}

// 	this.request("/secure/preset/bindMaseki", packet, this.onPresetBindMaseki)
// }

// func (this *FKaiju) PresetUnbindMaseki(preset, slotIndex int32) {
// 	packet := &c2l.FPresetUnbindMaseki{
// 		Preset:    preset,
// 		SlotIndex: slotIndex,
// 	}

// 	this.request("/secure/preset/unbindMaseki", packet, this.onPresetUnbindMaseki)
// }

// func (this *FKaiju) PresetDecomposeMaseki(itemId cms.FItemId) {
// 	packet := &c2l.FPresetDecomposeMaseki{
// 		ItemIds: []cms.FItemId{itemId},
// 	}
// 	this.request("/secure/preset/decomposeMaseki", packet, this.onPresetDecomposeMaseki)
// }

// func (this *FKaiju) PresetDecomposeMasekis(itemIds []cms.FItemId) {
// 	packet := &c2l.FPresetDecomposeMaseki{
// 		ItemIds: itemIds,
// 	}
// 	this.request("/secure/preset/decomposeMaseki", packet, this.onPresetDecomposeMaseki)
// }

// func (this *FKaiju) HeroDarkLevelUp() {
// 	packet := &c2l.FTalentDarkLvUp{}

// 	this.request("/secure/talent/darkLvUp", packet, this.onTalentDarkLevelUp)
// }

// func (this *FKaiju) CreateTalent() {
// 	packet := &c2l.FTalentCreate{}

// 	this.request("/secure/talent/create", packet, this.onTalentCreate)
// }

// func (this *FKaiju) CreateTalentAuto() {
// 	packet := &c2l.FTalentCreateAuto{}

// 	this.request("/secure/talent/createAuto", packet, this.onTalentCreateAuto)
// }

// func (this *FKaiju) CreateTalentAutoSet(packet *c2l.FTalentCreateAutoSet) {
// 	this.request("/secure/talent/createAutoSet", packet, this.onTalentCreateAutoSet)
// }

// func (this *FKaiju) ConfirmTalent(accept cms.ETalentConfirmType, stance cms.EHeroStance) {
// 	packet := &c2l.FTalentConfirm{
// 		Accept: accept,
// 		Stance: stance,
// 	}

// 	this.request("/secure/talent/confirm", packet, this.onTalentConfirm)
// }

// func (this *FKaiju) SetTalentPresetName(preset int32, name string) {
// 	packet := &c2l.FTalentPresetNameSet{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/talent/setPresetName", packet, this.onTalentSetPresetName)
// }

// func (this *FKaiju) UnsetTalentPresetName(preset int32) {
// 	packet := &c2l.FTalentPresetNameUnset{
// 		Preset: preset,
// 	}

// 	this.request("/secure/talent/unsetPresetName", packet, this.onTalentUnsetPresetName)
// }

// func (this *FKaiju) ItemCombine(receipe int32, tryCnt int32) {
// 	packet := &c2l.FItemCombine{}
// 	packet.Recipe = receipe
// 	packet.TryCnt = tryCnt

// 	this.request("/secure/item/combine", packet, this.onItemCombine)
// }

// func (this *FKaiju) ItemDpTransform(itemNo cms.FItemNo) {
// 	packet := &c2l.FItemDpTransform{
// 		ItemNo: itemNo,
// 	}

// 	this.request("/secure/item/dpTransform", packet, this.onItemDpTransform)
// }

// func (this *FKaiju) ItemCancelDpTransform(itemNo cms.FItemNo) {
// 	packet := &c2l.FItemCancelDpTransform{
// 		ItemNo: itemNo,
// 	}

// 	this.request("/secure/item/cancelDpTransform", packet, this.onItemCancelDpTransform)
// }

// func (this *FKaiju) ItemUnbox(fromItemNo cms.FItemNo, fromAmount int, toItemNo cms.FItemNo) {
// 	packet := &c2l.FItemUnbox{
// 		FromItemNo: fromItemNo,
// 		FromAmount: int32(fromAmount),
// 		ToItemNo:   toItemNo,
// 	}
// 	this.request("/secure/item/unbox", packet, this.onItemUnbox)
// }

// func (this *FKaiju) ItemChangeLock(itemId cms.FItemId, itemLock cms.EItemLock, locked bool) {
// 	packet := &c2l.FItemChangeLock{
// 		ItemId:   itemId,
// 		ItemLock: itemLock,
// 		Locked:   locked,
// 	}

// 	this.request("/secure/item/changeLock", packet, this.onItemChangeLock)
// }

// func (this *FKaiju) ItemEnchantOpt(itemId cms.FItemId) {
// 	packet := &c2l.FItemEnchantOpt{
// 		ItemId: itemId,
// 	}

// 	this.request("/secure/item/enchantOpt", packet, this.onItemEnchantOpt)
// }

// func (this *FKaiju) EquipRewards(ids []cms.FItemId) {
// 	packet := &c2l.FEquipRewards{
// 		ItemIds: ids,
// 	}

// 	this.request("/secure/item/equipRewards", packet, this.onEquipRewards)
// }

// func (this *FKaiju) SetEquip(packet *c2l.FEquipSet) {
// 	this.request("/secure/item/setEquip", packet, this.onSetEquip)
// }

// func (this *FKaiju) EquipEnchant(ids []cms.FItemId, tillEnd bool) {
// 	packet := &c2l.FEquipEnchant{
// 		ItemIds: ids,
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/item/enchantEquip", packet, this.onEnchantEquip)
// }

// func (this *FKaiju) EquipEnchantWithCommon(id cms.FItemId) {
// 	packet := &c2l.FEquipEnchantWithCommon{
// 		ItemId: id,
// 	}

// 	this.request("/secure/item/enchantEquipWithCommon", packet, this.onEquipEnchantWithCommon)
// }

// func (this *FKaiju) EquipEnchantMaxLv(ids []cms.FItemId, tillEnd bool) {
// 	packet := &c2l.FEquipMaxLvEnchant{
// 		ItemIds: ids,
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/item/enchantMaxLvEquip", packet, this.onEnchantMaxLvEquip)
// }

// func (this *FKaiju) EnchantWeaponMastery(masteryType cms.EWeaponMasteryType, masterySlot int32, itemAmount int32) {
// 	packet := &c2l.FWeaponMasteryEnchant{
// 		MasteryType: masteryType,
// 		MasterySlot: masterySlot,
// 		ItemAmount:  itemAmount,
// 	}

// 	this.request("/secure/hero/weaponMastery/enchant", packet, this.onEnchantWeaponMastery)
// }

// func (this *FKaiju) ResetWeaponMastery(wmType cms.EWeaponMasteryType) {
// 	packet := &c2l.FWeaponMasteryReset{
// 		MasteryType: wmType,
// 	}

// 	this.request("/secure/hero/weaponMastery/reset", packet, this.onResetWeaponMastery)
// }

// func (this *FKaiju) HeroMasekiAlchemyStartCreate() {
// 	packet := &c2l.FHeroMasekiAlchemyStartCreate{}

// 	this.request("/secure/hero/masekiAlchemy/startCreate", packet,
// 		this.onHeroMasekiAlchemyStartCreate)
// }

// func (this *FKaiju) HeroMasekiAlchemyFinishCreate() {
// 	packet := &c2l.FHeroMasekiAlchemyFinishCreate{}

// 	this.request("/secure/hero/masekiAlchemy/finishCreate", packet,
// 		this.onHeroMasekiAlchemyFinishCreate)
// }

// func (this *FKaiju) HeroMasekiAlchemyEnchant() {
// 	myMa := this.store.User.MasekiAlchemy
// 	packet := &c2l.FHeroMasekiAlchemyEnchant{
// 		CurGrade: int32(myMa.Grade),
// 		CurLv:    int32(myMa.Lv),
// 		CurStep:  int32(myMa.Step),
// 	}

// 	this.request("/secure/hero/masekiAlchemy/enchant", packet, this.onHeroMasekiAlchemyEnchant)
// }

// func (this *FKaiju) HeroLumiSetPresetName(preset int32, name string) {
// 	packet := &c2l.FHeroLumiSetPresetName{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/hero/lumi/setPresetName", packet, this.onHeroLumiSetPresetName)
// }

// func (this *FKaiju) HeroLumiGazua(preset int32, numSlots int32) {
// 	packet := &c2l.FHeroLumiGazua{
// 		Preset:           preset,
// 		NumUnlockedSlots: numSlots,
// 	}

// 	this.request("/secure/hero/lumi/gazua", packet, this.onHeroLumiGazua)
// }

// func (this *FKaiju) HeroLumiChangeLock(preset, slotIndex int32, locked bool) {
// 	packet := &c2l.FHeroLumiChangeLock{
// 		Preset:    preset,
// 		SlotIndex: slotIndex,
// 		Locked:    locked,
// 	}

// 	this.request("/secure/hero/lumi/changeLock", packet, this.onHeroLumiChangeLock)
// }

// func (this *FKaiju) HeroLumiGetLvReward() {
// 	packet := &c2l.FHeroLumiGetLvReward{
// 		LvToReward: this.store.User.Lumi.RewardedLv + 1,
// 	}

// 	this.request("/secure/hero/lumi/getLvReward", packet, this.onHeroLumiGetLvReward)
// }

// func (this *FKaiju) HeroCollectionUnlock(no cms.FCollectionNo) {
// 	packet := &c2l.FHeroCollectionUnlock{
// 		No: no,
// 	}

// 	this.request("/secure/hero/collection/unlock", packet, this.onHeroCollectionUnlock)
// }

// func (this *FKaiju) HeroCollectionEnchantStar(no cms.FCollectionNo) {
// 	packet := &c2l.FHeroCollectionEnchantStar{
// 		No: no,
// 	}

// 	this.request("/secure/hero/collection/enchantStar", packet, this.onHeroCollectionEnchantStar)
// }

// func (this *FKaiju) HeroCollectionEnchantLv(no cms.FCollectionNo) {
// 	packet := &c2l.FHeroCollectionEnchantLv{
// 		No: no,
// 	}

// 	this.request("/secure/hero/collection/enchantLv", packet, this.onHeroCollectionEnchantLv)
// }

// func (this *FKaiju) SkillRewards(ids []cms.FItemId) {
// 	packet := &c2l.FSkillRewards{
// 		ItemIds: ids,
// 	}

// 	this.request("/secure/skill/rewards", packet, this.onSkillRewards)
// }

// func (this *FKaiju) SkillEnchant(ids []cms.FItemId, tillEnd bool) {
// 	packet := &c2l.FSkillEnchant{
// 		ItemIds: ids,
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/skill/enchant", packet, this.onSkillEnchant)
// }

// func (this *FKaiju) SkillEnchantMaxLv(ids []cms.FItemId, tillEnd bool) {
// 	packet := &c2l.FSkillMaxLvEnchant{
// 		ItemIds: ids,
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/skill/enchantMaxLv", packet, this.onSkillEnchantMaxLv)
// }

// func (this *FKaiju) SkillSetSkillPreset(skillPreset co.FSkillPreset) {
// 	packet := &c2l.FSkillSetPreset{
// 		SkillPreset: skillPreset,
// 	}

// 	this.request("/secure/skill/setPreset", packet, this.onSkillSetPreset)
// }

// func (this *FKaiju) SkillSetPresetName(preset int32, name string) {
// 	packet := &c2l.FSkillSetPresetName{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/skill/setPresetName", packet, this.onSkillSetPresetName)
// }

// func (this *FKaiju) SkillUnsetPresetName(preset int32) {
// 	packet := &c2l.FSkillUnsetPresetName{
// 		Preset: preset,
// 	}

// 	this.request("/secure/skill/unsetPresetName", packet, this.onSkillUnsetPresetName)
// }

// func (this *FKaiju) MateSetPresetName(preset int32, name string) {
// 	packet := &c2l.FMateSetPresetName{
// 		Preset: preset,
// 		Name:   name,
// 	}

// 	this.request("/secure/mate/setPresetName", packet, this.onMateSetPresetName)
// }

// func (this *FKaiju) MateSetPresetFlag(preset int32, flag int8) {
// 	packet := &c2l.FMateSetPresetFlag{
// 		Preset: preset,
// 		Flag:   flag,
// 	}

// 	this.request("/secure/mate/setPresetFlag", packet, this.onMateSetPresetFlag)
// }

// func (this *FKaiju) MateSetPresetSlots(preset int32, girlSlots, lordSlots []cms.FMateNo) error {
// 	packet := &c2l.FMateSetPresetSlots{
// 		Preset:    preset,
// 		GirlSlots: girlSlots,
// 		LordSlots: lordSlots,
// 	}

// 	this.request("/secure/mate/setPresetSlots", packet, this.onMateSetPresetSlots)
// 	return this.GetLastErr()
// }

// func (this *FKaiju) MateWearCos(mateNo cms.FMateNo, cosNo cms.FMateCosNo) {
// 	packet := &c2l.FMateWearCos{
// 		MateNo: mateNo,
// 		CosNo:  cosNo,
// 	}

// 	this.request("/secure/mate/wearCos", packet, this.onMateWearCos)
// }

// func (this *FKaiju) MateBuyCos(mateNo cms.FMateNo, cosNo cms.FMateCosNo) {
// 	packet := &c2l.FMateBuyCos{
// 		MateNo: mateNo,
// 		CosNo:  cosNo,
// 	}

// 	this.request("/secure/mate/buyCos", packet, this.onMateBuyCos)
// }

// func (this *FKaiju) MateSetSpCoolSec(mateNo cms.FMateNo, coolSec int32) {
// 	packet := &c2l.FMateSetSpCoolSec{
// 		MateNo:    mateNo,
// 		SpCoolSec: coolSec,
// 	}

// 	this.request("/secure/mate/setSpCoolSec", packet, this.onMateSetSpCoolSec)
// }

// func (this *FKaiju) MateSetPlacement(mateNo cms.FMateNo, placement int32) {
// 	packet := &c2l.FMateSetPlacement{
// 		MateNo:    mateNo,
// 		Placement: placement,
// 	}

// 	this.request("/secure/mate/setPlacement", packet, this.onMateSetPlacement)
// }

// func (this *FKaiju) MateLearnSkill() {
// 	packet := &c2l.FMateLearnSkill{}

// 	this.request("/secure/mate/learnSkill", packet, this.onMateLearnSkill)
// }

// func (this *FKaiju) MateEnchantSkill(itemId cms.FItemId) {
// 	packet := &c2l.FMateEnchantSkill{
// 		ItemId: itemId,
// 	}

// 	this.request("/secure/mate/enchantSkill", packet, this.onMateEnchantSkill)
// }

// func (this *FKaiju) MateResetSkill(itemId cms.FItemId) {
// 	packet := &c2l.FMateResetSkill{
// 		ItemId: itemId,
// 	}

// 	this.request("/secure/mate/resetSkill", packet, this.onMateResetSkill)
// }

// func (this *FKaiju) MateResetSkillAll() {
// 	packet := &c2l.FMateResetSkillAll{}

// 	this.request("/secure/mate/resetSkillAll", packet, this.onMateResetSkillAll)
// }

// func (this *FKaiju) MateSetSkillSlot(mateNo cms.FMateNo, slot int32, skillNo cms.FMateSkillNo) {
// 	packet := &c2l.FMateSetSkillSlot{
// 		MateNo:  mateNo,
// 		Slot:    slot,
// 		SkillNo: skillNo,
// 	}

// 	this.request("/secure/mate/setSkillSlot", packet, this.onMateSetSkillSlot)
// }

// func (this *FKaiju) MateUnsetSkillSlot(mateNo cms.FMateNo, slot int32) {
// 	packet := &c2l.FMateUnsetSkillSlot{
// 		MateNo: mateNo,
// 		Slot:   slot,
// 	}

// 	this.request("/secure/mate/unsetSkillSlot", packet, this.onMateUnsetSkillSlot)
// }

// func (this *FKaiju) MateEnchantGear(mateNo cms.FMateNo, slotType cms.EMateGearSlotType,
// 	tillEnd bool) {

// 	packet := &c2l.FMateEnchantGear{
// 		MateNo:   mateNo,
// 		SlotType: slotType,
// 		TillEnd:  tillEnd,
// 	}

// 	this.request("/secure/mate/enchantGear", packet, this.onMateEnchantGear)
// }

// func (this *FKaiju) MateResetGear(mateNo cms.FMateNo, slotType cms.EMateGearSlotType) {
// 	packet := &c2l.FMateResetGear{
// 		MateNo:   mateNo,
// 		SlotType: slotType,
// 	}

// 	this.request("/secure/mate/resetGear", packet, this.onMateResetGear)
// }

// func (this *FKaiju) MateResetGearAll() {
// 	packet := &c2l.FMateResetGearAll{}

// 	this.request("/secure/mate/resetGearAll", packet, this.onMateResetGearAll)
// }

// func (this *FKaiju) MateEnchant(mateNo cms.FMateNo, useCommon bool) {
// 	packet := &c2l.FMateEnchant{
// 		MateNo:        mateNo,
// 		UseCommonItem: useCommon,
// 	}

// 	this.request("/secure/mate/enchant", packet, this.onMateEnchant)
// }

// func (this *FKaiju) MateEnchantMaxLv(mateNo cms.FMateNo) {
// 	packet := &c2l.FMateEnchantMaxLv{
// 		MateNo: mateNo,
// 	}

// 	this.request("/secure/mate/enchantMaxLv", packet, this.onMateEnchantMaxLv)
// }

// func (this *FKaiju) MateCommonLvUp(tillEnd bool) {
// 	packet := &c2l.FMateCommonLvUp{
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/mate/commonLvUp", packet, this.onMateCommonLvUp)
// }

// func (this *FKaiju) MateDuelLvUp(tillEnd bool) {
// 	packet := &c2l.FMateDuelLvUp{
// 		TillEnd: tillEnd,
// 	}

// 	this.request("/secure/mate/duelLvUp", packet, this.onMateDuelLvUp)
// }

// func (this *FKaiju) CheckInGetDailyReward(no cms.FDailyRewardPackNo) {
// 	packet := &c2l.FCheckInGetDailyReward{
// 		No:           no,
// 		ResetCounter: int32(this.store.CheckIn.MapByDaily[no].ResetCounter),
// 	}

// 	this.request("/secure/checkin/getDailyReward", packet, this.onCheckInGetDailyReward)
// }

// func (this *FKaiju) CheckInGetOnlineReward(no cms.FTimeRewardPackNo) {
// 	packet := &c2l.FCheckInGetOnlineReward{
// 		No: no,
// 	}

// 	this.request("/secure/checkin/getOnlineReward", packet, this.onCheckInGetOnlineReward)
// }

// func (this *FKaiju) CheckInGetOnlineAdReward(no cms.FTimeRewardPackNo,
// 	ticketNo cms.FContentTicketNo) {
// 	packet := &c2l.FCheckInGetOnlineAdReward{
// 		No:         no,
// 		AdTicketNo: ticketNo,
// 	}

// 	this.request("/secure/checkin/getOnlineAdReward", packet, this.onCheckInGetOnlineAdReward)
// }

// func (this *FKaiju) CheckInGetOfflineAdReward(no cms.FTimeRewardPackNo) {
// 	packet := &c2l.FCheckInGetOfflineAdReward{
// 		No:         no,
// 		AdTicketNo: cms.GetOfflineRewardPackRow(no).ContentTicketNo,
// 	}

// 	this.request("/secure/checkin/getOfflineAdReward", packet, this.onCheckInGetOfflineAdReward)
// }

// func (this *FKaiju) CheckInSpinRoulette(no cms.FRoulettePackNo) {
// 	packet := &c2l.FCheckInSpinRoulette{
// 		PackNo:       no,
// 		ItemTicketNo: cms.RoulettePack[no].ContentTicketNo,
// 	}

// 	this.request("/secure/checkin/spinRoulette", packet, this.onCheckInSpinRoulette)
// }

// func (this *FKaiju) ShopBuy(entry *genv.FShopEntry, count int) {
// 	packet := &c2l.FShopBuy{
// 		No:           entry.Row.No,
// 		ResetCounter: int32(entry.ResetCounter),
// 		FromBuyCount: int32(entry.BuyCount),
// 		ToBuyCount:   int32(entry.BuyCount + count),
// 	}

// 	this.request("/secure/shop/buy", packet, this.onShopBuy)
// }

// func (this *FKaiju) ShopBuyCacheItem(entry *genv.FShopEntry, count int, iapReceipt co.FIapReceipt) {
// 	packet := &c2l.FShopBuy{
// 		No:           entry.Row.No,
// 		ResetCounter: int32(entry.ResetCounter),
// 		FromBuyCount: int32(entry.BuyCount),
// 		ToBuyCount:   int32(entry.BuyCount + count),
// 		IapReceipt:   iapReceipt,
// 	}

// 	this.request("/secure/shop/buy", packet, this.onShopBuy)
// }

// func (this *FKaiju) ShopBuyDiamondItem(entry *genv.FShopEntry, count int) {
// 	packet := &c2l.FShopBuy{
// 		No:           entry.Row.No,
// 		ResetCounter: int32(entry.ResetCounter),
// 		FromBuyCount: int32(entry.BuyCount),
// 		ToBuyCount:   int32(entry.BuyCount + count),
// 		UseDiamond:   true,
// 	}

// 	this.request("/secure/shop/buy", packet, this.onShopBuy)
// }

// func (this *FKaiju) ShopDominoDealOpen(packNo cms.FDominoDealPackNo) {
// 	packet := &c2l.FShopDominoDealOpen{
// 		PackNo: packNo,
// 	}

// 	this.request("/secure/shop/dominoDealOpen", packet, this.onShopDominoDealOpen)
// }

// func (this *FKaiju) TrackEventGazua(summonPackRow *cms.FSummonEventPackRow, tryOne bool) {
// 	var packet *c2l.FTrackEventGazua
// 	packRow := summonPackRow.EventTemplateNoRow.EventTemplatePackNoRow
// 	if tryOne {
// 		packet = &c2l.FTrackEventGazua{
// 			PackNo:     packRow.No,
// 			CostItemNo: packRow.SummonTemplateNoRows[0].SummonEventPackNoRow.ItemNo,
// 			CostAmount: packRow.SummonTemplateNoRows[0].SummonEventPackNoRow.Amount,
// 		}
// 	} else {
// 		packet = &c2l.FTrackEventGazua{
// 			PackNo:     packRow.No,
// 			CostItemNo: packRow.SummonTemplateNoRows[0].SummonEventPackNoRow.Item2No,
// 			CostAmount: packRow.SummonTemplateNoRows[0].SummonEventPackNoRow.Amount2,
// 		}
// 	}

// 	if len(packRow.SummonTemplateNoRows) > 1 {
// 		packet.SummonPackNo = summonPackRow.No
// 	}

// 	this.request("/secure/track/event/gazua", packet, this.onTrackEventGazua)
// }

// func (this *FKaiju) TrackEventSelectSummonItem(summonPackRow *cms.FSummonEventPackRow,
// 	selectedNo cms.FSummonEventItemNo) {

// 	packRow := summonPackRow.EventTemplateNoRow.EventTemplatePackNoRow

// 	packet := &c2l.FTrackEventSelectSummonItem{
// 		PackNo:     packRow.No,
// 		SelectedNo: selectedNo,
// 	}

// 	if len(packRow.SummonTemplateNoRows) > 1 {
// 		packet.SummonPackNo = summonPackRow.No
// 	}

// 	this.request("/secure/track/event/selectSummonItem", packet, this.onTrackEventSelectSummonItem)
// }

// func (this *FKaiju) TrackEventGetSummonAccReward(summonPackRow *cms.FSummonEventPackRow) {
// 	packRow := summonPackRow.EventTemplateNoRow.EventTemplatePackNoRow

// 	packet := &c2l.FTrackEventGetSummonAccReward{
// 		PackNo: packRow.No,
// 	}

// 	if len(packRow.SummonTemplateNoRows) > 1 {
// 		packet.SummonPackNo = summonPackRow.No
// 	}

// 	this.request("/secure/track/event/getSummonAccReward", packet,
// 		this.onTrackEventGetSummonAccReward)
// }

// func (this *FKaiju) TrackEventPassDeposit(packetRow *cms.FEventTemplatePackRow, amt int) {
// 	packet := &c2l.FTrackEventPassDeposit{
// 		EventTemplatePackNo: packetRow.No,
// 		Amount:              int32(amt),
// 	}

// 	this.request("/secure/track/event/passDeposit", packet, this.onTrackEventPassDeposit)
// }

// func (this *FKaiju) TrackPassGetReward(packetRow *cms.FPassPackRow) {
// 	packet := &c2l.FTrackPassGetReward{
// 		PassPackNo: packetRow.No,
// 	}

// 	this.request("/secure/track/pass/getReward", packet, this.onTrackPassGetReward)
// }

// func (this *FKaiju) TrackPassGetAccReward(packetRow *cms.FPassPackRow) {
// 	packet := &c2l.FTrackPassGetAccReward{
// 		PassPackNo: packetRow.No,
// 	}

// 	this.request("/secure/track/pass/getAccReward", packet, this.onTrackPassGetAccReward)
// }

// func (this *FKaiju) CheatCompletePassQuest(passPackNo cms.FPassPackNo, questNo cms.FQuestNo) {
// 	packet := &c2l.FCheatCompletePassQuest{
// 		PassPackNo: passPackNo,
// 		QuestNo:    questNo,
// 	}

// 	this.request("/secure/cheat/completePassQuest", packet, this.onCheatCompletePassQuest)
// }

// func (this *FKaiju) CheatCompleteQuest(questPackNo cms.FQuestPackNo, questNo cms.FQuestNo) {
// 	packet := &c2l.FCheatCompleteQuest{
// 		QuestPackNo: questPackNo,
// 		QuestNo:     questNo,
// 	}

// 	this.request("/secure/cheat/completeQuest", packet, this.onCheatCompleteQuest)
// }

// func (this *FKaiju) TrackPassRewardQuest(passPackNo cms.FPassPackNo, questNo cms.FQuestNo) {
// 	packet := &c2l.FTrackPassRewardQuest{
// 		PassPackNo: passPackNo,
// 		QuestNo:    questNo,
// 	}

// 	this.request("/secure/track/pass/rewardQuest", packet, this.onTrackPassRewardQuest)
// }

// func (this *FKaiju) TrackQuestReward(questPackNo cms.FQuestPackNo, questNo cms.FQuestNo) {
// 	packet := &c2l.FTrackQuestReward{
// 		QuestPackNo: questPackNo,
// 		QuestNo:     questNo,
// 	}

// 	this.request("/secure/track/quest/reward", packet, this.onTrackQuestReward)
// }

// func (this *FKaiju) TrackGuideQuestReward() {
// 	packet := &c2l.FTrackGuideQuestReward{}

// 	this.request("/secure/track/guide/reward", packet, this.onTrackGuideQuestReward)
// }

// func (this *FKaiju) ReqDgStatus() {
// 	packet := &c2l.FDgStatus{}

// 	this.request("/secure/dg/status", packet, this.onDgStatus)
// }

// func (this *FKaiju) TrackCouponRedeem(code string) {
// 	packet := &c2l.FTrackCouponRedeem{
// 		RedeemCode: code,
// 	}

// 	this.request("/secure/track/coupon/redeem", packet, this.onTrackCouponRedeem)
// }

// func (this *FKaiju) PvpArenaRegister(girlCombatPower, lordCombatPower float64) {
// 	packet := &c2l.FPvpArenaRegister{
// 		GirlCombatPower: girlCombatPower,
// 		LordCombatPower: lordCombatPower,
// 	}

// 	this.store.User.GirlCombatPower = girlCombatPower
// 	this.store.User.LordCombatPower = lordCombatPower

// 	this.request("/secure/pvp/arena/register", packet, this.onPvpArenaRegister)
// }

// func (this *FKaiju) PvpArenaHome() {
// 	packet := &c2l.FPvpArenaHome{
// 		GirlCombatPower: this.store.User.GirlCombatPower,
// 		LordCombatPower: this.store.User.LordCombatPower,
// 	}

// 	this.request("/secure/pvp/arena/home", packet, this.onPvpArenaHome)
// }

// func (this *FKaiju) PvpArenaGetCandidates(rtype cms.ERankingType) {
// 	packet := &c2l.FPvpArenaGetCandidates{
// 		ArenaPackNo: cms.RankingPackRowsByType[rtype].ArenaPackNo,
// 	}

// 	this.request("/secure/pvp/arena/candidates", packet, this.onPvpArenaGetCandidates)
// }

// func (this *FKaiju) PvpArenaEnter(oppIndex int) {
// 	myArena := this.store.User.Pvp.Arena
// 	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]
// 	packet := &c2l.FPvpArenaEnter{
// 		ArenaPackNo: rankingPackRow.ArenaPackNo,
// 		UserId:      myArena.Candidates[oppIndex].UserId,
// 	}

// 	myArena.OppId = packet.UserId

// 	this.request("/secure/pvp/arena/enter", packet, this.onPvpArenaEnter)
// }

// func (this *FKaiju) PvpArenaEnterByOppId(oppId cms.FUserId) {
// 	myArena := this.store.User.Pvp.Arena
// 	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]
// 	packet := &c2l.FPvpArenaEnter{
// 		ArenaPackNo: rankingPackRow.ArenaPackNo,
// 		UserId:      oppId,
// 		IsRevenge:   true,
// 	}

// 	myArena.OppId = packet.UserId

// 	this.request("/secure/pvp/arena/enter", packet, this.onPvpArenaEnter)
// }

// func (this *FKaiju) PvpArenaWin() {
// 	myArena := this.store.User.Pvp.Arena
// 	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]
// 	packet := &c2l.FPvpArenaWin{
// 		ArenaPackNo: rankingPackRow.ArenaPackNo,
// 		UserId:      myArena.OppId,
// 	}

// 	this.request("/secure/pvp/arena/win", packet, this.onPvpArenaWin)
// }

// func (this *FKaiju) PvpArenaLose() {
// 	myArena := this.store.User.Pvp.Arena
// 	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]
// 	packet := &c2l.FPvpArenaLose{
// 		ArenaPackNo: rankingPackRow.ArenaPackNo,
// 		UserId:      myArena.OppId,
// 	}

// 	this.request("/secure/pvp/arena/lose", packet, this.onPvpArenaLose)
// }

// func (this *FKaiju) ReqDgEnterAnt(antPackNo cms.FDgAntPackNo) {
// 	packet := &c2l.FDgEnterAnt{
// 		AntPackNo: antPackNo,
// 	}

// 	this.request("/secure/dg/ant/enter", packet, this.onDgEnterAnt)
// }

// func (this *FKaiju) ReqDgWinAnt(antPackNo cms.FDgAntPackNo) {
// 	ant := this.store.Dungeon.Ants[antPackNo]

// 	packet := &c2l.FDgWinAnt{
// 		AntPackNo: antPackNo,
// 		StageNo:   ant.CurrentStageRow.No,
// 	}

// 	this.request("/secure/dg/ant/win", packet, this.onDgWinAnt)
// }

// func (this *FKaiju) ReqDgLoseAnt(antPackNo cms.FDgAntPackNo) {
// 	ant := this.store.Dungeon.Ants[antPackNo]

// 	packet := &c2l.FDgLoseAnt{
// 		AntPackNo: antPackNo,
// 		StageNo:   ant.CurrentStageRow.No,
// 	}

// 	this.request("/secure/dg/ant/lose", packet, this.onDgLoseAnt)
// }

// func (this *FKaiju) ReqDgAntReward(antPackNo cms.FDgAntPackNo, questState int32) {
// 	packet := &c2l.FDgAntRewards{
// 		AntPackNo:  antPackNo,
// 		QuestState: questState,
// 	}

// 	this.request("/secure/dg/ant/rewards", packet, this.onDgAntRewards)
// }

// func (this *FKaiju) ReqDgSweepAnt(antPackNo cms.FDgAntPackNo) {
// 	packet := &c2l.FDgSweepAnt{
// 		AntPackNo: antPackNo,
// 	}

// 	this.request("/secure/dg/ant/sweep", packet, this.onDgSweepAnt)
// }

// func (this *FKaiju) ReqDgStartTraining(trainingNo cms.FDgTrainingNo) {
// 	packet := &c2l.FDgStartTraining{
// 		TrainingNo: trainingNo,
// 	}

// 	this.request("/secure/dg/ant/startTraining", packet, this.onDgStartTraining)
// }

// func (this *FKaiju) ReqDgFinishTraining(trainingNo cms.FDgTrainingNo) {
// 	packet := &c2l.FDgFinishTraining{
// 		TrainingNo: trainingNo,
// 	}

// 	this.request("/secure/dg/ant/finishTraining", packet, this.onDgFinishTraining)
// }

// func (this *FKaiju) ReqDgBoostTraining(trainingNo cms.FDgTrainingNo) {
// 	packet := &c2l.FDgBoostTraining{
// 		TrainingNo: trainingNo,
// 	}

// 	this.request("/secure/dg/ant/boostTraining", packet, this.onDgBoostTraining)
// }

// func (this *FKaiju) ReqDgInstantFinishTraining(trainingNo cms.FDgTrainingNo) {
// 	packet := &c2l.FDgInstantFinishTraining{
// 		TrainingNo: trainingNo,
// 	}

// 	this.request("/secure/dg/ant/instantFinishTraining", packet, this.onDgInstantFinishTraining)
// }

// func (this *FKaiju) ReqDgJoinAntCamping(antPackNo cms.FDgAntPackNo, slot int32, mateNo cms.FMateNo) {
// 	packet := &c2l.FDgJoinAntCamping{
// 		AntPackNo: antPackNo,
// 		Slot:      slot,
// 		MateNo:    mateNo,
// 	}

// 	this.request("/secure/dg/ant/joinCamping", packet, this.onDgJoinAntCamping)
// }

// func (this *FKaiju) ReqEstimateAntCampingRewards(antPackNo cms.FDgAntPackNo, slot int32) {
// 	packet := &c2l.FDgEstimateAntCampingRewards{
// 		AntPackNo: antPackNo,
// 		Slot:      slot,
// 	}

// 	this.request("/secure/dg/ant/estimateCampingRewards", packet, this.onDgEstimateAntCampingRewards)
// }

// func (this *FKaiju) ReqConfirmAntCampingRewards(antPackNo cms.FDgAntPackNo, slots []int32) {
// 	packet := &c2l.FDgConfirmAntCampingRewards{
// 		AntPackNo: antPackNo,
// 		Slots:     slots,
// 	}

// 	this.request("/secure/dg/ant/confirmCampingRewards", packet, this.onDgConfirmAntCampingRewards)
// }

// func (this *FKaiju) ReqDgBuyFacility(facilityNo cms.FDgAnt04No) {
// 	packet := &c2l.FDgBuyFacility{
// 		FacilityNo: facilityNo,
// 	}

// 	this.request("/secure/dg/ant/buyFacility", packet, this.onDgBuyFacility)
// }

// func (this *FKaiju) ReqDgEnchantFacility(facilityNo cms.FDgAnt04No) {
// 	packet := &c2l.FDgEnchantFacility{
// 		FacilityNo: facilityNo,
// 	}

// 	this.request("/secure/dg/ant/enchantFacility", packet, this.onDgEnchantFacility)
// }

// func (this *FKaiju) ReqDgStartReyjaPlay(startedUs cms.FI64Id) {
// 	packet := &c2l.FDgStartReyjaPlay{
// 		StartedUs: startedUs,
// 	}

// 	this.request("/secure/dg/ant/startReyjaPlay", packet, this.onDgStartReyjaPlay)
// }

// func (this *FKaiju) ReqDgEndReyjaPlay(itemCnt int32) {
// 	packet := &c2l.FDgEndReyjaPlay{
// 		RewardCount: itemCnt,
// 	}

// 	this.request("/secure/dg/ant/endReyjaPlay", packet, this.onDgEndReyjaPlay)
// }

// func (this *FKaiju) ReqDgEnchantShelter() {
// 	packet := &c2l.FDgEnchantShelter{}

// 	this.request("/secure/dg/ant/enchantShelter", packet, this.onDgEnchantShelter)
// }

// func (this *FKaiju) ReqDgEndFreyja(antPackNo cms.FDgAntPackNo, damage float64, lv int32) {
// 	packet := &c2l.FDgEndFreyja{
// 		ActPackNo: antPackNo,
// 		Damage:    damage,
// 		BossLv:    lv,
// 	}

// 	this.request("/secure/dg/ant/endFreyja", packet, this.onDgEndFreyja)
// }

// func (this *FKaiju) ReqDgEstimateFreyjaRewards() {
// 	packet := &c2l.FDgEstimateFreyjaRewards{}

// 	this.request("/secure/dg/ant/estimateFreyjaRewards", packet, this.onDgEstimateFreyjaRewards)
// }

// func (this *FKaiju) ReqDgConfirmFreyjaRewards(all bool, antPackNo cms.FDgAntPackNo, nos []cms.FChallengeRewardNo) {
// 	packet := &c2l.FDgConfirmFreyjaRewards{
// 		ReceiveAll: all,
// 		AntPackNo:  antPackNo,
// 		Selected:   nos,
// 	}

// 	this.request("/secure/dg/ant/confirmFreyjaRewards", packet, this.onDgConfirmFreyjaRewards)
// }

// func (this *FKaiju) ReqDgEnterMain(mainCatNo cms.FDgMainCategoryNo, step int32) {
// 	packet := &c2l.FDgEnterMain{
// 		MainCatNo: mainCatNo,
// 		Step:      step,
// 	}

// 	this.request("/secure/dg/main/enter", packet, this.onDgEnterMain)
// }

// func (this *FKaiju) ReqDgWinMain(mainCatNo cms.FDgMainCategoryNo) {
// 	dgMain, _ := this.store.Dungeon.Mains[mainCatNo]

// 	packet := &c2l.FDgWinMain{
// 		MainCatNo: mainCatNo,
// 		StageNo:   dgMain.GetStageNo(),
// 	}

// 	this.request("/secure/dg/main/win", packet, this.onDgWinMain)
// }

// func (this *FKaiju) ReqDgLoseMain(mainCatNo cms.FDgMainCategoryNo) {
// 	dgMain, _ := this.store.Dungeon.Mains[mainCatNo]

// 	packet := &c2l.FDgLoseMain{
// 		MainCatNo: mainCatNo,
// 		StageNo:   dgMain.GetStageNo(),
// 	}

// 	this.request("/secure/dg/main/lose", packet, this.onDgLoseMain)
// }

// func (this *FKaiju) ReqDgEnterMainRaid(mainCatNo cms.FDgMainCategoryNo) {
// 	packet := &c2l.FDgEnterMainRaid{
// 		MainCatNo: mainCatNo,
// 	}

// 	this.request("/secure/dg/main/enterRaid", packet, this.onDgEnterMainRaid)
// }

// func (this *FKaiju) ReqDgEndMainRaid(mainCatNo cms.FDgMainCategoryNo, bossLv int32, damage float64) {
// 	packet := &c2l.FDgEndMainRaid{
// 		MainCatNo: mainCatNo,
// 		BossLv:    bossLv,
// 		Damage:    damage,
// 	}

// 	this.request("/secure/dg/main/endRaid", packet, this.onDgEndMainRaid)
// }

// func (this *FKaiju) ReqDgSweepMain(mainCatNo cms.FDgMainCategoryNo, step int32) {
// 	packet := &c2l.FDgSweepMain{
// 		MainCatNo: mainCatNo,
// 		Step:      step,
// 	}

// 	this.request("/secure/dg/main/sweep", packet, this.onDgSweepMain)
// }

// func (this *FKaiju) ReqDgEnterEvent(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo, step int32) {
// 	packet := &c2l.FDgEnterEvent{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 		Step:           step,
// 	}

// 	this.request("/secure/dg/event/enter", packet, this.onDgEnterEvent)
// }

// func (this *FKaiju) ReqDgWinEvent(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) {
// 	evt := this.store.Track.GetDungeon(evtTemplPackNo, evtCatNo)

// 	packet := &c2l.FDgWinEvent{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 		StageNo:        evt.GetStageNo(),
// 	}

// 	this.request("/secure/dg/event/win", packet, this.onDgWinEvent)
// }

// func (this *FKaiju) ReqDgLoseEvent(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) {
// 	evt := this.store.Track.GetDungeon(evtTemplPackNo, evtCatNo)

// 	packet := &c2l.FDgLoseEvent{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 		StageNo:        evt.GetStageNo(),
// 	}

// 	this.request("/secure/dg/event/lose", packet, this.onDgLoseEvent)
// }

// func (this *FKaiju) ReqDgEnterEventRaid(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) {
// 	packet := &c2l.FDgEnterEventRaid{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 	}

// 	this.request("/secure/dg/event/enterRaid", packet, this.onDgEnterEventRaid)
// }

// func (this *FKaiju) ReqDgEndEventRaid(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo, bossLv int32, damage float64) {
// 	packet := &c2l.FDgEndEventRaid{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 		BossLv:         bossLv,
// 		Damage:         damage,
// 	}

// 	this.request("/secure/dg/event/endRaid", packet, this.onDgEndEventRaid)
// }

// func (this *FKaiju) ReqDgSweepEvent(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo, step int32) {
// 	packet := &c2l.FDgSweepEvent{
// 		EvtTemplPackNo: evtTemplPackNo,
// 		EvtCatNo:       evtCatNo,
// 		Step:           step,
// 	}

// 	this.request("/secure/dg/event/sweep", packet, this.onDgSweepEvent)
// }

// func (this *FKaiju) ReqDgGuildRaidStatus() {
// 	packet := &c2l.FDgGuildRaidStatus{}

// 	this.request("/secure/dg/guild/raidStatus", packet, this.onDgGuildRaidStatus)
// }

// func (this *FKaiju) ReqDgEnterGuildRaid(guildId cms.FGuildId, wrc int32, grNo cms.FGuildRaidNo) {
// 	packet := &c2l.FDgEnterGuildRaid{
// 		GuildId:            guildId,
// 		WeeklyResetCounter: wrc,
// 		GuildRaidNo:        grNo,
// 	}

// 	this.request("/secure/dg/guild/enterRaid", packet, this.onDgEnterGuildRaid)
// }

// func (this *FKaiju) ReqDgEndGuildRaid(guildId cms.FGuildId, wrc int32, grNo cms.FGuildRaidNo, damage float64) {
// 	packet := &c2l.FDgEndGuildRaid{
// 		GuildId:            guildId,
// 		WeeklyResetCounter: wrc,
// 		GuildRaidNo:        grNo,
// 		Damage:             damage,
// 	}

// 	this.request("/secure/dg/guild/endRaid", packet, this.onDgEndGuildRaid)
// }

// func (this *FKaiju) FetchDgGuildRaidClearRewards() {
// 	packet := &c2l.FDgFetchGuildRaidClearRewards{}

// 	this.request("/secure/dg/guild/fetchRaidClearRewards", packet, this.onDgFetchGuildRaidClearRewards)
// }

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
