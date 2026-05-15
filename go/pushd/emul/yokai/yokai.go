package yokai

import (
	"fs1/cms"
	"fs1/pushd/emul"
	"fs1/pushd/hub"
	"maps"
)

type FYokaiStore struct {
	sessions *hub.FSafeSet[uint64, *emul.FEmulSession]
	channels hub.FStoreChannels
}

type FYokai struct {
	emul.FEmulClient
	// store
	store *FYokaiStore
}

func New(config *emul.FConfig) *FYokai {
	return &FYokai{
		FEmulClient: emul.FEmulClient{
			SvcName:    config.SvcName,
			BaseUrl:    config.BaseUrl,
			HttpClient: config.HttpClient,
			Header:     maps.Clone(emul.CommonHeader),
		},
		store: newStore(),
	}
}

func newStore() *FYokaiStore {
	return &FYokaiStore{
		sessions: hub.NewSafeSet[uint64, *emul.FEmulSession](),
		channels: make(hub.FStoreChannels),
	}
}

func (this *FYokai) Store() *FYokaiStore {
	return this.store
}

func (this *FYokaiStore) AddSession(s *emul.FEmulSession) bool {
	return this.sessions.Add(s)
}

func (this *FYokaiStore) AddChannel(c *hub.FChatChannelEx) {
	this.channels[c.ChanId] = c
}

func (this *FYokaiStore) DeleteChannelById(chanId cms.FChannelId) {
	delete(this.channels, chanId)
}

func (this *FYokaiStore) GetSession(sessionId uint64) *emul.FEmulSession {
	if s, ok := this.sessions.Get(sessionId); ok {
		return s
	}
	return nil
}

func (this *FYokaiStore) GetChannel(chanId cms.FChannelId) *hub.FChatChannelEx {
	if c, ok := this.channels[chanId]; ok {
		return c
	}
	return nil
}

func (this *FYokaiStore) GetChannelByType(chatCategory cms.EChatCategoryType) *hub.FChatChannelEx {
	// FS1: temp.ChatCategoryRow 필드 미정의(주석됨)로 카테고리 검색 비활성화. 항상 nil 반환.
	// for _, temp := range this.channels {
	// 	if temp.ChatCategoryRow.ChatCategoryType == chatCategory {
	// 		return temp
	// 	}
	// }
	_ = chatCategory
	return nil
}

func (this *FYokaiStore) GetChannelByName(name string) *hub.FChatChannelEx {
	for _, temp := range this.channels {
		if temp.ChanName == name {
			return temp
		}
	}
	return nil
}
