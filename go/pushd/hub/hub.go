package hub

import (
	"errors"
	"fs1/cms"
	"fs1/common/cache"
	"fs1/common/sqflake"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/pushd/gconf"
	"fs1/pushd/route/rtutil"
	"strconv"
	"strings"
	"sync/atomic"
	"time"

	"github.com/gin-gonic/gin"
)

type FHub struct {
	sessions   *FSafeSet[uint64, *FPushSession]
	channels   *FSafeSet[cms.FChannelId, *fChannel] // 동적 양방향 채널
	register   chan *FPushSession
	unregister chan *FPushSession
	broadcast  chan *FMessage
	notify     chan *FMessage
	exit       chan *FMessage
	open       atomic.Bool
	gIdGen     *sqflake.FGen
}

var (
	gErrNoChannel = errors.New("no such channel")
	gHub          *FHub
	gCache        *cache.FManager[cms.FUserId, *FStore]
	chatFilter    *FWordFilter
	nameFilter    *FWordFilter
	// chatting cache
	// 전체 채팅 채널은 1개만 존재한다. 정적 양방향 채널
	globalChannel *fChannel
	// 시스템 채널은 단방향 채널이다. 동적 양방향 채널들은 hub안에 맵으로 관리된다.
	systemChannel      *fChannel
	systemUser         *FPushSession
	protoChannelsCache atomic.Value // stores map[string]*FChatChannelEx

	// Phase D5: idle reaper goroutine stop channel — Start 에서 만들고 Shutdown
	// 에서 close.
	gIdleReaperStop chan struct{}

	// Phase D2-D6: Pub/Sub dispatcher — Start 에서 정적 채널 (system / global
	// chat per server) 구독 + Shutdown 에서 stop. 동적 (notify:user, chat:guild)
	// 구독은 후속 sub-work 에서 추가.
	gPubSubDispatcher *FPubSubDispatcher
)

func Start() bool {
	gHub = newHub()

	gCache = cache.NewManager[cms.FUserId]("UserId",
		gconf.PrefCacheEnabled, gconf.PrefCacheTimeout, gconf.PrefCacheMaxEntries, NewStore)

	var err error
	if chatFilter, nameFilter, err = newWordFilters(); err != nil {
		zapper.Error("Cannot create world filter: %w", err)
		return false
	}

	// 시스템 채팅방 생성
	systemChannel = newChannel(cms.ChatCategoryTypeSystem, "")
	if systemChannel == nil {
		return false
	}
	// 시스템 메시지를 작성하는 시스템 유저 생성
	// FS1: NewFPushSession 시그니처에서 chatProfileImageNo (1) 제거.
	systemUser = NewFPushSession(cms.UserIdInvalid, "System", 0, cms.GuildIdInvalid)

	// 전체 채팅방 생성
	globalChannel = newChannel(cms.ChatCategoryTypeGlobal, "Global")
	if globalChannel == nil {
		return false
	}

	protoChannelsCache.Store(make(map[string]*FChatChannelEx))

	gHub.open.Store(true)

	// Phase D2-D6: Pub/Sub dispatcher 시작. wredis 미초기화 (Init 안 됨) 면 skip
	// — dev 환경에서 wredis 없이도 pushd 단독 부팅 가능. notifier 가 wredis.Publish
	// 안 보내므로 dispatcher 도 받을 게 없음.
	if wredis.Client() != nil && len(gconf.ServerIds) > 0 {
		gPubSubDispatcher = NewFPubSubDispatcher()
		if err := gPubSubDispatcher.Start(gconf.ServerIds); err != nil {
			zapper.Error("FPubSubDispatcher.Start failed — broadcasts via Pub/Sub disabled",
				"Error", err)
			gPubSubDispatcher = nil
		}
	}

	// Phase D5: idle reaper 시작. period 마다 sessions iterate → idle (last <
	// now-timeout) 한 session unregister. 끊긴 클라의 FPushSession 누수 방지.
	gIdleReaperStop = make(chan struct{})
	idleTimeout := time.Duration(gconf.PushdIdleTimeoutSec) * time.Second
	reaperPeriod := time.Duration(gconf.PushdIdleReaperPeriodSec) * time.Second
	go RunIdleReaperLoop(
		&FIdleReaperDeps{
			EachSession: gHub.sessions.each,
			Unregister:  gHub.unregisterUser,
			Now:         time.Now,
		},
		idleTimeout, reaperPeriod, gIdleReaperStop,
		func(reaped []uint64) {
			zapper.Info("Idle reaper unregistered sessions",
				"Count", len(reaped), "SessionIds", reaped)
		},
	)

	return true
}

func Close() {
	gHub.open.Store(false)
}

// Shutdown 은 single-call 가정 — process 종료 직전에 한 번만 호출. 이중 호출은
// gIdleReaperStop 의 이중 close 로 panic 가능. websvc.RunUntilSignal 의 lifecycle
// 이 이 invariant 를 보장한다. 미래에 다중 호출 시나리오가 생기면 sync.Once 로
// 감쌀 것.
func Shutdown() {
	// Phase D5: reaper goroutine 종료 신호. sessions clear 전에 close 하여
	// race 회피 (reaper 가 iterating 중 sessions.Clear 와 충돌 방지).
	if gIdleReaperStop != nil {
		close(gIdleReaperStop)
		gIdleReaperStop = nil
	}
	// Phase D2-D6: Pub/Sub dispatcher 종료. reaper 와 마찬가지로 sessions.Clear
	// 전에 stop — dispatcher 가 sessions 에 fanout 중이면 일관성 회피.
	if gPubSubDispatcher != nil {
		gPubSubDispatcher.Stop()
		gPubSubDispatcher = nil
	}
	gHub.sessions.each(func(s *FPushSession) {
		s.Close()
	})
	gHub.sessions.Clear()
}

func SessionHandler(c *gin.Context) {
	if gHub.closed() {
		return
	}

	if session := gHub.getSessionByHeader(c); session != nil {
		c.Set(gconf.AppShortName, session)
	}
	c.Next()
}

func NotiHandler(c *gin.Context) {
	if gHub.closed() {
		return
	}
	c.Next()
}

func Default(c *gin.Context) *FPushSession {
	ret, exist := c.Get(gconf.AppShortName)
	if !exist {
		return nil
	}
	return ret.(*FPushSession)
}

// UserCnt 는 process 의 활성 pushd 세션 수. wredis.Register 의 ccuFn 으로
// 사용됨 — Register 는 boot 시점에 초기 entry 를 즉시 작성하면서 ccuFn 을 호출,
// 그 시점에는 hub.Start() 가 아직 안 호출돼서 gHub == nil 일 수 있다. 그래서
// nil-safe — Start 전에는 0 반환.
//
// 정상 lifecycle 에선 nil 안 나와야 함 — `pushd.go` 가 boot 시 wredis.Register
// 직후 곧 serve() 안에서 hub.Start() 를 부른다. 만약 steady-state log 에서 본
// 함수가 0 을 반환하고 sessionLen 증가가 없다면 hub.Start() 호출이 누락된
// 회귀 — 운영자/개발자가 즉시 인지 필요. (TestUserCnt_BeforeStart_ReturnsZero
// 가 invariant 잠금.)
func UserCnt() int {
	if gHub == nil {
		return 0
	}
	return gHub.sessionLen()
}

// ChannelCnt — UserCnt 와 동일한 nil-safe 가드 사유.
func ChannelCnt() int {
	if gHub == nil {
		return 0
	}
	return gHub.channelLen()
}

func GetSession(id uint64) *FPushSession {
	return gHub.getSession(id)
}

func GetSessionByUserId(userId cms.FUserId) *FPushSession {
	return gHub.getSessionByUserId(userId)
}

func IsSystemChannel(chanId cms.FChannelId) bool {
	return systemChannel.ChanId == chanId
}

func IsGlobalChannel(chanId cms.FChannelId) bool {
	return globalChannel.ChanId == chanId
}

func GetAllChannels() map[string]*FChatChannelEx {
	if channels, ok := protoChannelsCache.Load().(map[string]*FChatChannelEx); ok && len(channels) > 0 {
		return channels
	}

	channels := make(map[string]*FChatChannelEx)
	gHub.channels.each(func(ch *fChannel) {
		channels[ch.ChanName] = &ch.FChatChannelEx
	})
	protoChannelsCache.Store(channels)
	return channels
}

// FS1: chatProfileImageNo 매개변수 제거 (cms.FChatProfileImageNo 미정의). 복원 시 매개변수 + NewFPushSession 인자 복원.
func RegisterUserIfNotExists(userId cms.FUserId, userName string, sessionId uint64, guildId cms.FGuildId) *FPushSession {
	s := gHub.getSession(sessionId)
	if s != nil {
		zapper.Info("[DBG-MAIL-3] RegisterUserIfNotExists: session ALREADY exists — skip subscribe",
			"UserId", int(userId), "SessionId", sessionId)
		return s
	}
	s = NewFPushSession(userId, userName, sessionId, guildId)
	gHub.registerUser(s)

	// D3: register 시 dispatcher 의 notify:user / chat:guild 채널 ref-count 증가.
	// dispatcher 가 nil (테스트 / wredis 미초기화) 이면 noop.
	zapper.Info("[DBG-MAIL-3] RegisterUserIfNotExists: NEW session — subscribing channels",
		"UserId", int(userId), "SessionId", sessionId,
		"DispatcherNil", gPubSubDispatcher == nil)
	subscribeForSession(s)

	return s
}

func UnregisterUser(sessionId uint64) bool {
	return gHub.unregisterUser(sessionId)
}

// FS1: chatProfileImageNo 매개변수 + s.chatProfileImageNo 할당 제거 (cms.FChatProfileImageNo / 필드 미정의).
func ChangeProfile(sessionId uint64, userId cms.FUserId, userName string) bool {
	s := gHub.getSession(sessionId)
	if s == nil || s.userId != userId {
		return false
	}
	s.userName = userName
	// FS1: s.chatProfileImageNo = chatProfileImageNo  // 필드 + 매개변수 미정의
	return true
}

func AddNewChannel(chatCategoryType cms.EChatCategoryType, chanName string) *FChatChannelEx {
	// ret는 nil이 될 수 없음
	ret := newChannel(chatCategoryType, chanName)
	if ret == nil || !gHub.channels.Add(ret) {
		panic("adding new channel failed")
	}

	// 캐시 무효화
	protoChannelsCache.Store(make(map[string]*FChatChannelEx))

	return &ret.FChatChannelEx
}

func RemoveChannel(chanId cms.FChannelId) bool {
	if chanId == systemChannel.ChanId {
		return false
	}

	ret := gHub.channels.Del(chanId)

	// 캐시 무효화
	protoChannelsCache.Store(make(map[string]*FChatChannelEx))

	return ret
}

func AddUserIntoChannel(chanId cms.FChannelId, user *FPushSession) (*FChatChannelEx, bool, error) {
	channel, exist := gHub.channels.Get(chanId)
	if !exist {
		return nil, false, gErrNoChannel
	}

	added := false
	if !channel.hasUser(user.userId) {
		channel.msgQueue.Each(func(m *FMessage) {
			user.PushMessageToBuffer(m)
		})
		channel.add(user)
		added = true
	}

	user.Store.Channels[channel.ChanId] = &channel.FChatChannelEx

	return &channel.FChatChannelEx, added, nil
}

// 전체 채팅은 채널이 1개이며 시스템 구동시 생성된다
func AddUserIntoGlobalChannel(user *FPushSession) bool {
	if globalChannel.hasUser(user.userId) {
		return false
	}

	globalChannel.msgQueue.Each(func(m *FMessage) {
		user.PushMessageToBuffer(m)
	})
	globalChannel.add(user)

	// 양방향 채널은 클라이언트에게 목록을 알려주기위해 store에 등록
	user.Store.Channels[globalChannel.ChanId] = &globalChannel.FChatChannelEx

	return true
}

func RemoveUserFromDynamicBidirectionalChannel(chanId cms.FChannelId, user *FPushSession) error {
	channel, exist := gHub.channels.Get(chanId)
	if !exist {
		return gErrNoChannel
	}

	delete(user.Store.Channels, channel.ChanId)
	return channel.del(user.userId)
}

func BroadcastChatMsg(m *FMessage) {
	// 정적 양방향 채널
	if IsGlobalChannel(m.ChanId) {
		globalChannel.msgQueue.Enqueue(m)
		globalChannel.each(func(s *FPushSession) {
			if s != nil {
				s.WriteMessage(m)
			}
		})
		return
	}

	// 동적 양방향 채널
	if ch, ok := gHub.channels.Get(m.ChanId); ok {
		ch.msgQueue.Enqueue(m)
		ch.each(func(s *FPushSession) {
			if s != nil {
				s.WriteMessage(m)
			}
		})
	}
}

// 전체 유저에 대한 단방향 특성을 가진 시스템 채널은 이 전용 함수를 통해 유저에게 메시지를 전달한다.
func BroadcastSystemMsg(payload string) {
	// FS1: NewChatMessage 시그니처에서 systemUser.ChatProfileImageNo() 인자 제거 (ChatProfileImageNo 메서드 미정의).
	m := NewChatMessage(cms.ChatEventTypeSystemMsg, cms.ChatCategoryTypeSystem, systemChannel.ChanId, payload, cms.UserIdInvalid, systemUser.UserName())

	systemChannel.msgQueue.Enqueue(m)
	gHub.sessions.each(func(s *FPushSession) {
		if s != nil {
			s.WriteMessage(m)
		}
	})
}

// --- D3: 외부 (route/noti) 에서 사용하는 dispatcher 게이트웨이 ---

// OnUserJoinGuild 가 길드 가입 시점에 dispatcher 의 chat:guild ref-count 증가.
// gPubSubDispatcher 가 nil 이면 noop (테스트 환경 / wredis 미초기화).
func OnUserJoinGuild(guildId cms.FGuildId) {
	if gPubSubDispatcher == nil || guildId == cms.GuildIdInvalid {
		return
	}
	if err := gPubSubDispatcher.SubscribeGuild(guildId); err != nil {
		zapper.Warn("OnUserJoinGuild: SubscribeGuild failed",
			"GuildId", int(guildId), "Error", err)
	}
}

// OnUserLeaveGuild 가 길드 탈퇴 시점에 dispatcher 의 chat:guild ref-count 감소.
func OnUserLeaveGuild(guildId cms.FGuildId) {
	if gPubSubDispatcher == nil || guildId == cms.GuildIdInvalid {
		return
	}
	if err := gPubSubDispatcher.UnsubscribeGuild(guildId); err != nil {
		zapper.Warn("OnUserLeaveGuild: UnsubscribeGuild failed",
			"GuildId", int(guildId), "Error", err)
	}
}

// subscribeForSession — register 후 호출. notify:user 는 항상, chat:guild 는
// 사용자가 길드 소속일 때만 subscribe.
func subscribeForSession(s *FPushSession) {
	if gPubSubDispatcher == nil {
		zapper.Warn("[DBG-MAIL-4] subscribeForSession: gPubSubDispatcher is NIL — all dynamic subs skipped",
			"UserId", int(s.UserId()))
		return
	}
	if err := gPubSubDispatcher.SubscribeUser(s.UserId()); err != nil {
		zapper.Warn("[DBG-MAIL-4] subscribeForSession: SubscribeUser FAILED",
			"UserId", int(s.UserId()), "Error", err)
	} else {
		zapper.Info("[DBG-MAIL-4] subscribeForSession: SubscribeUser OK",
			"UserId", int(s.UserId()), "Channel", "notify:user")
	}
	if err := gPubSubDispatcher.SubscribeGameUser(s.UserId()); err != nil {
		zapper.Warn("[DBG-MAIL-4] subscribeForSession: SubscribeGameUser FAILED",
			"UserId", int(s.UserId()), "Error", err)
	} else {
		zapper.Info("[DBG-MAIL-4] subscribeForSession: SubscribeGameUser OK",
			"UserId", int(s.UserId()), "Channel", "game:user")
	}
	if gid := s.GuildId(); gid != cms.GuildIdInvalid {
		if err := gPubSubDispatcher.SubscribeGuild(gid); err != nil {
			zapper.Warn("subscribeForSession: SubscribeGuild failed",
				"GuildId", int(gid), "Error", err)
		}
	}
}

// unsubscribeForSession — unregister 직전 호출. session.guildId 가 0/invalid 면
// chat:guild 는 skip.
func unsubscribeForSession(s *FPushSession) {
	if gPubSubDispatcher == nil {
		return
	}
	if err := gPubSubDispatcher.UnsubscribeUser(s.UserId()); err != nil {
		zapper.Warn("unsubscribeForSession: UnsubscribeUser failed",
			"UserId", int(s.UserId()), "Error", err)
	}
	if err := gPubSubDispatcher.UnsubscribeGameUser(s.UserId()); err != nil {
		zapper.Warn("unsubscribeForSession: UnsubscribeGameUser failed",
			"UserId", int(s.UserId()), "Error", err)
	}
	if gid := s.GuildId(); gid != cms.GuildIdInvalid {
		if err := gPubSubDispatcher.UnsubscribeGuild(gid); err != nil {
			zapper.Warn("unsubscribeForSession: UnsubscribeGuild failed",
				"GuildId", int(gid), "Error", err)
		}
	}
}

// 특정 유저에게만 보내는 시스템 메시지
func BroadcastPersonalSystemMsg(userId cms.FUserId, payload string) {
	// FS1: NewChatMessage 시그니처에서 systemUser.ChatProfileImageNo() 인자 제거.
	m := NewChatMessage(cms.ChatEventTypeSystemMsg, cms.ChatCategoryTypeSystem, systemChannel.ChanId, payload, cms.UserIdInvalid, systemUser.UserName())

	s := GetSessionByUserId(userId)
	if s == nil {
		zapper.Warn("BroadcastPersonalSystemMsg: session not found — message dropped",
			"UserId", int(userId))
		return
	}
	s.WriteMessage(m)
}

// BroadcastPersonalGameEvent delivers a game event notification to a specific
// user's pushd session. Parses the game event sub-type from the payload prefix
// (format: "TypeName:json", e.g. "NewMail:{...}"). Falls back to 0 if parsing fails.
func BroadcastPersonalGameEvent(userId cms.FUserId, payload string) {
	var gameEventType cms.EGameEventType
	if idx := strings.Index(payload, ":"); idx > 0 {
		_ = gameEventType.Set(payload[:idx])
	}
	m := NewGameMessage(gameEventType, payload)
	s := GetSessionByUserId(userId)
	if s == nil {
		zapper.Warn("[DBG-MAIL-6] BroadcastPersonalGameEvent: session NOT FOUND — event dropped",
			"UserId", int(userId), "EventType", gameEventType.String(),
			"TotalSessions", gHub.sessionLen())
		return
	}
	zapper.Info("[DBG-MAIL-6] BroadcastPersonalGameEvent: session found — pushing to buffer",
		"UserId", int(userId), "SessionId", s.Id(),
		"EventType", gameEventType.String(), "BufferSize", s.buffer.Size())
	s.WriteMessage(m)
}

func ReqRefreshChannel(user *FPushSession) {
	// FS1: NewChatMessage 시그니처에서 systemUser.ChatProfileImageNo() 인자 제거.
	m := NewChatMessage(cms.ChatEventTypeRefreshChannel, cms.ChatCategoryTypeSystem, systemChannel.ChanId, "", cms.UserIdInvalid, systemUser.UserName())
	user.WriteMessage(m)
}

func ReplaceChatMsg(haystack string) string {
	return chatFilter.ReplaceAll(haystack)
}

func ContainsForbiddenText(text string) bool {
	return nameFilter.IsForbidden(text)
}

func newHub() *FHub {
	return &FHub{
		sessions:   NewSafeSet[uint64, *FPushSession](),
		channels:   NewSafeSet[cms.FChannelId, *fChannel](),
		register:   make(chan *FPushSession),
		unregister: make(chan *FPushSession),
		broadcast:  make(chan *FMessage),
		notify:     make(chan *FMessage),
		exit:       make(chan *FMessage),
		gIdGen:     sqflake.NewGen(gconf.SqflakeNodeId),
	}
}

func (h *FHub) getSessionByHeader(c *gin.Context) *FPushSession {
	idStr := c.Request.Header.Get(gconf.HeaderSessionIdKey)
	if len(idStr) == 0 {
		return nil
	}

	id, err := strconv.ParseUint(idStr, 10, 64)
	if err != nil {
		return nil
	}

	return h.getSession(id)
}

func (h *FHub) getSession(id uint64) *FPushSession {
	if ret, ok := h.sessions.Get(id); ok {
		return ret
	}
	return nil
}

func (h *FHub) getSessionByUserId(userId cms.FUserId) *FPushSession {
	if s, ok := h.sessions.GetByCond(func(s *FPushSession) bool { return s.userId == userId }); ok {
		return s
	}

	return nil
}

func generateId() uint64 {
	return uint64(gHub.gIdGen.Next())
}

func (h *FHub) closed() bool {
	return !h.open.Load()
}

func (h *FHub) sessionLen() int {
	return h.sessions.Len()
}

func (h *FHub) channelLen() int {
	return h.channels.Len()
}

func (h *FHub) registerUser(s *FPushSession) {
	// get cache
	s.Store = gCache.GetStore(s.UserId())
	s.Store.Reset()

	// create antispamlog
	s.antiSpamLog = rtutil.NewSessionAntiSpamLog()

	h.sessions.Add(s)
}

func (h *FHub) unregisterUser(id uint64) bool {
	// Retrieve the session
	s, ok := h.sessions.Get(id)
	if !ok {
		// Session not found
		return false
	}

	// D3: dispatcher 의 ref-count 감소를 session.Close 전에 — Close 가 guildId 를
	// 건드릴 수 있으면 정보 소실 위험. dispatcher 가 nil 이면 noop.
	unsubscribeForSession(s)

	s.Close()

	// reset antispam log
	rtutil.ReleaseSessionAntiSpamLog(s.antiSpamLog)
	s.antiSpamLog = nil

	// Remove user from all associated channels
	removeUserFromChannels(s.UserId())

	// remove cache
	if s.Store != nil {
		gCache.PutStore(s.UserId(), s.Store)
	}

	// Remove the session from the session set
	return h.sessions.Del(id)
}

// 시스템 채널은 단방향이다.
func AddUserIntoSystemChannel(user *FPushSession) bool {
	if systemChannel.hasUser(user.userId) {
		return false
	}

	systemChannel.msgQueue.Each(func(m *FMessage) {
		user.PushMessageToBuffer(m)
	})
	systemChannel.add(user)
	return true
}

func removeUserFromChannels(userId cms.FUserId) {
	// 동적 양방향 채널에서 제거
	gHub.channels.each(func(ch *fChannel) {
		ch.del(userId)
	})
	// 정적 양방향 채널에서 제거
	globalChannel.del(userId)
	// 정적 단방향 채널에서 제거
	systemChannel.del(userId)
}
