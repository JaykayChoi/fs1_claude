package hub

import (
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/pushd/gconf"
	"fs1/pushd/route/rtutil"
	"sync"
	"sync/atomic"
	"time"

	"github.com/gin-gonic/gin"
)

type EFetchRetType uint8

const (
	FetchRetTypeNormal    = iota // 0
	FetchRetTypeCanceled         // 1
	FetchRetTypeTimeouted        // 2
)
const FetchRetTypeMax EFetchRetType = 4

var gFetchRetTypeNames = map[EFetchRetType]string{
	FetchRetTypeNormal:    "FetchRetTypeNormal",
	FetchRetTypeCanceled:  "FetchRetTypeCanceled",
	FetchRetTypeTimeouted: "FetchRetTypeTimeouted",
}

// FPushSession represents a session for pushing messages to a client.
type FPushSession struct {
	// User ID of the player
	userId cms.FUserId

	// Player's name
	userName string

	// FS1: cms.FChatProfileImageNo 미정의. 복원 시 주석 해제.
	// chatProfileImageNo cms.FChatProfileImageNo

	// Session ID of the player in the lobbyd
	id uint64

	// guild id
	guildId cms.FGuildId

	// Message buffer + signal channel for long-poll wakeup.
	// notify is buffered(1) so WriteMessage never blocks; GetMessages
	// selects on it to wake immediately when a message arrives.
	mu     sync.Mutex
	buffer *container.FCircularBuffer[*FMessage]
	notify chan struct{}

	// Connection status
	open atomic.Bool

	// Phase D5: 마지막 *클라이언트 활동* 시각 (unix sec). idle reaper 가 비교용.
	// 갱신 경로는 클라가 직접 트리거한 호출만:
	//   - OnConnected (handleStatus 호출 시점)
	//   - GetMessages (long-poll fetch 진입)
	// WriteMessage 는 서버→클라 push 라 client liveness 의 신호가 *아니다* —
	// BroadcastSystemMsg 같은 서버 push 가 모든 session 의 last 를 refresh 하면
	// disconnected session 이 영원히 idle 판정 안 받아 reaper 가 무력화된다.
	lastActivityUnix atomic.Int64

	// Store
	Store *FStore

	// Antispam log
	antiSpamLog rtutil.FAntiSpamLog
}

const gMaxOutputChan = 1000

var (
	gErrClosed                 = errors.New("pushd instance is closed")
	gErrExceedMessageNumLimits = errors.New("error exceed max number of messages")
)

func (this EFetchRetType) String() string {
	if s, ok := gFetchRetTypeNames[this]; ok {
		return s
	}
	return ""
}

// NewFPushSession creates a new FPushSession with a specified channel size
// FS1: chatProfileImageNo 매개변수 제거 (cms.FChatProfileImageNo 미정의). 복원 시 시그니처와 필드 초기화 복원.
func NewFPushSession(userId cms.FUserId, userName string, id uint64, guildId cms.FGuildId) *FPushSession {
	ret := &FPushSession{
		userId:   userId,
		userName: userName,
		// FS1: chatProfileImageNo 필드 미정의. 복원 시 주석 해제.
		// chatProfileImageNo: chatProfileImageNo,
		id:      id,
		guildId: guildId,
		buffer:  container.NewCircularBuffer[*FMessage](gMaxOutputChan),
		notify:  make(chan struct{}, 1),
	}
	// Phase D5: register 즉시 활성. OnConnected 직전까지의 idle 도 카운트.
	ret.Touch()
	return ret
}

// Touch 가 마지막 활동 시각을 now 로 갱신. Phase D5 idle reaper 의 기준점.
// atomic 이라 goroutine-safe — fetch loop 와 background reaper 가 동시 접근.
func (s *FPushSession) Touch() {
	s.lastActivityUnix.Store(time.Now().Unix())
}

// LastActivityUnix 가 마지막 Touch 시각 (unix sec). reaper / 모니터 용도.
func (s *FPushSession) LastActivityUnix() int64 {
	return s.lastActivityUnix.Load()
}

func (s *FPushSession) Id() uint64 {
	return s.id
}

func (s *FPushSession) UserId() cms.FUserId {
	return s.userId
}

func (s *FPushSession) UserName() string {
	return s.userName
}

// FS1: ChatProfileImageNo 메서드 전체 주석 (cms.FChatProfileImageNo 미정의 + chatProfileImageNo 필드 주석됨).
// func (s *FPushSession) ChatProfileImageNo() cms.FChatProfileImageNo {
// 	return s.chatProfileImageNo
// }

func (s *FPushSession) SetGuildId(guildId cms.FGuildId) {
	s.guildId = guildId
}

func (s *FPushSession) GuildId() cms.FGuildId {
	return s.guildId
}

func (s *FPushSession) PushMessageToBuffer(msg *FMessage) {
	s.mu.Lock()
	s.buffer.Enqueue(msg)
	s.mu.Unlock()

	// Non-blocking signal: wake up a waiting GetMessages. If the channel
	// already has a pending signal (nobody is waiting), this is a no-op —
	// the next drain will pick up all accumulated messages.
	select {
	case s.notify <- struct{}{}:
	default:
	}
}

func (s *FPushSession) WriteMessage(msg *FMessage) error {
	if s.Closed() {
		return gErrClosed
	}

	// Phase D5: Touch 호출하지 않음. 이 함수는 서버→클라 push (BroadcastChatMsg,
	// BroadcastSystemMsg 등) 의 호출 경로라 client liveness 신호 아님. 잘못 Touch
	// 하면 disconnected session 이 broadcast 받을 때마다 refresh 되어 reaper
	// 영구 무력화.
	s.PushMessageToBuffer(msg)
	return nil
}

func (s *FPushSession) GetMessages(c *gin.Context) []*FMessage {
	// Phase D5: 클라가 fetch 호출했다 = 활성. fetch loop 진입 시 갱신.
	s.Touch()

	// Single timer for the entire long-poll duration. Avoids per-iteration
	// time.After allocations (timer leak under high concurrency).
	timer := time.NewTimer(time.Duration(gconf.ChatSvcConfig.FetchIntervalInSec) * time.Second)
	defer timer.Stop()

	for {
		messages := s.getMessages()
		if len(messages) != 0 {
			return messages
		}

		// Block until one of: new message signal, client disconnect, or timeout.
		// No polling — WriteMessage's non-blocking send to s.notify wakes us
		// immediately when a message arrives.
		select {
		case <-s.notify:
			// Message arrived — loop back to drain buffer.
			continue
		case <-c.Request.Context().Done():
			// Client disconnected mid-poll.
			return newControlMessages(cms.ControlEventTypeFetchCanceled)
		case <-timer.C:
			// Long-poll interval expired with no messages.
			return newControlMessages(cms.ControlEventTypeFetchTimeout)
		}
	}
}

func newControlMessages(controlType cms.EControlEventType) []*FMessage {
	return []*FMessage{NewControlMessage(controlType)}
}

// 유저가 pushd에 handleStatus 호출할 때 설정.
// 채팅 메시지의 전송 시작을 트리거한다.
func (s *FPushSession) OnConnected() bool {
	// Phase D5: OnConnected 도 활성 신호 (long-poll 시작점).
	s.Touch()
	return s.open.CompareAndSwap(false, true)
}

// 유저 unregister 와 hub Shutdown 함수에서 호출
// 클라이언트와 pushd간의 접속이 종료되어도 호출하지 않는다.
func (s *FPushSession) Close() {
	s.open.CompareAndSwap(true, false)
}

func (s *FPushSession) Closed() bool {
	return !s.open.Load()
}

func (this *FPushSession) AntiSpamLog() rtutil.FAntiSpamLog {
	return this.antiSpamLog
}

func (s *FPushSession) getMessages() []*FMessage {
	var messages []*FMessage

	s.mu.Lock()
	messages = s.buffer.GetData()
	s.buffer.Clear()
	s.mu.Unlock()

	return messages
}
