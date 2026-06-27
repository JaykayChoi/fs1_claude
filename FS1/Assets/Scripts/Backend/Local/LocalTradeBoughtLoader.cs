#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the per-(port, user) trade buyableCount (구매 가능 수량 / 재입고) authority.
    // Trade itself is a PURE mutation backend with no status event (LocalTradeBackend), but its
    // in-memory Secure* bought model (LocalTradeBoughtModel) IS persisted state that must load at login —
    // so this thin ILocalStatusLoader reads the redis(key,value) rows for the active save and stamps the
    // shared model, exactly as LocalTradeCommerceLoader / LocalTradePricePercentLoader load their shared
    // models.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads the
    // bought tally from persistent Redis per request and holds NO in-memory model, so it needs no
    // login-time load. The localbackend is client-side single-player, so its bought authority is an
    // in-memory Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded
    // mid-session. See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — the bought tally feeds the buy gate + port_status BuyableCount field
    // (LocalBackendTradeEconomy.GetBuyableCount), not a Store. Order is 10 — AFTER the 시세 (6) / tax (7)
    // / commerce (8) / catch-up (9) loaders. The bought model has no catch-up dependency (its window
    // advances lazily on read/write against wall-clock nowSec), so it only needs to load after the
    // economy's other inputs; nothing depends on it during the login sweep otherwise.
    public sealed class LocalTradeBoughtLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 10;

        private readonly LocalBackend backend;
        private readonly ILocalTradeBoughtDatabase db;
        private readonly LocalTradeBoughtModel boughtModel;

        public LocalTradeBoughtLoader(
            LocalBackend backend, ILocalTradeBoughtDatabase db, LocalTradeBoughtModel boughtModel)
        {
            this.backend = backend;
            this.db = db;
            this.boughtModel = boughtModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored bought state (empty until the first buy) and stamp the shared
        // model with the active save id (so the trade freshness guard accepts it). No publish — the
        // bought tally feeds the buy gate / BuyableCount, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TradeBoughtRow> rows =
                await db.GetActiveSaveBoughtRowsAsync();
            boughtModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
