#if FS1_INCLUDE_LOCALBACKEND
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps query results onto a plain class with a parameterless ctor
    // and settable properties. The L2C Item DTO uses wrapper structs
    // (ItemId/ItemNo/I64Id) that sqlite-net cannot map directly (no parameterless
    // mapping for readonly structs), so this POCO uses primitive columns only and
    // ItemRowMapper.Map converts to Co.Item via the wrappers' implicit/ctor
    // conversions. Same approach as SaveFileRow/SaveStateRow in LocalSaveBackend.
    //
    // item_id is `long` here: SQLite stores INTEGER as signed 64-bit and sqlite-net
    // binds/reads ulong as long, so the ItemId(ulong) bit pattern round-trips
    // through long. The MAX(item_id)+1 minter keeps ids small/positive in practice.
    // public (not internal) because it crosses public boundaries: ILocalItemDatabase
    // .GetActiveSaveItemRowsAsync returns List<ItemRow> and LocalItemModel.LoadFrom takes
    // IEnumerable<ItemRow>, so the row must be at least as accessible as those members.
    // (Contrast SaveFileRow/SaveStateRow, which are private NESTED rows that never leave
    // their backing class.) Still a plain settable POCO — sqlite-net maps onto it.
    public sealed class ItemRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("item_id")]
        public long ItemId { get; set; }

        [Column("item_no")]
        public int ItemNo { get; set; }

        [Column("amount")]
        public long Amount { get; set; }

        [Column("lv")]
        public int Lv { get; set; }

        // The weighted-average acquisition cost of this stack (smallest currency unit), the
        // localbackend mirror of the server's items.average_cost column. ABSOLUTE per-item value
        // (NOT a delta): the cargo unload grant blends and writes it over the prior cost.
        // DEFAULT 0 ("no recorded cost") for every seeded/normal-grant row — only the cargo
        // load/unload path records a non-zero cost. sqlite-net maps the INTEGER column here.
        [Column("average_cost")]
        public int AverageCost { get; set; }

        [Column("opt")]
        public string Opt { get; set; }
    }

    // Converts a primitive ItemRow into either the L2C Item DTO consumed by ItemStore
    // (Map, all fields plain) or the in-memory authoritative model entry (MapToModel,
    // amount wrapped in SecureLong).
    internal static class ItemRowMapper
    {
        // Restores the wrapper-struct fields from primitives. item_id round-trips
        // ulong↔long via the (ItemId)(ulong) cast (same signedness handling as
        // SaveFileRow's steam_id/owner_id). row.Amount is already long, so I64Id
        // takes it directly with no intermediate cast.
        public static Item Map(ItemRow row)
        {
            return new Item
            {
                Id = (ItemId)(ulong)row.ItemId,
                No = (ItemNo)row.ItemNo,
                Amount = (I64Id)row.Amount,
                Lv = row.Lv,
                Opt = row.Opt,
            };
        }

        // Restores a row into the in-memory authoritative model entry (LocalItemModel).
        // The ONLY difference from Map is the AMOUNT: the model holds it obfuscated, so the
        // plain row.Amount is cast IN through (SecureLong) — this is what guarantees the
        // model's Secure* field is never left `default` (default(SecureLong) deobfuscates to
        // a plaintext 0). Id/No/Lv/Opt stay plain in the model (not cheat-relevant), so they
        // carry over as the primitive row values without the wrapper conversions Map applies.
        // internal (vs Map's public): ItemModelEntry is an internal model-only type, so the
        // factory that produces it stays internal to keep accessibility consistent. Only the
        // same-assembly LocalItemModel.LoadFrom calls it.
        internal static ItemModelEntry MapToModel(ItemRow row)
        {
            return new ItemModelEntry
            {
                Id = row.ItemId,
                No = row.ItemNo,
                Amount = (SecureLong)row.Amount,
                // average_cost is a cheat-relevant economy value (it backs the cargo blend),
                // so it is wrapped IN through (SecureInt) — the same RAM-obfuscation rule the
                // amount follows, guaranteeing the Secure* field is never left `default`
                // (default(SecureInt) deobfuscates to a plaintext 0 a scanner could lock onto).
                AverageCost = (SecureInt)row.AverageCost,
                Lv = row.Lv,
                Opt = row.Opt,
            };
        }
    }
}
#endif
