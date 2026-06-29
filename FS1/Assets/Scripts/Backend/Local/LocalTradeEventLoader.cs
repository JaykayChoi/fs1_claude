#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Game-load population for the per-(port, goods) 교역 이벤트(phase 5) authority. Trade itself is a
    // PURE mutation backend with no status event (LocalTradeBackend), but its in-memory Secure* event
    // model (LocalTradeEventModel) IS persisted state that must load at login — so this thin
    // ILocalStatusLoader reads the redis(key,value) rows for the active save and stamps the shared
    // model, exactly as LocalTradePricePercentLoader / LocalTradeCommerceLoader load their shared models.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin handler — the go server reads events
    // from persistent Redis per request and holds NO in-memory event model, so it needs no login-time
    // load. The localbackend is client-side single-player, so its event authority is an in-memory
    // Secure* model loaded once at game-load (cheat-defense Layer 2) and never reloaded mid-session. See
    // STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — unlike every other ILocalStatusLoader (which builds + publishes an L2C
    // status DTO a Store ingests), the event feeds the 시세 mean-reversion override + the impact mod +
    // the per-goods wire indicator, not a Store directly. Order shares the commerce slot (8): both must
    // run BEFORE the catch-up loader (9) — the catch-up's RunTradeEventPass MUTATES + PERSISTS this
    // model, so the model must be loaded + stamped for the active save first (the ILocalStatusLoader
    // orchestrator OrderBy is STABLE, so a tie with commerce 8 is safe and both precede 9). The event
    // pass needs no other model, so its slot among the trade loaders is otherwise free.
    public sealed class LocalTradeEventLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 8;

        private readonly LocalBackend backend;
        private readonly ILocalTradeEventDatabase db;
        private readonly LocalTradeEventModel eventModel;

        public LocalTradeEventLoader(
            LocalBackend backend, ILocalTradeEventDatabase db, LocalTradeEventModel eventModel)
        {
            this.backend = backend;
            this.db = db;
            this.eventModel = eventModel;
        }

        public int Order => LoadOrder;

        // Read the active save's stored events (empty in the all-None default state) and stamp the
        // shared model with the active save id (so the catch-up + trade freshness checks accept it). No
        // publish — the event feeds the price math / wire indicator, not a Store.
        public async UniTask LoadAndPublishAsync()
        {
            System.Collections.Generic.List<TradeEventRow> rows =
                await db.GetActiveSaveTradeEventRowsAsync();
            eventModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
        }
    }
}
#endif
