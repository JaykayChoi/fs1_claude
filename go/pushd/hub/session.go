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

	// Message buffer
	mu     sync.Mutex
	buffer *container.FCircularBuffer[*FMessage]

	// Connection status
	open atomic.Bool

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
	}
	return ret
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
}

func (s *FPushSession) WriteMessage(msg *FMessage) error {
	if s.Closed() {
		return gErrClosed
	}

	s.PushMessageToBuffer(msg)
	return nil
}

func (s *FPushSession) GetMessages(c *gin.Context) []*FMessage {
	startTime := time.Now()
	endTime := startTime.Add(time.Duration(gconf.ChatSvcConfig.FetchIntervalInSec) * time.Second)

	for {
		messages := s.getMessages()
		if len(messages) != 0 {
			return messages
		}

		if time.Now().After(endTime) {
			break
		}

		select {
		case <-c.Done():
		case <-time.After(gconf.ChatSvcConfig.FetchLoopInterval):
		}
	}

	return newEmptyMessages(cms.PushdEventTypeFetchTimeout)
}

func newEmptyMessages(eventType cms.EPushdEventType) []*FMessage {
	return []*FMessage{{EventType: eventType}}
}

// 유저가 pushd에 handleStatus 호출할 때 설정.
// 채팅 메시지의 전송 시작을 트리거한다.
func (s *FPushSession) OnConnected() bool {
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
