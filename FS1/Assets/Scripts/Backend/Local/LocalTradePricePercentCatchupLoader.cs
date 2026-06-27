#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // Login-time driver for the 시세 wall-clock catch-up. It runs LAST in the login sweep (after the
    // 시세 (6), tax (7), and commerce (8) loaders have populated their shared models) so the catch-up
    // can advance the mean reversion over the real time elapsed since the player last played, against a
    // fully-loaded 시세 + commerce model. The SAME LocalTradePricePercentCatchup is ALSO invoked lazily before
    // each trade/port_status/buy/sell (LocalTradeBackend), so this loader is just the login entry point.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): there is no go twin — the go server advances 시세 from a
    // realmd hourly cron, with no login-time catch-up. The localbackend has no cron, so it catches up on
    // wall-clock elapsed at login (and lazily). See LocalTradePricePercentCatchup + STEAM_BUILD_MODE.md § Trade 시세.
    //
    // It publishes NOTHING — like the other trade loaders, the 시세 percent feeds the price math, not a
    // Store. "LoadAndPublishAsync" only runs the catch-up here.
    public sealed class LocalTradePricePercentCatchupLoader : ILocalStatusLoader
    {
        private const int LoadOrder = 9;

        private readonly LocalTradePricePercentCatchup catchup;

        public LocalTradePricePercentCatchupLoader(LocalTradePricePercentCatchup catchup)
        {
            this.catchup = catchup;
        }

        public int Order => LoadOrder;

        // Advance the 시세 mean reversion over the wall-clock time elapsed since the last advance. Idempotent and
        // freshness-guarded inside the engine (a brand-new save just anchors the stamp; a stale model is
        // a no-op).
        public async UniTask LoadAndPublishAsync()
        {
            await catchup.RunCatchupAsync();
        }
    }
}
#endif
