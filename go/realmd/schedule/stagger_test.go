package schedule

import (
	"slices"
	"sync/atomic"
	"testing"
	"time"
)

// AC#7 — StaggeredRun fires handlers in delay order.
func TestStaggeredRun_FiresInDelayOrder(t *testing.T) {
	// index -> delay: 0=60ms, 1=20ms, 2=40ms  => fire order [1, 2, 0].
	delays := []time.Duration{60 * time.Millisecond, 20 * time.Millisecond, 40 * time.Millisecond}
	fired := make(chan int, len(delays))

	StaggeredRun(len(delays),
		func(i int) time.Duration { return delays[i] },
		func(i int) { fired <- i },
		nil, // nil stop never cancels
	)
	close(fired)

	var order []int
	for i := range fired {
		order = append(order, i)
	}
	if want := []int{1, 2, 0}; !slices.Equal(order, want) {
		t.Fatalf("fire order=%v, want %v", order, want)
	}
}

// AC#7 — closing stop before any delay elapses cancels all pending handlers.
func TestStaggeredRun_StopCancelsPending(t *testing.T) {
	stop := make(chan struct{})
	var count int32

	done := make(chan struct{})
	go func() {
		StaggeredRun(5,
			func(int) time.Duration { return 500 * time.Millisecond },
			func(int) { atomic.AddInt32(&count, 1) },
			stop,
		)
		close(done)
	}()
	close(stop) // cancel before the 500ms delays elapse

	select {
	case <-done:
	case <-time.After(2 * time.Second):
		t.Fatal("StaggeredRun did not return after stop")
	}
	if c := atomic.LoadInt32(&count); c != 0 {
		t.Fatalf("handlers fired=%d after immediate stop, want 0", c)
	}
}

// n == 0 is a clean no-op: neither delayFn nor handler is ever called, and the
// call returns immediately.
func TestStaggeredRun_ZeroIsNoop(t *testing.T) {
	StaggeredRun(0,
		func(int) time.Duration { t.Fatal("delayFn called for n=0"); return 0 },
		func(int) { t.Fatal("handler called for n=0") },
		nil,
	)
}

// With no stop and zero delays, every key fires exactly once.
func TestStaggeredRun_AllFireWithoutStop(t *testing.T) {
	var n int32
	StaggeredRun(20,
		func(int) time.Duration { return 0 },
		func(int) { atomic.AddInt32(&n, 1) },
		nil,
	)
	if n != 20 {
		t.Fatalf("fired=%d, want 20", n)
	}
}

// A panic in one key's handler is isolated — the other keys still fire.
func TestStaggeredRun_PanicIsolatedPerKey(t *testing.T) {
	var n int32
	StaggeredRun(5,
		func(int) time.Duration { return 0 },
		func(i int) {
			atomic.AddInt32(&n, 1)
			if i == 2 {
				panic("boom")
			}
		},
		nil,
	)
	if n != 5 {
		t.Fatalf("fired=%d, want 5 (one key's panic must not stop the others)", n)
	}
}
