using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    // Pure server-state cache for trade (교역소) 시세, mirroring ItemStore: it
    // subscribes to the trade L2C responses on the NetworkEventBus, caches the goods
    // list PER PORT, raises GoodsChanged, and clears on session expiry. It performs NO
    // validation and holds NO Secure* fields — the localbackend authority (a future
    // LocalTradeBackend) would publish the same L2C events for this Store to ingest
    // (STEAM_BUILD_MODE hard rule: Stores stay pure caches across modes).
    //
    // Per-port keying: TradePortStatus, TradeBuy, and TradeSell each carry their own
    // port_no + goods, so the cache is a Dictionary keyed by port. The single mutating
    // path (Ingest) overwrites dict[res.PortNo] from any of the three, so a buy/sell at
    // one port never clobbers another port's cached 시세. NetworkEventBus is
    // multi-subscriber: FleetStore/ItemStore independently consume the fleet/item slices
    // of the SAME responses — TradeStore only owns the Goods slice.
    public sealed class TradeStore : ITradeStore, IDisposable
    {
        private static readonly IReadOnlyList<PortGoods> Empty = new List<PortGoods>();

        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private readonly Dictionary<int, List<PortGoods>> goodsByPort = new();

        // The per-port 총독 trade tax (천분율) cached from each L2C trade response's TaxPermille,
        // keyed by port_no. A port absent here is untaxed (GetTaxPermilleForPort returns 0). The
        // buy/sell popups read this to compute the TAX-INCLUDED request total (the server sends only
        // the raw tax now — the client applies it). Overwritten alongside the goods slice in Ingest.
        private readonly Dictionary<int, int> taxPermilleByPort = new();

        // The last port whose goods were written, so the backward-compatible Goods
        // accessor returns "the current popup's port" without the caller knowing which.
        private int currentPortNo;

        public IReadOnlyList<PortGoods> Goods => GoodsForPort(currentPortNo);

        public event Action GoodsChanged;

        public TradeStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<TradePortStatus>(HandlePortStatus);
            eventBus.Subscribe<TradeBuy>(HandleTradeBuy);
            eventBus.Subscribe<TradeSell>(HandleTradeSell);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<TradePortStatus>(HandlePortStatus);
            eventBus.Unsubscribe<TradeBuy>(HandleTradeBuy);
            eventBus.Unsubscribe<TradeSell>(HandleTradeSell);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        public IReadOnlyList<PortGoods> GoodsForPort(int portNo)
        {
            return goodsByPort.TryGetValue(portNo, out List<PortGoods> list) ? list : Empty;
        }

        public int GetTaxPermilleForPort(int portNo)
        {
            return taxPermilleByPort.TryGetValue(portNo, out int permille) ? permille : 0;
        }

        // The three trade responses overwrite the SAME per-port slice. port_status is a
        // pure read; buy/sell carry the recomputed goods alongside their fleet/item
        // diffs (those slices are consumed by FleetStore/ItemStore independently). Each
        // also carries the per-port TaxPermille (the raw 총독 tariff — the client computes
        // prices from it now), cached alongside the goods.
        private void HandlePortStatus(TradePortStatus data) =>
            Ingest(data.PortNo, data.Goods, data.TaxPermille, "PortStatus");

        private void HandleTradeBuy(TradeBuy data) =>
            Ingest(data.PortNo, data.Goods, data.TaxPermille, "Buy");

        private void HandleTradeSell(TradeSell data) =>
            Ingest(data.PortNo, data.Goods, data.TaxPermille, "Sell");

        // Replace the port's goods list with a defensive copy — do not retain the
        // packet's own List<PortGoods> reference (a later subscriber that also holds the
        // packet could otherwise mutate our cache) — and cache the port's TaxPermille.
        // Sets currentPortNo so Goods tracks the most recent port.
        private void Ingest(int portNo, List<PortGoods> goods, int taxPermille, string source)
        {
            goodsByPort[portNo] = goods != null ? new List<PortGoods>(goods) : new List<PortGoods>();
            taxPermilleByPort[portNo] = taxPermille;
            currentPortNo = portNo;
            Debug.Log($"[TradeStore] {source} loaded for port {portNo}: {goodsByPort[portNo].Count} goods, tax {taxPermille}");
            GoodsChanged?.Invoke();
        }

        public void Clear()
        {
            goodsByPort.Clear();
            taxPermilleByPort.Clear();
            currentPortNo = 0;
            GoodsChanged?.Invoke();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[TradeStore] Session expired, data cleared");
        }
    }
}
