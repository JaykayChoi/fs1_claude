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
    // subscribes to L2C.TradePortStatus on the NetworkEventBus, caches the goods
    // list, raises GoodsChanged, and clears on session expiry. It performs NO
    // validation and holds NO Secure* fields — the offline authority (a future
    // LocalTradeBackend) would publish the same L2C event for this Store to ingest
    // (STEAM_BUILD_MODE hard rule: Stores stay pure caches across modes).
    public sealed class TradeStore : ITradeStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<PortGoods> goods = new();

        public IReadOnlyList<PortGoods> Goods => goods;

        public event Action GoodsChanged;

        public TradeStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<TradePortStatus>(HandlePortStatus);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<TradePortStatus>(HandlePortStatus);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // port_status post-state snapshot: replace the whole list. Defensive copy —
        // do not retain the packet's own List<PortGoods> reference (a future
        // subscriber that also retains the packet could otherwise mutate our cache).
        private void HandlePortStatus(TradePortStatus data)
        {
            goods = data.Goods != null ? new List<PortGoods>(data.Goods) : new List<PortGoods>();
            Debug.Log($"[TradeStore] PortStatus loaded: {goods.Count} goods");
            GoodsChanged?.Invoke();
        }

        public void Clear()
        {
            goods = new List<PortGoods>();
            GoodsChanged?.Invoke();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[TradeStore] Session expired, data cleared");
        }
    }
}
