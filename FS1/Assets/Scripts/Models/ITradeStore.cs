using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    // Read-only slice of the trade (교역소) 시세 cache exposed to ViewModels. The cache
    // is keyed PER PORT: every relevant L2C response (TradePortStatus / TradeBuy /
    // TradeSell) now carries its own port_no, so the client overwrites that port's
    // goods list directly off the response rather than assuming a single in-flight
    // port. Consumers re-read after GoodsChanged fires.
    public interface ITradeStore
    {
        // One PortGoods per tradable goods sold at the MOST RECENTLY updated port
        // (price / percent / buyable_count) — a backward-compatible current-port
        // accessor for consumers that only ever look at the open popup's port. Empty
        // before any fetch or after Clear(). Prefer GoodsForPort when the port is known.
        IReadOnlyList<PortGoods> Goods { get; }

        // The goods list cached for a specific port, or an empty list if that port has
        // not been fetched/traded this session. Deterministic per-port lookup used by
        // the sell UI to intersect the port's tradable goods with fleet cargo.
        IReadOnlyList<PortGoods> GoodsForPort(int portNo);

        // The per-port 총독 trade tax (천분율; 100 == 10%; 0 == untaxed), cached from every
        // L2C trade response's TaxPermille. Default 0 for a port not fetched/traded this
        // session (untaxed). The buy/sell popups feed it into TradePriceCalculator.BuyTotal/
        // SellTotal so the TAX-INCLUDED request total matches the server's GetBuyTotal/GetSellTotal.
        int GetTaxPermilleForPort(int portNo);

        // Raised after any port's goods list is replaced by a fresh L2C response
        // (TradePortStatus / TradeBuy / TradeSell) and on Clear().
        event Action GoodsChanged;
    }
}
