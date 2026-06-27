#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the per-port commerce (상업 레벨 + exp) authority. Trade itself is a PURE
    // mutation backend with no status event (LocalTradeBackend), but its in-memory Secure* commerce
    // model (LocalTradeCommerceModel) IS persisted state that must load at login — so this thin
    // ILocalStatusLoader reads the redis(key,value) rows for the active save and stamps the shared
    // model, exactly as LocalTradePricePercentLoader / LocalTradeTaxLoader load their shared models.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads
    // commerce from persistent Redis per request and holds NO in-memory commerce model, so it needs no
    // login-time load. The localbackend is client-side single-player, so its commerce authority is an
    // in-memory Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded
    // mid-session. See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — unlike every other ILocalStatusLoader (which builds + publishes an L2C
    // status DTO a Store ingests), commerce feeds the 시세 mean reversion (TradePricePercentMeanReversion.ComputeStability),
    // not a Store. Order is after the 시세 (6) + tax (7) loaders and BEFORE the catch-up loader (9):
    // the wall-clock catch-up reads BOTH the 시세 and the commerce models, so commerce must be loaded
    // first. Nothing depends on it during the login sweep otherwise.
    public sealed class LocalTradeCommerceLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 8;

        private readonly LocalBackend backend;
        private readonly ILocalTradeCommerceDatabase db;
        private readonly LocalTradeCommerceModel commerceModel;

        public LocalTradeCommerceLoader(
            LocalBackend backend, ILocalTradeCommerceDatabase db, LocalTradeCommerceModel commerceModel)
        {
            this.backend = backend;
            this.db = db;
            this.commerceModel = commerceModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored commerce (empty in phase-2's all-default level=1/exp=0 state)
        // and stamp the shared model with the active save id (so the catch-up's freshness check accepts
        // it). No publish — commerce feeds the mean reversion, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TradeCommerceRow> rows =
                await db.GetActiveSaveCommerceRowsAsync();
            commerceModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
