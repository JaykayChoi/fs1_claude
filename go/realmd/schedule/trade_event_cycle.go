package schedule

import (
	"context"

	"fs1/cms"
	"fs1/cvar"
	"fs1/lobbyd/genv"
)

// RunTradeEventCycle runs ONE server's 교역 이벤트(phase 5) occurrence/retention pass and returns
// the resulting per-fire event snapshot (portNo → goodsNo → eventType) for the mean-reversion
// override to consume. It is the FIRST task of a schedule fire, BEFORE the N mean-reversion
// catch-up cycles, and — unlike mean reversion — it runs EXACTLY ONCE per fire (NO catch-up): a
// missed fire is not replayed, by design (events are a live coin-flip, not an accumulator).
//
// LOOP (locked): per port (ascending, settlement excluded — the SAME set the mean-reversion cycle
// uses), per tradable + valid-band goods:
//   - if an event is already active at (port, goods): roll the RETENTION dice
//     (rng.UpTo(9999) < retainProbBp keep, else delete) and continue REGARDLESS.
//   - else: roll the OCCURRENCE dice (rng.UpTo(9999) < occurProbBp); on a hit pick a type
//     1/4 uniform (Soar/Slump/Shortage/Glut = 1 + rng.UpTo(3)) and store it.
//
// It writes ONLY the event store (tradeEvents:{serverId}:{portNo}) — the 시세 itself is moved by
// the mean-reversion cycle (which forces an evented goods into the event band). The probabilities
// are bp out of 10000 (UpTo(9999) yields [0,9999] = 10000 equiprobable outcomes, so
// `< occurProbBp` realizes occurProbBp/10000). The per-fire rng is SHARED with the mean-reversion
// cycles and consumed HERE FIRST (event dice before any AdvanceTick draw).
//
// SERVER-PARITY: go/../LocalTradePricePercentCatchup.cs#RunTradeEventPass — change both sides
// (the localbackend twin runs this same pass ONCE per catch-up pass against LocalTradeEventModel).
func RunTradeEventCycle(ctx context.Context, serverId cms.FServerId, cv cvar.FTradePricePercentCvar, rng IRng) (snapshot map[cms.FPortNo]map[cms.FGoodsNo]cms.ETradeEventType, err error) {
	te := cv.Schedule.TradeEvent
	occurProbBp := int32(te.OccurProbBp)
	retainProbBp := int32(te.RetainProbBp)

	snapshot = make(map[cms.FPortNo]map[cms.FGoodsNo]cms.ETradeEventType)
	var firstErr error
	for _, port := range buildSortedNonSettlementPorts() {
		// The live events for this port (one HGETALL); mutate this map in place as the dice
		// resolve so it becomes the port's post-cycle snapshot for the override.
		events := genv.TradeWorldStore.GetPortEvents(ctx, serverId, port.No)

		for _, goods := range cms.GoodsArr {
			if !goods.IsTradable {
				continue
			}
			// Same valid-band guard as the mean-reversion cycle, so the two passes iterate the
			// identical goods set (a goods whose 시세 can't move shouldn't receive an event).
			if goods.LowerLimitPricePercent <= 0 || goods.UpperLimitPricePercent < goods.LowerLimitPricePercent {
				continue
			}

			if _, has := events[goods.No]; has {
				// Already evented → retention dice ONLY; one event per key, so never re-roll
				// occurrence on an evented key. Keep on success; delete on failure.
				if rng.UpTo(9999) >= retainProbBp {
					if e := genv.TradeWorldStore.DeleteEvent(ctx, serverId, port.No, goods.No); e != nil {
						if firstErr == nil {
							firstErr = e
						}
						continue // write failed: leave the event in the snapshot (Redis still holds it)
					}
					delete(events, goods.No)
				}
				continue // continue REGARDLESS of the retention outcome
			}

			// No event → occurrence dice; on a hit pick a type 1/4 uniform and store it.
			if rng.UpTo(9999) < occurProbBp {
				eventType := cms.ETradeEventType(int32(cms.TradeEventTypeSoar) + rng.UpTo(3)) // [Soar..Glut]
				if e := genv.TradeWorldStore.SetEvent(ctx, serverId, port.No, goods.No, eventType); e != nil {
					if firstErr == nil {
						firstErr = e
					}
					continue // write failed: do not record in the snapshot
				}
				events[goods.No] = eventType
			}
		}

		if len(events) > 0 {
			snapshot[port.No] = events
		}
	}
	return snapshot, firstErr
}
