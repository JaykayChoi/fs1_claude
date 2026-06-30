package schedule

// Tests the 교역 이벤트(phase 5) occurrence/retention cycle (trade_event_cycle.go) and the
// mean-reversion event-band OVERRIDE (price_percent_mean_reversion_cycle.go) against the
// in-memory wredis backend + the synthetic Port/Goods graph from
// price_percent_mean_reversion_cycle_test.go (seedCycleCms / tcWalkPort / tcGoodsBand).
//
// The dice are driven by a scripted IRng (fakeEventRng) so occurrence/retention/type outcomes
// are deterministic — RunTradeEventCycle consumes, per (port,goods): one UpTo(9999) (retention
// if already evented, else occurrence) and, on an occurrence hit, one UpTo(3) (type pick).

import (
	"context"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
)

// fakeEventRng returns a scripted sequence of UpTo() values (consumed in order; clamped to
// [0,n]); once exhausted it returns 0. Sign/Pct are fixed (unused by the event cycle).
type fakeEventRng struct {
	upto []int32
	i    int
}

func (this *fakeEventRng) Sign() int32 { return 1 }
func (this *fakeEventRng) Pct() int32  { return 0 }
func (this *fakeEventRng) UpTo(n int32) int32 {
	var v int32
	if this.i < len(this.upto) {
		v = this.upto[this.i]
		this.i++
	}
	if v < 0 {
		v = 0
	}
	if v > n {
		v = n
	}
	return v
}

// eventCvar = cycleCvar + a TradeEvent block with mid (5000bp) occurrence/retention so a scripted
// UpTo of 0 is a hit/keep and 9999 is a miss/delete. Bands are distinct per type so a stored type
// is identifiable by its band.
func eventCvar() cvar.FTradePricePercentCvar {
	cv := cycleCvar()
	cv.Schedule.TradeEvent = cvar.FTradeEventCvar{
		OccurProbBp:  5000,
		RetainProbBp: 5000,
		Soar:         cvar.FTradeEventBandCvar{Lower: 130, Upper: 200},
		Slump:        cvar.FTradeEventBandCvar{Lower: 50, Upper: 80},
		Shortage:     cvar.FTradeShortageCvar{Lower: 110, Upper: 180, BuyableMultBp: 3000},
		Glut:         cvar.FTradeGlutCvar{Lower: 60, Upper: 90, ImpactMultBp: 20000, BuyableMultBp: 20000},
	}
	return cv
}

// TestRunTradeEventCycle_OccurrenceStoresRolledType — an occurrence hit stores the type the
// 1/4 dice rolled. UpTo: [0]=occurrence hit (<5000), [2]=type pick → Soar(1)+2 = Shortage.
func TestRunTradeEventCycle_OccurrenceStoresRolledType(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := eventCvar()

	rng := &fakeEventRng{upto: []int32{0, 2}} // occurrence hit, then type=Shortage
	snap, err := RunTradeEventCycle(ctx, tcServerId, cv, rng)
	if err != nil {
		t.Fatalf("event cycle: %v", err)
	}
	if got := genv.TradeWorldStore.GetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand); got != cms.TradeEventTypeShortage {
		t.Fatalf("stored event: want Shortage(%d), got %d", cms.TradeEventTypeShortage, got)
	}
	if snap[tcWalkPort][tcGoodsBand] != cms.TradeEventTypeShortage {
		t.Fatalf("snapshot: want Shortage at (walk,band), got %v", snap[tcWalkPort][tcGoodsBand])
	}
	// The invalid-band goods (tcGoodsNoBnd) is skipped — never evented.
	if got := genv.TradeWorldStore.GetEvent(ctx, tcServerId, tcWalkPort, tcGoodsNoBnd); got != cms.TradeEventTypeNone {
		t.Fatalf("invalid-band goods must be skipped, got event %d", got)
	}
}

// TestRunTradeEventCycle_OccurrenceMissStoresNothing — an occurrence miss leaves no event.
func TestRunTradeEventCycle_OccurrenceMissStoresNothing(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := eventCvar()

	rng := &fakeEventRng{upto: []int32{9999}} // occurrence miss (>=5000)
	if _, err := RunTradeEventCycle(ctx, tcServerId, cv, rng); err != nil {
		t.Fatalf("event cycle: %v", err)
	}
	if got := genv.TradeWorldStore.GetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand); got != cms.TradeEventTypeNone {
		t.Fatalf("occurrence miss must store no event, got %d", got)
	}
}

// TestRunTradeEventCycle_EventedKeySkipsOccurrence_RetentionKeeps — an already-evented key rolls
// the retention dice ONLY (never the occurrence dice) and keeps on success. Exactly ONE UpTo draw
// is consumed (proving occurrence was skipped).
func TestRunTradeEventCycle_EventedKeySkipsOccurrence_RetentionKeeps(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := eventCvar()

	if err := genv.TradeWorldStore.SetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand, cms.TradeEventTypeSoar); err != nil {
		t.Fatalf("seed event: %v", err)
	}
	rng := &fakeEventRng{upto: []int32{0}} // retention keep (<5000)
	snap, err := RunTradeEventCycle(ctx, tcServerId, cv, rng)
	if err != nil {
		t.Fatalf("event cycle: %v", err)
	}
	if got := genv.TradeWorldStore.GetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand); got != cms.TradeEventTypeSoar {
		t.Fatalf("retention keep: want Soar retained, got %d", got)
	}
	if rng.i != 1 {
		t.Fatalf("evented key must consume ONLY the retention dice (1 draw), consumed %d", rng.i)
	}
	if snap[tcWalkPort][tcGoodsBand] != cms.TradeEventTypeSoar {
		t.Fatalf("snapshot must carry the retained event")
	}
}

// TestRunTradeEventCycle_RetentionFailDeletes — a failed retention dice deletes the event.
func TestRunTradeEventCycle_RetentionFailDeletes(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := eventCvar()

	if err := genv.TradeWorldStore.SetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand, cms.TradeEventTypeSoar); err != nil {
		t.Fatalf("seed event: %v", err)
	}
	rng := &fakeEventRng{upto: []int32{9999}} // retention fail (>=5000) → delete
	snap, err := RunTradeEventCycle(ctx, tcServerId, cv, rng)
	if err != nil {
		t.Fatalf("event cycle: %v", err)
	}
	if got := genv.TradeWorldStore.GetEvent(ctx, tcServerId, tcWalkPort, tcGoodsBand); got != cms.TradeEventTypeNone {
		t.Fatalf("retention fail: want event deleted, got %d", got)
	}
	if _, has := snap[tcWalkPort]; has {
		t.Fatalf("snapshot must not carry a deleted event")
	}
}

// TestRunMeanReversionCycle_EventOverridesIntoBand — an active event forces the 시세 into the
// event's band (Soar 130–200) in ONE cycle, even though the goods band is [50,200] and the seed is
// 100 (normal mean reversion would barely move it). Proves the override uses the EVENT band.
func TestRunMeanReversionCycle_EventOverridesIntoBand(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := eventCvar()

	if err := genv.TradeWorldStore.SetPortPercents(ctx, tcServerId, tcWalkPort,
		map[cms.FGoodsNo]float64{tcGoodsBand: 100}); err != nil {
		t.Fatalf("seed percent: %v", err)
	}

	portEvents := map[cms.FPortNo]map[cms.FGoodsNo]cms.ETradeEventType{
		tcWalkPort: {tcGoodsBand: cms.TradeEventTypeSoar},
	}
	rng := NewRng(7)
	if _, err := RunMeanReversionCycle(ctx, tcServerId, int32(cv.CcuBase), cv, rng, portEvents); err != nil {
		t.Fatalf("cycle: %v", err)
	}

	got := genv.TradeWorldStore.GetPercent(ctx, tcServerId, tcWalkPort, tcGoodsBand)
	if got < 130 || got > 200 {
		t.Fatalf("event override: want 시세 in Soar band [130,200] after one cycle, got %d", got)
	}
}
