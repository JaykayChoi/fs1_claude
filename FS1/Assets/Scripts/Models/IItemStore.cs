using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    public interface IItemStore
    {
        IReadOnlyList<Item> Items { get; }
        IReadOnlyList<ItemNo> DpTransformedItems { get; }
        // Fired once per mutation batch (ItemStatus replace, ItemStatus per-Id
        // upsert, or ItemDiff delta apply). VMs subscribe here instead of
        // listening on individual packet types.
        event Action ItemsChanged;
        bool HasEnoughMaterials(CmsFacilityRow facility);
        // Aggregate amount of all entries with the given ItemNo (Stack items
        // typically have a single entry; Unique items may have several).
        long GetItemAmount(ItemNo no);
        // Display-only sum of every entry whose CMS ItemType == Goods. Mirrors
        // the server's storage "used capacity" (Goods amounts only; Money/Exp
        // excluded). Read by the TopBar storage cell; never used for validation.
        long GoodsAmountSum { get; }
        void Clear();
    }
}
