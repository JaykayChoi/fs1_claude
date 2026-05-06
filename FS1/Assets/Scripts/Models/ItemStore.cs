using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class ItemStore : IItemStore
    {
        private List<Item> items = new();
        private List<ItemNo> dpTransformedItems = new();

        public IReadOnlyList<Item> Items => items;
        public IReadOnlyList<ItemNo> DpTransformedItems => dpTransformedItems;

        public ItemStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<ItemStatus>(HandleItemStatus);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
        }

        public bool HasEnoughMaterials(CmsFacilityRow facility)
        {
            if (facility.MaterialItemNosRows == null || facility.MaterialItemNosRows.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < facility.MaterialItemNosRows.Count; i++)
            {
                int materialNo = facility.MaterialItemNosRows[i].No;
                int required = i < facility.MaterialItemAmounts.Count ? facility.MaterialItemAmounts[i] : 0;
                long playerHas = 0;
                foreach (Item item in items)
                {
                    if ((int)item.No == materialNo)
                    {
                        playerHas += (long)item.Amount;
                    }
                }
                if (playerHas < required)
                {
                    return false;
                }
            }
            return true;
        }

        private void HandleItemStatus(ItemStatus data)
        {
            items = data.Items ?? new List<Item>();
            dpTransformedItems = data.DpTransformedItems ?? new List<ItemNo>();
            Debug.Log($"[ItemStore] Items loaded: {items.Count}");
        }

        public void Clear()
        {
            items = new List<Item>();
            dpTransformedItems = new List<ItemNo>();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[ItemStore] Session expired, data cleared");
        }
    }
}
