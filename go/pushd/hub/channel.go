package hub

import (
	"errors"
	"fs1/cms"
	"fs1/proto/co"
	"sync"
)

type FChatChannelEx struct {
	co.FChatChannel
	// FS1: cms.FChatCategoryRow 미정의. 복원 시 주석 해제.
	// ChatCategoryRow *cms.FChatCategoryRow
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
	// FS1: cms.GetChatCategoryRow / cms.FChatCategoryRow 미정의. row 조회/필드 사용 라인 모두 주석.
	// row := cms.GetChatCategoryRow(chatCategoryType)
	// if row == nil {
	// 	return nil
	// }
	_ = chatCategoryType
	chanName := name

	return &fChannel{
		FChatChannelEx: FChatChannelEx{
			FChatChannel: co.FChatChannel{
				// FS1: co.FChatChannel.ChatCategoryNo 필드 + row.No 미정의. 복원 시 주석 해제.
				// ChatCategoryNo: row.No,
				ChanId:   cms.FChannelId(generateId()),
				ChanName: chanName,
			},
			// FS1: ChatCategoryRow 필드 + row 미정의. 복원 시 주석 해제.
			// ChatCategoryRow: row,
		},
		users: make(map[cms.FUserId]*FPushSession),
		// FS1: row.LoadChatAmount 미정의로 0 사용. 복원 시 int(row.LoadChatAmount) 로 변경.
		msgQueue: NewChatMsgQueue(0),
	}
}

func (cs *fChannel) Id() cms.FChannelId {
	return cs.FChatChannel.ChanId
}

// Add adds a new channel to the set.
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

// Del removes a channel from the set.
func (cs *fChannel) del(userId cms.FUserId) error {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	if _, exist := cs.users[userId]; !exist {
		return gErrUserNotFound
	}

	delete(cs.users, userId)
	return nil
}

// Clear removes all channels from the set.
func (cs *fChannel) clear() {
	cs.mu.Lock()
	defer cs.mu.Unlock()

	cs.users = make(map[cms.FUserId]*FPushSession)
}

// Len returns the number of channels in the set.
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
