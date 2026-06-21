#if FS1_INCLUDE_LOCALBACKEND
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The placeholder IOfflineTradeEconomy impl — byte-identical to the go server's
    // genv.TradeStore (genv/trade.go), stateless this pass. Every accessor returns a CMS-derived
    // or literal placeholder; it holds no per-user or per-port state. Injects ICmsProvider only
    // for BasePrice (GetPrice). This is the future-swap point: a real Secure* 시세 economy model
    // replaces this binding in the composition root with no change to LocalTradeBackend.
    public sealed class OfflineTradeEconomy : IOfflineTradeEconomy
    {
        private readonly ICmsProvider cms;

        public OfflineTradeEconomy(ICmsProvider cms)
        {
            this.cms = cms;
        }

        // Placeholder: the goods' CMS BasePrice (TradeStore.GetPrice). Unknown goods → 0 — the
        // caller validates the goods row exists before reaching here, so a 0 means a missing row.
        public int GetPrice(GoodsNo goodsNo)
        {
            CmsGoodsRow row = cms.GetGoods(goodsNo);
            if (row == null)
            {
                return 0;
            }
            return row.BasePrice;
        }

        // Placeholder: always 100 (TradeStore.GetPercent — 100 == baseline, no change).
        public int GetPercent(GoodsNo goodsNo)
        {
            return 100;
        }

        // Placeholder: always 100 (TradeStore.GetBuyableCount — independent of user this pass).
        public int GetBuyableCount(GoodsNo goodsNo)
        {
            return 100;
        }
    }
}
#endif
