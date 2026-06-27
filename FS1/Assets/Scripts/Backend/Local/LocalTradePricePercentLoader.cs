#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the trade 시세 (market-price percent) authority. Trade itself is a
    // PURE mutation backend with no status event (LocalTradeBackend), but its in-memory Secure*
    // 시세 model (LocalTradePricePercentModel) IS persisted state that must load at login — so this thin
    // ILocalStatusLoader reads the redis(key,value) rows for the active save and stamps the shared
    // model, exactly as LocalItemBackend loads the shared LocalItemModel.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads the
    // 시세 percent from persistent Redis per request and holds NO in-memory 시세 model, so it needs
    // no login-time load. The localbackend is client-side single-player, so its 시세 authority is an
    // in-memory Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded
    // mid-session (write-through on change keeps model == DB). See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — unlike every other ILocalStatusLoader (which builds + publishes an L2C
    // status DTO a Store ingests), the 시세 percent feeds the price MATH (the economy seam), not a
    // Store. "LoadAndPublishAsync" only loads here; there is no client-facing 시세 status surface
    // (the 시세 chart is permanently out of scope). Order is LAST (after Track 5) — nothing depends
    // on it during the login sweep; the price reads that use it happen later on a port_status fetch.
    public sealed class LocalTradePricePercentLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 6;

        private readonly LocalBackend backend;
        private readonly ILocalTradePricePercentDatabase db;
        private readonly LocalTradePricePercentModel pricePercentModel;

        public LocalTradePricePercentLoader(
            LocalBackend backend, ILocalTradePricePercentDatabase db, LocalTradePricePercentModel pricePercentModel)
        {
            this.backend = backend;
            this.db = db;
            this.pricePercentModel = pricePercentModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored 시세 percents (empty in phase-1's all-100 default) and stamp
        // the shared model with the active save id (so the trade freshness guard accepts it). No
        // publish — the 시세 percent is consumed by the economy seam, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TradePricePercentRow> rows =
                await db.GetActiveSaveTradePricePercentRowsAsync();
            pricePercentModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
