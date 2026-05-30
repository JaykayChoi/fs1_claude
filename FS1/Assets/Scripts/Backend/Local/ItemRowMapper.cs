#if FS1_INCLUDE_LOCALBACKEND
using FS1.Cms;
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
    internal sealed class ItemRow
    {
        [Column("save_id")]
        public string SaveId { get; set; }

        [Column("item_id")]
        public long ItemId { get; set; }

        [Column("item_no")]
        public int ItemNo { get; set; }

        [Column("amount")]
        public long Amount { get; set; }

        [Column("lv")]
        public int Lv { get; set; }

        [Column("opt")]
        public string Opt { get; set; }

        [Column("save_version")]
        public int SaveVersion { get; set; }
    }

    // Converts a primitive ItemRow into the L2C Item DTO consumed by ItemStore.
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
    }
}
#endif
