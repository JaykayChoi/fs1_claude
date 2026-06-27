package schedule

import (
	"context"
	"time"

	"fs1/common/zapper"
	"fs1/cvar"
	"fs1/lobbyd/wdb"
)

// Trade 시세 mean reversion — FS1's FIRST scheduled cron job (the schedule framework had
// zero jobs before this). Each fire advances every server's per-(port,goods) 시세 one
// mean-reverting step toward 100, recovering faster for ports with higher commerce
// level × Port.TradePower × server CCU (the mean-reversion math + per-server fan-out
// core live in RunMeanReversionCycle; this file is the realmd registration + per-fire
// wiring).
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin runs the SAME mean
// reversion (the genv-driven formula mirrored in C#) but advances it by wall-clock
// catch-up at login instead of a cron — single-player has no realmd. See
// LocalTradeBackend.

// RegisterTradePricePercentJob registers the hourly recompute on the scheduler. Cadence
// is the cvar tradePricePercent.recomputeCron (default "0 * * * *"); PerServer scope fans
// the handler out once per server (one realmd owns all servers). Call AFTER cvar.Load
// (it reads the cron spec from the cvar) and after the server-list provider starts.
func RegisterTradePricePercentJob(sch *FScheduler) error {
	// The cron spec is read ONCE here at registration, so changing tradePricePercent.recomputeCron
	// in the cvar file requires a realmd RESTART to take effect (re-registering a cron mid-run is
	// out of scope). The OTHER tradePricePercent fields DO hot-reload — runTradePricePercentForServer
	// reads cvar.Var().TradePricePercent fresh on every fire.
	spec := cvar.Var().TradePricePercent.RecomputeCron
	return sch.RegisterPerServer("trade_price_percent_recompute", spec, runTradePricePercentForServer)
}

// runTradePricePercentForServer is the per-server handler. CCU = the server's persisted
// population (servers.population, refreshed by the server-list provider) — realmd is
// a separate process from lobbyd, so it CANNOT read lobbyd's in-memory social.GetCcu;
// the persisted population is the cross-process CCU source. The RNG is seeded from
// wall-clock so successive hours differ while a single run is reproducible from the
// logged seed. Per-port write errors are isolated inside RunMeanReversionCycle; a returned
// error is logged by the scheduler's Recover/skip chain.
func runTradePricePercentForServer(srv *wdb.FServer) error {
	ctx := context.Background()
	cv := cvar.Var().TradePricePercent
	seed := time.Now().UnixNano() ^ (int64(srv.ServerId) << 32)
	rng := NewRng(seed)

	moved, err := RunMeanReversionCycle(ctx, srv.ServerId, int32(srv.Population), cv, rng)
	zapper.Info("Trade 시세 recompute cycle",
		"ServerId", srv.ServerId, "Ccu", srv.Population, "Moved", moved, "Seed", seed)
	return err
}
