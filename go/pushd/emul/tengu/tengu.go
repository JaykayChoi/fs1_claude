package tengu

import (
	"fmt"
	"fs1/cms"
	"fs1/pushd/emul"
	"fs1/pushd/hub"
	"maps"
	"sync"
	"sync/atomic"
)

type FTenguStore struct {
	session    *emul.FEmulSession
	channels   hub.FStoreChannels
	Preference string

	SendFetchCnt atomic.Int32
	RecvFetchCnt atomic.Int32

	mu      sync.RWMutex
	recvMsg []string
}

type FTengu struct {
	emul.FEmulClient
	// store
	store *FTenguStore
}

var gHeaderSessionIdKey string

func Init(headerSessionIdKey string) {
	gHeaderSessionIdKey = headerSessionIdKey
}

func New(config *emul.FConfig, s *emul.FEmulSession) *FTengu {
	ret := &FTengu{
		FEmulClient: emul.FEmulClient{
			SvcName:    config.SvcName,
			BaseUrl:    config.BaseUrl,
			HttpClient: config.HttpClient,
			Header:     maps.Clone(emul.CommonHeader),
		},
		store: newStore(),
	}
	ret.setSession(s)

	return ret
}

func newStore() *FTenguStore {
	return &FTenguStore{
		channels: make(hub.FStoreChannels),
		recvMsg:  make([]string, 0),
	}
}

func (this *FTengu) Store() *FTenguStore {
	return this.store
}

func (this *FTengu) setSession(s *emul.FEmulSession) {
	sessionId := fmt.Sprintf("%v", s.SessonId)

	this.Header[gHeaderSessionIdKey] = sessionId
	this.store.session = s
}

func (this *FTenguStore) AddChannel(c *hub.FChatChannelEx) {
	this.channels[c.ChanId] = c
}

func (this *FTenguStore) DeleteChannel(chanId cms.FChannelId) {
	delete(this.channels, chanId)
}

func (this *FTenguStore) GetSession() *emul.FEmulSession {
	return this.session
}

func (this *FTenguStore) GetChannels() []*hub.FChatChannelEx {
	ret := make([]*hub.FChatChannelEx, 0)

	for _, temp := range this.channels {
		ret = append(ret, temp)
	}
	return ret
}

func (this *FTenguStore) GetChannel(chanId cms.FChannelId) *hub.FChatChannelEx {
	if c, ok := this.channels[chanId]; ok {
		return c
	}
	return nil
}

func (this *FTenguStore) GetChannelByType(chatCategory cms.EChatCategoryType) *hub.FChatChannelEx {
	// FS1: temp.ChatCategoryRow 필드 미정의(주석됨)로 카테고리 검색 비활성화. 항상 nil 반환.
	// for _, temp := range this.channels {
	// 	if temp.ChatCategoryRow.ChatCategoryType == chatCategory {
	// 		return temp
	// 	}
	// }
	_ = chatCategory
	return nil
}

func (this *FTenguStore) GetChannelByName(name string) *hub.FChatChannelEx {
	for _, temp := range this.channels {
		if temp.ChanName == name {
			return temp
		}
	}
	return nil
}

func (this *FTenguStore) ClearMessages() {
	this.SendFetchCnt.Store(0)
	this.RecvFetchCnt.Store(0)

	this.mu.Lock()
	defer this.mu.Unlock()

	this.recvMsg = make([]string, 0)
}

func (this *FTenguStore) AddRecvMessage(payload string) {
	this.mu.Lock()
	defer this.mu.Unlock()

	this.recvMsg = append(this.recvMsg, payload)
}

func (this *FTenguStore) GetRecvMessages() []string {
	this.mu.Lock()
	defer this.mu.Unlock()

	ret := make([]string, 0)

	for _, msg := range this.recvMsg {
		ret = append(ret, msg)
	}
	return ret
}
