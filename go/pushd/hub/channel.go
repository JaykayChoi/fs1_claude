package hub

import (
	"errors"
	"fs1/cms"
	"fs1/proto/co"
	"sync"
)

type FChatChannelEx struct {
	co.FChatChannel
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
	row := cms.GetChatCategoryRow(chatCategoryType)
	if row == nil {
		return nil
	}
	chanName := row.Name
	if len(name) > 0 {
		chanName = name
	}

	return &fChannel{
		FChatChannelEx: FChatChannelEx{
			FChatChannel: co.FChatChannel{
				ChatCategoryNo: row.No,
				ChanId:         cms.FChannelId(generateId()),
				ChanName:       chanName,
			},
			ChatCategoryRow: row,
		},
		users:    make(map[cms.FUserId]*FPushSession),
		msgQueue: NewChatMsgQueue(int(row.LoadChatAmount)),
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
