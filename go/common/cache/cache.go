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

	// A zero/negative capacity is unusable when the cache is enabled: PutStore's
	// `Len() >= cacheMaxEntries` is immediately true on an empty map, so Front()
	// returns nil and the first put panics. Fail fast at construction. (A disabled
	// cache never reaches that path, so its capacity is irrelevant.)
	if cacheEnabled && cacheMaxEntries <= 0 {
		zapper.Fatal("Cache max entries must be > 0 when enabled",
			"KeyName", keyName, "MaxEntries", cacheMaxEntries)
	}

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

	if existing, ok := this.entries.Get(key); ok {
		// Overwrite of a live key: stop the old entry's timer first, otherwise it
		// leaks and could later fire against this key.
		existing.expireTimer.Stop()
		this.entries.Delete(key)
		zapper.Warn("Cache has existing data while put", this.keyName, key)
	}

	if this.entries.Len() >= this.cacheMaxEntries {
		front := this.entries.Front()
		// Stop the evicted entry's timer too — previously leaked, leaving a live
		// timer that would later run expireByTimer for an already-gone key.
		front.Value.expireTimer.Stop()
		this.entries.Delete(front.Key)
		zapper.Info("Cache removed", "Reason", "Full", this.keyName, front.Key)
	}

	store.SetCached(true)

	entry := &FCacheEntry[V]{
		store: store,
	}
	// Capture the SPECIFIC entry pointer, not just the key. If this key is later
	// checked out (GetStore deletes the entry) and re-Put with a fresh entry, the
	// original timer firing must NOT evict the fresh entry — expireByTimer deletes
	// only when the stored entry is still this exact pointer.
	entry.expireTimer = time.AfterFunc(this.cacheTimeout, func() {
		if this.expireByTimer(key, entry) {
			zapper.Info("Cache Removed", "Reason", "Expire", this.keyName, key)
		}
	})

	this.entries.Set(key, entry)
}

func (this *FManager[K, V]) expireByTimer(key K, expected *FCacheEntry[V]) bool {
	this.lock.Lock()
	defer this.lock.Unlock()

	if entry, ok := this.entries.Get(key); ok && entry == expected {
		this.entries.Delete(key)
		return true
	}

	return false
}
