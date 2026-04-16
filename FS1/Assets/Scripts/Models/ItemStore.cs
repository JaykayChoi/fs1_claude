using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class ItemStore
    {
        public List<Item> Items { get; private set; } = new();
        public List<ItemNo> DpTransformedItems { get; private set; } = new();

        public ItemStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<ItemStatus>(HandleItemStatus);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
        }

        private void HandleItemStatus(ItemStatus data)
        {
            Items = data.Items ?? new List<Item>();
            DpTransformedItems = data.DpTransformedItems ?? new List<ItemNo>();
            Debug.Log($"[ItemStore] Items loaded: {Items.Count}");
        }

        private void HandleSessionExpired()
        {
            Items = new List<Item>();
            DpTransformedItems = new List<ItemNo>();
            Debug.Log("[ItemStore] Session expired, data cleared");
        }
    }
}
