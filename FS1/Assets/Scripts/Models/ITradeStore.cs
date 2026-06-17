using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    // Read-only slice of the trade (교역소) 시세 cache exposed to ViewModels. Holds
    // the goods list from the LAST L2C.TradePortStatus the client received — there is
    // no per-port keying because both trade popups fetch port_status on open and read
    // the result back immediately (one in-flight port at a time). Consumers re-read
    // Goods after GoodsChanged fires.
    public interface ITradeStore
    {
        // One PortGoods per tradable goods sold at the most recently fetched port
        // (price / percent / buyable_count). Empty before any fetch or after Clear().
        IReadOnlyList<PortGoods> Goods { get; }

        // Raised after Goods is replaced by a fresh L2C.TradePortStatus (and on Clear()).
        event Action GoodsChanged;
    }
}
