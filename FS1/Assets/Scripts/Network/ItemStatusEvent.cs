using System;
using System.Collections.Generic;

namespace FS1.Network
{
    // Internal client event. Not a generated network packet.
    // Mirrors ItemDiffEvent but for the embedded `ItemStatus` field that some
    // L2C responses carry (e.g. cheat endpoints, mail claim, item options).
    //
    // Semantics: post-state. Each entry is the authoritative current state of
    // the affected item. Consumer should Upsert by Id, NOT replace the whole
    // list — the payload only contains items that changed, untouched items
    // must be preserved. Mirrors the server's witem.DiffToProtoStatus output.
    //
    // The standalone L2C.ItemStatus packet (initial inventory dump) is a full
    // replace and uses a different field name (`Items`); it is handled
    // separately by ItemStore.HandleItemStatus and does NOT route through
    // this event.
    //
    // Subscribers MUST treat Items as read-only. The list is wrapped read-only
    // on construction, but Item is a class so individual entries are still
    // reference-mutable — Stores that adopt entries into long-lived caches
    // must defensive-copy at the Item level (see ItemStore.UpsertItems).
    public sealed class ItemStatusEvent
    {
        private static readonly IReadOnlyList<Item> EmptyItems = Array.Empty<Item>();

        public IReadOnlyList<Item> Items { get; }

        public ItemStatusEvent(IReadOnlyList<Item> items)
        {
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
