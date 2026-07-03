package hub

import (
	"errors"
	"fs1/cms"
	"fs1/proto/co"
	"sync"
)

type FChatChannelEx struct {
	co.FChatChannel
	// 서버 측 CMS row. 클라에 전송되는 co.FChatChannel 에는 ChatCategoryNo 필드가 없어
	// 클라 측에서는 역추적 불가 — 서버 측 정책 enforcement (text limit, use_not_chat 등) 전용.
	// FS1: proto co.FChatChannel 에 ChatCategoryNo 필드를 추가하면 클라 측에서도 row lookup 가능.
	ChatCategoryRow *cms.FChatCategoryRow
}

// fChannel represents a communication channel with an ID and a map of users.
type fChannel struct {
	FChatChannelEx

	mu       sync.RWMutex
	users    map[cms.FUserId]*FPushSession
	msgQueue *FChatMsgQueue
}

var (
	gErrUserNotFound  = errors.New("error user not found")
	gErrSessionClosed = errors.New("session is closed")
)

func newChannel(chatCategoryType cms.EChatCategoryType, name string) *fChannel {
	// CMS row lookup. ChatCategory CSV 에 해당 카테고리 row 가 없으면 nil 반환 → 채널 생성 거부.
	// hub.Start 가 systemChannel / globalChannel 모두 이 함수로 만들므로 두 row 가 CSV 에
	// 반드시 있어야 pushd 가 부팅한다 (cms/data/ChatCategory.csv 참조).
	row := cms.GetChatCategoryRow(chatCategoryType)
	if row == nil {
		return nil
	}
	chanName := name

	// msgQueue 크기 = row.LoadChatAmount. cms 결함으로 0 이 들어오면 FChatMsgQueue.Enqueue 의
	// modulo 연산이 divide-by-zero panic 을 일으키므로 fallback 1 로 보호.
	// (1 이면 가장 최근 1개만 유지 — 채팅 history 의미는 사실상 없어지지만 통신 자체는 작동.)
	queueSize := int(row.LoadChatAmount)
	if queueSize <= 0 {
		queueSize = 1
	}

	return &fChannel{
		FChatChannelEx: FChatChannelEx{
			FChatChannel: co.FChatChannel{
				// FS1: co.FChatChannel 에 ChatCategoryNo 필드 미정의 (proto 미확장).
				// 서버 측 식별은 ChatCategoryRow 필드로 처리. proto 확장 시 ChatCategoryNo: row.No 복원.
				ChanId:   cms.FChannelId(generateId()),
				ChanName: chanName,
			},
			ChatCategoryRow: row,
		},
		users:    make(map[cms.FUserId]*FPushSession),
		msgQueue: NewChatMsgQueue(queueSize),
	}
}

func (cs *fChannel) Id() cms.FChannelId {
	return cs.FChatChannel.ChanId
}

// add inserts a user into this channel's member set.
func (cs *fChannel) add(user *FPushSession) {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	cs.users[user.UserId()] = user
}

func (cs *fChannel) hasUser(userId cms.FUserId) bool {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	_, exist := cs.users[userId]
	return exist
}

// del removes a user from this channel's member set.
func (cs *fChannel) del(userId cms.FUserId) error {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	if _, exist := cs.users[userId]; !exist {
		return gErrUserNotFound
	}

	delete(cs.users, userId)
	return nil
}

// clear removes all users from this channel's member set.
func (cs *fChannel) clear() {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	cs.users = make(map[cms.FUserId]*FPushSession)
}

// len returns the number of users in this channel's member set.
func (cs *fChannel) len() int {
	cs.mu.RLock()
	defer cs.mu.RUnlock()

	return len(cs.users)
}

func (cs *fChannel) each(cb func(*FPushSession)) {
	cs.mu.RLock()
	defer cs.mu.RUnlock()

	for _, ch := range cs.users {
		cb(ch)
	}
}
