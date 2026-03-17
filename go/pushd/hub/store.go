package hub

import (
	"fs1/cms"
	"fs1/proto/co"
	"fs1/pushd/gconf"
)

type FStoreChannels map[cms.FChannelId]*FChatChannelEx

type FStore struct {
	cached            bool
	shouldNotCache    bool
	Preference        string
	LastModifiedInSec int64
	Channels          FStoreChannels
}

func NewStore() *FStore {
	return &FStore{
		shouldNotCache: !gconf.PrefCacheEnabled,
		Channels:       make(FStoreChannels),
	}
}

func (this *FStore) ShouldNotCache() bool {
	return this.shouldNotCache
}

func (this *FStore) SetShouldNotCache(flag bool) {
	this.shouldNotCache = flag
}

func (this *FStore) Cached() bool {
	return this.cached
}

func (this *FStore) SetCached(enableCache bool) {
	this.cached = enableCache
}

// 세션마다 달라져야 하는 데이터 리셋하기
func (this *FStore) Reset() {
	this.Channels = make(FStoreChannels)
}

func (this *FStoreChannels) ToProto() []co.FChatChannel {
	ret := make([]co.FChatChannel, 0)

	ret = append(ret, systemChannel.FChatChannel)
	for _, chatChan := range *this {
		ret = append(ret, chatChan.FChatChannel)
	}

	return ret
}
