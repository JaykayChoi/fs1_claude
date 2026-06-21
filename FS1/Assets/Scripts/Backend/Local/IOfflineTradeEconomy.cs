#if FS1_INCLUDE_LOCALBACKEND
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The offline trade economy seam — the byte-identical offline mirror of the go server's
    // genv.TradeStore (genv/trade.go). Trade reads every economy value (price / percent /
    // buyableCount) through THIS interface, so the placeholder values below become a one-line
    // swap when the real systems land — exactly as genv.TradeStore is the server's single seam.
    //
    // WHY AN INJECTED INTERFACE (not a private static on the backend): the future 시세 system is
    // GLOBAL per-port price state + a PER-USER buyableCount allowance — both fundamentally state
    // (the go FUTURE-SHAPE note). When that lands offline it becomes a Secure* economy model the
    // composition root binds in place of the placeholder, with no change to LocalTradeBackend.
    // This is the deliberate future-swap point.
    public interface IOfflineTradeEconomy
    {
        // The current buy price for one unit of the given goods — the offline mirror of
        // TradeStore.GetPrice. Placeholder: the goods' CMS BasePrice; unknown goods → 0 (the
        // caller validates the goods row exists before reaching here).
        int GetPrice(GoodsNo goodsNo);

        // The price-change percent indicator (100 == baseline / no change) — the offline mirror
        // of TradeStore.GetPercent. Placeholder: always 100.
        int GetPercent(GoodsNo goodsNo);

        // How many units of the given goods the user may still buy — the offline mirror of
        // TradeStore.GetBuyableCount. Placeholder: always 100 (the buy gate's buyableCount check
        // is a no-op this pass, matching buy.go's TODO).
        int GetBuyableCount(GoodsNo goodsNo);
    }
}
#endif
