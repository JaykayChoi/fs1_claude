package session

import (
	"bytes"
	"fmt"
	"io"
	"fs1/cms"
	"fs1/common/cache"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/plog"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"fs1/serr"
	"net/http"
	"runtime"
	"strconv"
	"sync"
	"sync/atomic"
	"time"

	"github.com/gin-gonic/gin"
	"github.com/gin-gonic/gin/binding"
)

type ELogoutReason uint8

const (
	LogoutReasonHandler ELogoutReason = iota
	LogoutReasonGm
	LogoutReasonRelink
	LogoutReasonRequest
	LogoutReasonDelete
	LogoutReasonDuplicate
	LogoutReasonRace
	LogoutReasonExpire
	LogoutReasonShutdown
	MaxLogoutReason
)

type fSessionIdReader func(c *gin.Context) (string, bool)
type fLogoutHandler func(session *FSession)

type FSession struct {
	mutex          sync.Mutex
	id             uint64
	idStr          string
	account        *wdb.FAccount
	user           *wdb.FUser
	client         *genv.FGameClient
	store          *genv.FStore
	loginTime      time.Time
	logoutTime     time.Time
	lastReqTime    atomic.Value
	loginDone      bool
	logoutDone     bool
	isComeback     bool
	inactiveDays   int
	expireTimer    atomic.Pointer[time.Timer]
	antiSpamLog    rtutil.FAntiSpamLog
	canLogItemDiff bool
	urlPath        string
	rng            *random.FGen
	ccuServerId    cms.FServerId
}

type fManEntry struct {
	session     *FSession
	isPreparing bool
}

type FManager struct {
	mutex               sync.RWMutex
	sessions            map[uint64]*fManEntry
	accounts            map[cms.FAccountId]*fManEntry
	users               map[cms.FUserId]*fManEntry
	nextSeq             atomic.Uint64
	sessionIdReader     fSessionIdReader
	routerLogoutHandler fLogoutHandler
	ccu                 atomic.Int32
	housekeepingQuitCh  chan struct{}
	housekeepingWg      sync.WaitGroup
}

type fReqBody struct {
	SessionId string `json:"sessionId" binding:"required"`
}

var gManager *FManager
var gCache *cache.FManager[cms.FAccountId, *genv.FStore]

var gStrsLogoutReason = [...]string{
	"handler",
	"gm",
	"relink",
	"request",
	"delete",
	"duplicate",
	"race",
	"expire",
	"shutdown",
}

func Init() {
	gManager = &FManager{
		sessions: make(map[uint64]*fManEntry),
		accounts: make(map[cms.FAccountId]*fManEntry),
		users:    make(map[cms.FUserId]*fManEntry),
	}

	if gconf.ReqMethodSessionId == gconf.SessionIdByJson {
		gManager.sessionIdReader = getSessionIdByJson
	} else {
		gManager.sessionIdReader = getSessionIdByHeader
	}

	gCache = cache.NewManager[cms.FAccountId]("AccountId",
		gconf.CacheEnabled, gconf.CacheTimeout, gconf.CacheMaxEntries, genv.NewStore)

	gManager.goHousekeeping()
}

func RegisterLogoutHandler(f fLogoutHandler) {
	gManager.routerLogoutHandler = f
}

func Shutdown() {
	gManager.stopHousekeeping()
	gManager.logoutAll()
}

func Ccu() int {
	if gManager == nil {
		return 0
	}
	return gManager.countCcu()
}

func CacheStat() *cache.FStat {
	if gCache == nil {
		return &cache.FStat{}
	}

	return gCache.Stat()
}

// only for test
func HasCache(accountId cms.FAccountId) bool {
	return gCache.Has(accountId)
}

func RemoveCache(accountId cms.FAccountId) {
	gCache.RemoveStore(accountId)
}

func IsOnline(accountId cms.FAccountId) bool {
	_, ok := gManager.getByAccountId(accountId)
	return ok
}

func IsOnlineByUserId(userId cms.FUserId) bool {
	_, ok := gManager.getByUserId(userId)
	return ok
}

func Handler(c *gin.Context) {
	if gconf.UserIntentionalDelay > 0 {
		time.Sleep(gconf.UserIntentionalDelay)
	}

	session := gManager.getByReq(c)
	session.setLastReqTime(time.Now())

	c.Set(gconf.AppShortName, session)
	c.Next()

	session.scheduleExpire()
}

func AuthRequired(c *gin.Context) {
	session := Default(c)

	_ = safeAuthRequired(c, session)
}

// shortcut to get session
func Default(c *gin.Context) *FSession {
	return c.MustGet(gconf.AppShortName).(*FSession)
}

func (this ELogoutReason) String() string {
	if this < MaxLogoutReason {
		return gStrsLogoutReason[this]
	}

	return fmt.Sprintf("ELogoutReason(%d)", this)
}

// the caller should not have the lock of the session
func Kickout(accountId cms.FAccountId, reason ELogoutReason) error {
	session, err := gManager.prepareRemove(accountId)
	if err != nil {
		return err
	}

	if session == nil {
		return nil
	}

	session.onLogout(reason)
	gManager.doRemove(session)

	return nil
}

func (this *FSession) Id() string {
	return this.idStr
}

func (this *FSession) NumId() uint64 {
	return this.id
}

func (this *FSession) Account() *wdb.FAccount {
	return this.account
}

func (this *FSession) AccountId() cms.FAccountId {
	return this.account.Id
}

func (this *FSession) NumAccountId() int {
	return int(this.AccountId())
}

func (this *FSession) AccountType() cms.EAccountType {
	return this.account.AccountType
}

func (this *FSession) SafeAccountId() cms.FAccountId {
	if this.account == nil {
		return cms.AccountIdInvalid
	} else {
		return this.account.Id
	}
}

func (this *FSession) NumSafeAccountId() int {
	return int(this.SafeAccountId())
}

func (this *FSession) AccountCreatedTime() time.Time {
	return this.account.CreatedTime
}

func (this *FSession) AccountInactiveDays() int {
	return this.inactiveDays
}

func (this *FSession) AccountIsComeback() bool {
	return this.isComeback
}

func (this *FSession) AccountComebackTime() time.Time {
	return this.account.Comeback.ComebackTime
}

func (this *FSession) UserId() cms.FUserId {
	return this.user.Id
}

func (this *FSession) SafeUserId() cms.FUserId {
	if this.user == nil {
		return cms.UserIdInvalid
	} else {
		return this.user.Id
	}
}

func (this *FSession) NumUserId() int {
	return int(this.UserId())
}

func (this *FSession) NumSafeUserId() int {
	return int(this.SafeUserId())
}

func (this *FSession) ServerId() cms.FServerId {
	return this.RegServer().ServerId
}

func (this *FSession) SafeServerId() cms.FServerId {
	if this.user == nil {
		return cms.ServerIdInvalid
	} else {
		return this.user.RegServer.ServerId
	}
}

func (this *FSession) NumServerId() int {
	return int(this.ServerId())
}

func (this *FSession) NumSafeServerId() int {
	return int(this.SafeServerId())
}

func (this *FSession) RegServer() *co.FRegServer {
	return &this.user.RegServer
}

// FS1: users 테이블에 guild 컬럼 미구현으로 주석 유지
// func (this *FSession) UserGuild() *co.FUserGuild {
// 	return &this.user.UserGuild
// }

func (this *FSession) Hack() *genv.FDetectedHack {
	return &this.account.Hack
}

func (this *FSession) UserLastLogoutTime() time.Time {
	return this.user.LogoutTime
}

// FS1: users 테이블에 last_broadcast_mail_id 컬럼 미구현으로 주석 유지
// func (this *FSession) UserLastBroadcastMailId() int {
// 	return this.user.LastBroadcastMailId
// }

// func (this *FSession) SetUserLastBroadcastMailId(mailId int) {
// 	this.user.LastBroadcastMailId = mailId
// }

func (this *FSession) Nickname() string {
	return this.store.User.Name
}

func (this *FSession) NicknameChangeCount() int {
	return this.store.User.NameChangeCount
}

func (this *FSession) HomesteadExpansionCount() int {
	return this.store.User.HomesteadExpansionCount
}

func (this *FSession) SafeNickname() string {
	if this.store == nil || this.store.User == nil {
		return ""
	} else {
		return this.store.User.Name
	}
}

// FS1: cms.FChatProfileImageNo 미생성으로 주석 처리
// func (this *FSession) ChatProfileImageNo() cms.FChatProfileImageNo {
// 	if this.store == nil {
// 		return cms.DefaultChatProfileImageRow.No
// 	} else {
// 		return this.store.User.ChatProfileImageRow.No
// 	}
// }

func (this *FSession) Region() string {
	if this.client == nil {
		return ""
	}

	return this.client.Region
}

func (this *FSession) Client() *genv.FGameClient {
	return this.client
}

func (this *FSession) Store() *genv.FStore {
	if this.store == nil {
		panic("no store")
	}

	return this.store
}

func (this *FSession) IsAuthorized() bool {
	return this.loginDone && !this.logoutDone
}

func (this *FSession) IsDevAccount() bool {
	return len(this.account.DevAccount) > 0
}

func (this *FSession) AccPlayTimeSec() int {
	if this.loginDone == true {
		d := timeop.UnixSecNow().Sub(this.loginTime)
		d += this.account.AccPlayTime
		return int(d.Seconds())
	} else {
		return int(this.account.AccPlayTime.Seconds())
	}
}

func (this *FSession) GetLastReqTime() time.Time {
	val := this.lastReqTime.Load()
	return val.(time.Time)
}

func (this *FSession) GetLoginTime() time.Time {
	return this.loginTime
}

func (this *FSession) AntiSpamLog() rtutil.FAntiSpamLog {
	return this.antiSpamLog
}

func (this *FSession) CanLogItemDiff() bool {
	return this.canLogItemDiff
}

func (this *FSession) UrlPath() string {
	return this.urlPath
}

func (this *FSession) Comeback() *genv.FComebackAccount {
	return &this.account.Comeback
}

func (this *FSession) Rng() *random.FGen {
	return this.rng
}

func (this *FSession) IsSavingRankingBlocked() bool {
	if this.AccountType() == cms.AccountTypeGm && gconf.GmForceLowestRankScore.Load() {
		return true
	}

	if !gconf.AntiHack.PunishEnabled {
		return false
	}

	return this.Hack().Color >= cms.HackColorBlack
}

func (this *FSession) Login(account *wdb.FAccount, user *wdb.FUser, client *genv.FGameClient) error {
	if err := Kickout(account.Id, LogoutReasonDuplicate); err != nil {
		return err
	}

	if account.LastLoginTime.IsZero() {
		account.LastLoginTime = account.CreatedTime
	}

	this.account = account
	this.user = user
	this.client = client
	this.id = gManager.genId()
	this.idStr = fmt.Sprintf("%v", this.id)
	this.rng = random.NewUnlocked()

	if err := gManager.prepareAdd(this); err != nil {
		return err
	}

	if err := this.onLogin(); err != nil {
		this.onLogout(LogoutReasonRace)
		gManager.doRemove(this)
		return err
	}

	gManager.doAdd(this)

	return nil
}

// call in the secure session handler who owns the lock of the session
func (this *FSession) LockedLogout(reason ELogoutReason) error {
	session, err := gManager.prepareRemove(this.AccountId())
	if err != nil {
		return err
	}

	if session == nil {
		return fmt.Errorf("impossible, missing my session")
	}

	this.lockedOnLogout(reason)
	gManager.doRemove(session)

	return nil
}

func (this *FSession) onLogin() error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	if this.logoutDone {
		return fmt.Errorf("already logout")
	}

	this.store = gCache.GetStore(this.AccountId())
	if this.store.User == nil {
		this.store.User = genv.NewUser()
	}
	if this.store.User.Name == "" {
		userProfile, err := wdb.GetProfile(this.UserId())
		if err != nil {
			// FS1: nicknames 테이블 미존재 시 빈 프로필로 진행
		} else {
			this.store.User.Name = userProfile.Name
			this.store.User.NameChangeCount = userProfile.NameChangeCount
		}
	}
	this.store.User.HomesteadExpansionCount = this.user.HomesteadExpansionCount

	this.loginTime = timeop.UnixSecNow()
	this.updateComebackOnLogin()

	if err := wdb.Login(this); err != nil {
		return err
	}

	gManager.ccu.Add(1)
	this.ccuServerId = this.RegServer().ServerId
	if !this.ccuServerId.IsInvalid() {
		genv.GIncCcu(this.ccuServerId)
	}

	this.loginDone = true

	this.antiSpamLog = rtutil.NewSessionAntiSpamLog()

	zapper.Info("Login",
		"AccountId", this.NumAccountId(),
		"UserId", this.NumUserId(),
		"ServerId", this.NumServerId(),
		"sessionId", this.Id(),
		"Nickname", this.Nickname(),
		"CreatedTime", this.AccountCreatedTime(),
		"InactiveDays", this.AccountInactiveDays(),
		"IsComeback", this.AccountIsComeback(),
	)

	return nil
}

func (this *FSession) onLogout(reason ELogoutReason) {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	this.lockedOnLogout(reason)
}

func (this *FSession) lockedOnLogout(reason ELogoutReason) {
	if !this.IsAuthorized() {
		this.logoutDone = true
		return
	}

	gManager.ccu.Add(-1)
	if !this.ccuServerId.IsInvalid() {
		genv.GDecCcu(this.RegServer().ServerId)
	}
	this.logoutDone = true

	this.logoutTime = timeop.UnixSecNow()
	playTime := this.logoutTime.Sub(this.loginTime)
	this.account.AccPlayTime += playTime

	this.flushDirtyStore()

	if gManager.routerLogoutHandler != nil {
		gManager.routerLogoutHandler(this)
	}

	err := wdb.Logout(this)
	if err != nil {
		// damn, nothing to do more
		// In test, account is deleted before lobbyd shutdown and the query fails
		if !gconf.GoTestingStarted {
			zapper.Warn("Logout query failed and ignored", "Error", err)
		}
	}

	gCache.PutStore(this.AccountId(), this.store)
	// you can't use the store anymore, make it panic if someone tries
	this.store = nil

	rtutil.ReleaseSessionAntiSpamLog(this.antiSpamLog)
	this.antiSpamLog = nil

	if gconf.IsPushdEnabled {
		if err := notifier.UnregisterUser(this.id); err != nil {
			zapper.Warn("Unregister user failed and ignored", "Error", err)
		}
	}

	zapper.Info(
		"Logout",
		"Reason", reason.String(),
		"AccountId", this.NumAccountId(),
		"UserId", this.NumUserId(),
		"SessionId", this.Id(),
		"PlayTimeSec", fmt.Sprintf("%.1f", playTime.Seconds()),
		"LastRequestAt", this.GetLastReqTime().Format("2006-01-02 15:04:05"),
	)
}

func (this *FSession) setLastReqTime(t time.Time) {
	this.lastReqTime.Store(t)
}

func (this *FSession) expireByTimer() {
	if !this.IsAuthorized() {
		return
	}

	Kickout(this.AccountId(), LogoutReasonExpire)
}

// return true if comeback info is updated
func (this *FSession) updateComebackOnLogin() {
	this.inactiveDays = timeop.DateDiffAsDays(this.account.LastLoginTime, this.loginTime)
	if this.inactiveDays < gconf.ComebackAccount.InactiveDays {
		this.isComeback = false
		return
	}

	this.isComeback = true
	this.account.Comeback.ComebackTime = this.loginTime
	this.account.Comeback.LoginBeforeComebackTime = this.account.LastLoginTime
}

func (this *FSession) scheduleExpire() {
	if !this.IsAuthorized() {
		// no player or already logged out
		return
	}

	newTimer := time.AfterFunc(gconf.SessionTimeout, this.expireByTimer)
	oldTimer := this.expireTimer.Swap(newTimer)
	if oldTimer != nil {
		oldTimer.Stop()
	}
}

func (this *FSession) flushDirtyStore() {
	// FS1: FStore.Track 필드 제거됨 (CMS 타입 미생성)
	// if this.store == nil || this.store.Track == nil {
	// 	return
	// }
	// this.store.Track.FlushDirty(this.UserId())
}

func (this *FManager) countCcu() int {
	return int(this.ccu.Load())
}

func (this *FManager) get(id uint64) (*FSession, bool) {
	this.mutex.RLock()
	defer this.mutex.RUnlock()

	entry, ok := this.sessions[id]
	if !ok {
		return nil, false
	}

	if entry.isPreparing {
		return nil, false
	}

	return entry.session, true
}

func (this *FManager) getByAccountId(accountId cms.FAccountId) (*FSession, bool) {
	this.mutex.RLock()
	defer this.mutex.RUnlock()

	entry, ok := this.accounts[accountId]
	if !ok {
		return nil, false
	}

	return entry.session, true
}

func (this *FManager) getByUserId(userId cms.FUserId) (*FSession, bool) {
	this.mutex.RLock()
	defer this.mutex.RUnlock()

	entry, ok := this.users[userId]
	if !ok {
		return nil, false
	}

	return entry.session, true
}

func (this *FManager) prepareRemove(accountId cms.FAccountId) (*FSession, error) {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	entry, ok := this.accounts[accountId]
	if !ok {
		// no existing account
		return nil, nil
	}

	if entry.isPreparing {
		return nil, fmt.Errorf("preparing")
	}

	entry.isPreparing = true
	return entry.session, nil
}

func (this *FManager) doRemove(session *FSession) {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	entry, ok := this.sessions[session.id]
	if !ok {
		return
	}

	if entry.session != session {
		zapper.Error("Logout session mismatch",
			"SessionId", session.Id(), "AccountId", session.NumAccountId(), "UserId", session.NumUserId())
		return
	}

	delete(this.sessions, session.id)
	delete(this.accounts, session.AccountId())
	delete(this.users, session.UserId())
}

func (this *FManager) prepareAdd(session *FSession) error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	_, ok := this.accounts[session.AccountId()]
	if ok {
		// existing account
		return fmt.Errorf("existing")
	}

	entry := &fManEntry{session: session, isPreparing: true}

	this.sessions[session.id] = entry
	this.accounts[session.AccountId()] = entry
	this.users[session.UserId()] = entry

	return nil
}

func (this *FManager) doAdd(session *FSession) {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	entry, ok := this.sessions[session.id]
	if !ok {
		return
	}

	if entry.session != session {
		zapper.Error("Login session mismatch",
			"SessionId", session.Id(), "AccountId", session.NumAccountId(), "UserId", session.NumUserId())
		return
	}

	entry.isPreparing = false
}

func (this *FManager) logoutAll() {
	zapper.Debug("Trying to logout all", "Count", this.countCcu())

	// no other thread is running at this time, but...
	this.mutex.Lock()

	sessions := this.sessions

	// it is not necessary, too, but clear
	this.sessions = make(map[uint64]*fManEntry)
	this.accounts = make(map[cms.FAccountId]*fManEntry)
	this.users = make(map[cms.FUserId]*fManEntry)

	this.mutex.Unlock()

	var wg sync.WaitGroup
	for _, entry := range sessions {
		wg.Add(1)
		s := entry.session
		go func(s *FSession) {
			defer wg.Done()
			s.onLogout(LogoutReasonShutdown)
		}(s)
	}
	wg.Wait()

	zapper.Debug("Logout all done")
}

func (this *FManager) getByReq(c *gin.Context) *FSession {
	idStr, ok := this.sessionIdReader(c)
	if !ok {
		return &FSession{}
	}

	id, err := strconv.ParseUint(idStr, 10, 64)
	if err != nil {
		return &FSession{}
	}

	if session, ok := this.get(id); !ok {
		// for logging, id is stored though it is invalid
		// authorized field decides if it is valid or not
		return &FSession{id: id, idStr: fmt.Sprintf("%v", id)}
	} else {
		return session
	}
}

func (this *FManager) genId() uint64 {
	seq := this.nextSeq.Add(1)
	salt := uint64(random.Uint32())
	return (salt << 32) | seq
}

func (this *FManager) goHousekeeping() {
	this.housekeepingQuitCh = make(chan struct{})
	this.housekeepingWg.Add(1)

	go func() {
		defer this.housekeepingWg.Done()

		for {
			select {
			case <-time.After(time.Minute):
			case <-this.housekeepingQuitCh:
				return
			}

			this.flushDirtyStore()
			this.logMetrics()
		}
	}()
}

func (this *FManager) stopHousekeeping() {
	close(this.housekeepingQuitCh)
	this.housekeepingWg.Wait()
}

func (this *FManager) logMetrics() {
	if !gconf.IsMetricsEnabled {
		return
	}

	cacheStat := CacheStat()

	zapper.Info("Session metrics", "CCU", this.countCcu(),
		"StoreCacheSize", cacheStat.Size,
		"StoreCacheReqCount", cacheStat.ReqCount,
		"StoreCacheHitCount", cacheStat.HitCount,
		"StoreCacheHitRatio", cacheStat.HitRatio)

	genv.GLogMetrics()
}

func (this *FManager) flushDirtyStore() {
	this.mutex.RLock()
	sessions := make([]*FSession, 0, len(this.sessions))
	for _, entry := range this.sessions {
		sessions = append(sessions, entry.session)
	}
	this.mutex.RUnlock()

	for _, s := range sessions {
		s.mutex.Lock()
		s.flushDirtyStore()
		s.mutex.Unlock()
	}
}

func getSessionIdByHeader(c *gin.Context) (string, bool) {
	sessionId := c.Request.Header.Get(gconf.HeaderSessionIdKey)
	if len(sessionId) == 0 {
		return "", false
	}
	return sessionId, true
}

func getSessionIdByJson(c *gin.Context) (string, bool) {
	f := &fReqBody{}

	bodyBytes, err := io.ReadAll(c.Request.Body)
	if err != nil {
		return "", false
	}

	c.Request.Body = io.NopCloser(bytes.NewBuffer(bodyBytes))

	if len(bodyBytes) == 0 {
		return "", false
	}

	if err := binding.JSON.BindBody(bodyBytes, f); err != nil {
		return "", false
	}

	return f.SessionId, true
}

// returns false if serr.HandleClose happens
func safeAuthRequired(c *gin.Context, session *FSession) bool {
	session.mutex.Lock()
	defer session.mutex.Unlock()

	if !session.IsAuthorized() {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return true
	}

	session.urlPath = c.Request.URL.Path
	if gconf.ItemDiffLog.Enabled && !gconf.ItemDiffLog.UrlsExcluded[session.urlPath] {
		session.canLogItemDiff = true
	} else {
		session.canLogItemDiff = false
	}

	safeAuthRequiredNext(c, session)

	if serr.ShouldClose(c.Writer.Status()) {
		session.LockedLogout(LogoutReasonHandler)
		return false
	}

	return true
}

func safeAuthRequiredNext(c *gin.Context, session *FSession) {
	defer func() {
		if p := recover(); p != nil {
			if store := session.Store(); store != nil {
				store.SetShouldNotCache(true)
			}
			var buf [4096]byte
			n := runtime.Stack(buf[:], false)
			plog.Dump(p, "Session secure handler", buf[:n])
			c.Abort()
			rtutil.JsonSerr(c, serr.CodePanic)
		}
	}()

	c.Next()
}

func getLogoutIntervalInSec(account *wdb.FAccount) int64 {
	if account.LastLogoutTime.IsZero() {
		return 0
	}
	if elapsedTime := timeop.UnixSecElapsed(account.LastLogoutTime); elapsedTime > 0 {
		return elapsedTime
	}
	return 0
}
