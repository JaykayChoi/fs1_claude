package hub

import "sync"

type IDer[K comparable] interface {
	Id() K
}

type FSafeSet[K comparable, T IDer[K]] struct {
	mu      sync.RWMutex
	members map[K]T // key is session id
}

func NewSafeSet[K comparable, T IDer[K]]() *FSafeSet[K, T] {
	return &FSafeSet[K, T]{
		members: make(map[K]T),
	}
}

func (ss *FSafeSet[K, T]) Get(id K) (T, bool) {
	ss.mu.RLock()
	defer ss.mu.RUnlock()

	ret, ok := ss.members[id]
	return ret, ok
}

func (ss *FSafeSet[K, T]) GetByCond(cb func(T) bool) (T, bool) {
	ss.mu.RLock()
	defer ss.mu.RUnlock()

	var s T
	for _, s = range ss.members {
		if cb(s) {
			return s, true
		}
	}

	return s, false
}

func (ss *FSafeSet[K, T]) Add(s T) bool {
	ss.mu.Lock()
	defer ss.mu.Unlock()

	id := s.Id()
	if ss.containsImpl(id) {
		return false
	}

	ss.members[id] = s
	return true
}

func (ss *FSafeSet[K, T]) Del(id K) bool {
	ss.mu.Lock()
	defer ss.mu.Unlock()

	if !ss.containsImpl(id) {
		return false
	}

	delete(ss.members, id)
	return true
}

func (ss *FSafeSet[K, T]) Clear() {
	ss.mu.Lock()
	defer ss.mu.Unlock()

	ss.members = make(map[K]T)
}

func (ss *FSafeSet[K, T]) each(cb func(T)) {
	ss.mu.RLock()
	defer ss.mu.RUnlock()

	for _, s := range ss.members {
		cb(s)
	}
}

func (ss *FSafeSet[K, T]) first(cb func(T)) {
	ss.mu.RLock()
	defer ss.mu.RUnlock()

	for _, s := range ss.members {
		cb(s)
		return
	}
}

func (ss *FSafeSet[K, T]) Len() int {
	ss.mu.RLock()
	defer ss.mu.RUnlock()

	return len(ss.members)
}

// Non thread-safe function
func (ss *FSafeSet[K, T]) containsImpl(id K) bool {
	_, present := ss.members[id]
	return present
}
