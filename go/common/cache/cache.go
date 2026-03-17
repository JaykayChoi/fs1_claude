package cache

import (
	"fs1/common/zapper"
	"sync"
	"time"

	"github.com/elliotchance/orderedmap/v2"
)

type IStore interface {
	ShouldNotCache() bool
	SetShouldNotCache(bool)
	Cached() bool
	SetCached(bool)
}

type FManager[K comparable, V IStore] struct {
	lock            sync.Mutex
	entries         *orderedmap.OrderedMap[K, *FCacheEntry[V]]
	cacheEnabled    bool
	cacheTimeout    time.Duration
	cacheMaxEntries int
	newStoreCb      func() V
	keyName         string // for logging
	reqCount        int
	hitCount        int
}

type FCacheEntry[V IStore] struct {
	store       V
	expireTimer *time.Timer
}

type FStat struct {
	Size     int
	ReqCount int
	HitCount int
	HitRatio float32
}

// FManager is the cache manager that holds all the cache entries
// by FManager, we can get the store by key and after using the store, we can put it back to the cache
func NewManager[K comparable, V IStore](keyName string,
	cacheEnabled bool, cacheTimeout time.Duration, cacheMaxEntries int,
	newStoreCb func() V) *FManager[K, V] {

	manager := &FManager[K, V]{
		entries:         orderedmap.NewOrderedMap[K, *FCacheEntry[V]](),
		lock:            sync.Mutex{},
		cacheEnabled:    cacheEnabled,
		cacheTimeout:    cacheTimeout,
		cacheMaxEntries: cacheMaxEntries,
		newStoreCb:      newStoreCb,
		keyName:         keyName,
		reqCount:        0,
		hitCount:        0,
	}

	zapper.Info("Cache initialized",
		"Enabled", cacheEnabled,
		"Timeout", cacheTimeout, "MaxEntries", cacheMaxEntries)

	return manager
}

func (this *FManager[K, V]) Stat() *FStat {
	stat := &FStat{}

	if !this.cacheEnabled {
		return stat
	}

	this.lock.Lock()
	defer this.lock.Unlock()

	stat.Size = this.entries.Len()
	stat.ReqCount = this.reqCount
	stat.HitCount = this.hitCount

	if stat.ReqCount != 0 {
		stat.HitRatio = float32(stat.HitCount) / float32(stat.ReqCount) * 100
	}

	return stat
}

func (this *FManager[K, V]) Has(key K) bool {
	if !this.cacheEnabled {
		return false
	}

	this.lock.Lock()
	defer this.lock.Unlock()

	return this.entries.Has(key)
}

func (this *FManager[K, V]) GetStore(key K) V {
	if !this.cacheEnabled {
		return this.newStoreCb()
	}

	this.lock.Lock()
	defer this.lock.Unlock()

	this.reqCount++

	if entry, ok := this.entries.Get(key); ok {
		this.entries.Delete(key)

		entry.expireTimer.Stop()

		zapper.Debug("Cache removed", "Reason", "Hit", this.keyName, key)

		this.hitCount++

		return entry.store
	}

	return this.newStoreCb()
}

func (this *FManager[K, V]) RemoveStore(key K) {
	if !this.cacheEnabled {
		return
	}

	this.lock.Lock()
	defer this.lock.Unlock()

	if entry, ok := this.entries.Get(key); ok {
		this.entries.Delete(key)
		entry.expireTimer.Stop()
		zapper.Debug("Cache removed", "Reason", "Remove", this.keyName, key)
	}
}

func (this *FManager[K, V]) PutStore(key K, store V) {
	if !this.cacheEnabled {
		return
	}

	if store.ShouldNotCache() {
		return
	}

	this.lock.Lock()
	defer this.lock.Unlock()

	if _, ok := this.entries.Get(key); ok {
		zapper.Warn("Cache has existing data while put", this.keyName, key)
	}

	if this.entries.Len() >= this.cacheMaxEntries {
		front := this.entries.Front()
		this.entries.Delete(front.Key)
		zapper.Info("Cache removed", "Reason", "Full", this.keyName, front.Key)
	}

	expireTimer := time.AfterFunc(this.cacheTimeout, func() {
		if entry := this.expireByTimer(key); entry != nil {
			zapper.Info("Cache Removed", "Reason", "Expire", this.keyName, key)
		}
	})

	store.SetCached(true)

	entry := &FCacheEntry[V]{
		store:       store,
		expireTimer: expireTimer,
	}

	this.entries.Set(key, entry)
}

func (this *FManager[K, V]) expireByTimer(key K) *FCacheEntry[V] {
	this.lock.Lock()
	defer this.lock.Unlock()

	if entry, ok := this.entries.Get(key); ok {
		this.entries.Delete(key)
		return entry
	}

	return nil
}
