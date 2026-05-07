using System;
using System.Collections.Generic;

namespace FS1.Network
{
    // Internal client event. Not a generated network packet.
    // ClientNetwork publishes this whenever an L2C response carries an ItemDiff
    // payload, regardless of the originating endpoint. Stores subscribe via
    // clientNetwork.On<ItemDiffEvent> instead of subscribing to every packet
    // type that happens to carry items.
    //
    // Semantics: delta. Positive Amount = gained, negative = consumed.
    // Mirrors the server's witem.ItemDiffToProtoItems output (see
    // go/lobbyd/world/witem/item.go DiffToProtoDiffWithoutState).
    // For post-state semantics the server sends the ItemStatus field instead.
    //
    // Subscribers MUST treat Items as read-only. The list itself is wrapped
    // read-only on construction, but Item is a class so individual entries
    // are still reference-mutable. Stores that adopt entries into long-lived
    // caches must defensive-copy at the Item level (see ItemStore.ApplyItemDiff).
    public sealed class ItemDiffEvent
    {
        private static readonly IReadOnlyList<Item> EmptyItems = Array.Empty<Item>();

        public IReadOnlyList<Item> Items { get; }

        public ItemDiffEvent(IReadOnlyList<Item> items)
        {
            // List-level defensive copy: prevents a subscriber from mutating
            // the source packet's collection while another subscriber iterates.
            // Item-level immutability is enforced at the consuming Store.
            if (items == null || items.Count == 0)
            {
                Items = EmptyItems;
                return;
            }
            var copy = new List<Item>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                copy.Add(items[i]);
            }
            Items = copy.AsReadOnly();
        }
    }
}
