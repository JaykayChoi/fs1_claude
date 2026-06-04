// StaggeredRun — a generic timezone/load stagger primitive.
//
// The legacy reference spread per-town work by the town's timezone offset
// (setTimeout(..., tz*30s)) so all towns did not hammer storage at the top of
// the hour. In FS1 the trade job will fan out over (server x town); this
// primitive provides the mechanism, town-agnostic, so the trade job adopts it
// unchanged when Town CMS lands. Phase 1 ships it with no live consumer (ruled
// in deliberately — it is pure and unit-tested in isolation).
package schedule

import (
	"sync"
	"time"

	"fs1/common/zapper"
)

// StaggeredRun invokes handler(i) for each i in [0, n), each delayed by
// delayFn(i) from the call, spreading the work over time. It honors stop: an
// index whose delay has not yet elapsed when stop is closed is cancelled (its
// handler never runs). Each handler is panic-isolated. StaggeredRun blocks
// until every scheduled (non-cancelled) handler has completed — so a caller
// running it inside a scheduled job keeps that job "in flight" for the whole
// stagger window, which is what makes SkipIfStillRunning suppress an
// overlapping next fire.
//
// The index form (rather than a generic key slice) keeps the primitive
// dependency-free; the caller maps i -> its own unit (server, or (server,town)).
func StaggeredRun(n int, delayFn func(i int) time.Duration, handler func(i int), stop <-chan struct{}) {
	var wg sync.WaitGroup
	for i := range n {
		delay := delayFn(i)
		wg.Go(func() {
			timer := time.NewTimer(delay)
			defer timer.Stop()

			select {
			case <-stop:
				return // cancelled before its delay elapsed
			case <-timer.C:
			}

			defer func() {
				if r := recover(); r != nil {
					zapper.Error("StaggeredRun handler panicked", "Index", i, "Panic", r)
				}
			}()
			handler(i)
		})
	}
	wg.Wait()
}
