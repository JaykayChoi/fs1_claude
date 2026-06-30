#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the personal-investment accumulator (상업 투자 누적치) authority. Trade
    // itself is a PURE mutation backend with no status event (LocalTradeBackend), but its in-memory
    // Secure* accumulator model (LocalTownInvestAccumModel) IS persisted state that must load at login —
    // so this thin ILocalStatusLoader reads the redis(key,value) row for the active save's user and
    // stamps the shared model, exactly as LocalTradeTaxLoader loads the shared LocalTradeTaxModel.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads the accum
    // from persistent Redis per request and holds NO in-memory accumulator model, so it needs no
    // login-time load. The localbackend is client-side single-player, so its accumulator authority is an
    // in-memory Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded
    // mid-session (write-through on each invest keeps model == DB). See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — unlike every other ILocalStatusLoader (which builds + publishes an L2C
    // status DTO a Store ingests), the accumulator feeds the invest seam (the future invest action), not
    // a Store. There is no client-facing accum status surface yet (the invest packet API is deferred —
    // mirror of the go seam shipping caller-less). Order is LAST (after 시세 6 / tax 7 / commerce 8 /
    // catch-up 9 / bought 10) — nothing depends on it during the login sweep.
    public sealed class LocalTownInvestAccumLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 11;

        private readonly LocalBackend backend;
        private readonly ILocalTownInvestAccumDatabase db;
        private readonly LocalTownInvestAccumModel accumModel;

        public LocalTownInvestAccumLoader(
            LocalBackend backend, ILocalTownInvestAccumDatabase db, LocalTownInvestAccumModel accumModel)
        {
            this.backend = backend;
            this.db = db;
            this.accumModel = accumModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored per-port accum (empty until a first invest) and stamp the shared
        // model with the active save id (so a future invest's freshness guard accepts it). No publish —
        // the accumulator is consumed by the invest seam, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TownInvestAccumRow> rows =
                await db.GetActiveSaveInvestAccumRowsAsync();
            accumModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
