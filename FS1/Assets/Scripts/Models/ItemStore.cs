using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class ItemStore : IItemStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        private readonly ICmsProvider cms;

        private List<Item> items = new();
        private List<ItemNo> dpTransformedItems = new();

        public IReadOnlyList<Item> Items => items;
        public IReadOnlyList<ItemNo> DpTransformedItems => dpTransformedItems;

        // Display-only sum of every cached entry whose CMS ItemType == Goods.
        // The server's storage "used capacity" counts Goods amounts only;
        // Money/Exp/Facility entries are excluded by the type filter. A null
        // CMS row (item missing from CMS) is skipped defensively. This is a
        // read cache helper for the TopBar — never a validation source.
        public long GoodsAmountSum
        {
            get
            {
                long total = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    CmsItemRow row = cms?.GetItem(items[i].No);
                    if (row != null && row.ItemType == EItemType.Goods)
                    {
                        total += (long)items[i].Amount;
                    }
                }
                return total;
            }
        }

        public event Action ItemsChanged;

        public ItemStore(NetworkEventBus eventBus, ILobbyClient lobby, ICmsProvider cms)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.cms = cms;
            eventBus.Subscribe<ItemStatus>(HandleItemStatus);
            eventBus.Subscribe<ItemDiffEvent>(HandleItemDiff);
            eventBus.Subscribe<ItemStatusEvent>(HandleItemStatusEvent);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<ItemStatus>(HandleItemStatus);
            eventBus.Unsubscribe<ItemDiffEvent>(HandleItemDiff);
            eventBus.Unsubscribe<ItemStatusEvent>(HandleItemStatusEvent);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        public long GetItemAmount(ItemNo no)
        {
            long total = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].No.Equals(no))
                {
                    total += (long)items[i].Amount;
                }
            }
            return total;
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

        // Production-recipe variant of the facility-material check above: same
        // per-material "held >= required" rule, but against a CMS Production
        // row's MaterialItemNos/MaterialItemAmounts. Uses the raw int lists
        // (not the FK rows) so a material missing from the Item table counts as
        // not held instead of being silently skipped. Index-guards the amounts
        // list like the facility variant — a malformed row (fewer amounts than
        // nos) treats the missing amount as 0 rather than throwing.
        public bool HasEnoughMaterials(CmsProductionRow production)
        {
            if (production?.MaterialItemNos == null || production.MaterialItemNos.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < production.MaterialItemNos.Count; i++)
            {
                int required = i < production.MaterialItemAmounts.Count
                    ? production.MaterialItemAmounts[i]
                    : 0;
                if (GetItemAmount(new ItemNo(production.MaterialItemNos[i])) < required)
                {
                    return false;
                }
            }
            return true;
        }

        // ItemStatus: post-state snapshot. Replace the whole list (Upsert-all).
        // Mirrors witem.DiffToProtoStatus on the server.
        // List-level defensive copy: do not retain the packet's own List<Item>
        // reference, otherwise any future subscriber that also retains the
        // packet could observe / mutate ItemStore's working set.
        private void HandleItemStatus(ItemStatus data)
        {
            items = data.Items != null ? new List<Item>(data.Items) : new List<Item>();
            dpTransformedItems = data.DpTransformedItems != null
                ? new List<ItemNo>(data.DpTransformedItems)
                : new List<ItemNo>();
            Debug.Log($"[ItemStore] Items loaded: {items.Count}");
            ItemsChanged?.Invoke();
        }

        // ItemDiff: delta. Mirrors the old project's UItemStore::ModifyItemMap
        // (reference/old_japchae_client/Store/ItemStore.cpp).
        // Lookup by Id; new entries are added on first sighting; existing entries
        // accumulate; entries hitting <= 0 are removed (covers Unique remove via
        // Amount=-1, Stack full-consume, and any future case where the running
        // total reaches zero).
        private void HandleItemDiff(ItemDiffEvent e)
        {
            if (e?.Items == null || e.Items.Count == 0)
            {
                return;
            }
            ApplyItemDiff(e.Items);
            Debug.Log($"[ItemStore] ItemDiff applied: {e.Items.Count} entries (count={items.Count})");
            ItemsChanged?.Invoke();
        }

        private void ApplyItemDiff(IReadOnlyList<Item> diffs)
        {
            for (int i = 0; i < diffs.Count; i++)
            {
                Item d = diffs[i];
                int idx = items.FindIndex(x => x.Id.Equals(d.Id));
                if (idx < 0)
                {
                    if ((long)d.Amount > 0)
                    {
                        // Item-level defensive copy: do not adopt the packet's
                        // own Item reference into our long-lived cache. Any
                        // future subscriber that retains the same diff entry
                        // would otherwise share mutation with this Store.
                        items.Add(CloneItem(d));
                    }
                    continue;
                }

                Item existing = items[idx];
                long newAmount = (long)existing.Amount + (long)d.Amount;
                if (newAmount < 0)
                {
                    // Server contract should never let us underflow; loud log
                    // catches a server-side accounting bug rather than silently
                    // flooring at zero.
                    Debug.LogError($"[ItemStore] ItemDiff underflow id={d.Id} had={(long)existing.Amount} diff={(long)d.Amount}");
                }
                if (newAmount <= 0)
                {
                    items.RemoveAt(idx);
                }
                else
                {
                    // Unconditional Lv/Opt overwrite. Server's diff carries the
                    // post-state Lv/Opt for the affected entry (see Go
                    // DiffToProtoDiffWithoutState: DecStack uses
                    // appliedGroup.ToStackItem().Lv; IncUnique sets entry.OptStr).
                    // Guarding "only update if non-default" would silently drop
                    // legitimate clears from the server.
                    existing.Amount = newAmount;
                    existing.Lv = d.Lv;
                    existing.Opt = d.Opt;
                }
            }
        }

        // ItemStatus embedded field: post-state per-Id Upsert. Mirrors the
        // old project's UItemStore::SetItemMap. Untouched items in the cache
        // must be PRESERVED — only entries listed in the payload are replaced.
        // The standalone L2C.ItemStatus packet (full inventory dump) uses
        // HandleItemStatus instead and wipes the whole list.
        private void HandleItemStatusEvent(ItemStatusEvent e)
        {
            if (e?.Items == null || e.Items.Count == 0)
            {
                return;
            }
            UpsertItems(e.Items);
            Debug.Log($"[ItemStore] ItemStatus upserted: {e.Items.Count} entries (count={items.Count})");
            ItemsChanged?.Invoke();
        }

        private void UpsertItems(IReadOnlyList<Item> updates)
        {
            for (int i = 0; i < updates.Count; i++)
            {
                Item u = updates[i];
                int idx = items.FindIndex(x => x.Id.Equals(u.Id));
                if (idx < 0)
                {
                    if ((long)u.Amount > 0)
                    {
                        // Defensive copy: do not adopt the packet's Item
                        // reference into our long-lived cache.
                        items.Add(CloneItem(u));
                    }
                    continue;
                }

                if ((long)u.Amount <= 0)
                {
                    // Server post-state of zero == entry should not exist.
                    items.RemoveAt(idx);
                    continue;
                }

                // Full overwrite (post-state semantics). Mutating in place is
                // safe because items[idx] is already our copy.
                Item existing = items[idx];
                existing.Amount = u.Amount;
                existing.Lv = u.Lv;
                existing.Opt = u.Opt;
            }
        }

        private static Item CloneItem(Item src)
        {
            return new Item
            {
                Id = src.Id,
                No = src.No,
                Amount = src.Amount,
                Lv = src.Lv,
                Opt = src.Opt,
            };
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
