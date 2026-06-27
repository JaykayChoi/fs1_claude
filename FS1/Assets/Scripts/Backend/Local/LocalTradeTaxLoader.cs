#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the trade 총독 tax (per-port tariff, 천분율) authority. Trade itself is a
    // PURE mutation backend with no status event (LocalTradeBackend), but its in-memory Secure* tax
    // model (LocalTradeTaxModel) IS persisted state that must load at login — so this thin
    // ILocalStatusLoader reads the redis(key,value) row for the active save and stamps the shared
    // model, exactly as LocalTradePricePercentLoader loads the shared LocalTradePricePercentModel.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads the
    // tax permille from persistent Redis per request and holds NO in-memory tax model, so it needs no
    // login-time load. The localbackend is client-side single-player, so its tax authority is an
    // in-memory Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded
    // mid-session (write-through on change keeps model == DB). See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — unlike every other ILocalStatusLoader (which builds + publishes an L2C
    // status DTO a Store ingests), the tax permille feeds the price MATH (the economy seam), not a
    // Store. "LoadAndPublishAsync" only loads here; there is no client-facing tax status surface.
    // Order is LAST (after the 시세 loader 6) — nothing depends on it during the login sweep; the
    // price reads that use it happen later on a port_status fetch.
    public sealed class LocalTradeTaxLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 7;

        private readonly LocalBackend backend;
        private readonly ILocalTradeTaxDatabase db;
        private readonly LocalTradeTaxModel taxModel;

        public LocalTradeTaxLoader(
            LocalBackend backend, ILocalTradeTaxDatabase db, LocalTradeTaxModel taxModel)
        {
            this.backend = backend;
            this.db = db;
            this.taxModel = taxModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored per-port tax (empty in phase-1's all-untaxed default) and
        // stamp the shared model with the active save id (so the trade freshness guard accepts it). No
        // publish — the tax permille is consumed by the economy seam, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TradeTaxPermilleRow> rows =
                await db.GetActiveSaveTaxRowsAsync();
            taxModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
