#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Item domain's in-memory authoritative model — the offline mirror of lobbyd's
    // `genv` item store (LOCALBACKEND.md §3/§4, STEAM_BUILD_MODE.md § Cheat-Defense Layer 2).
    //
    // Role and boundary (the pattern the other 4 offline domains copy):
    //   - This model is the runtime SOURCE OF TRUTH for the player's items offline, loaded
    //     from the encrypted DB at login. It lives in the player's RAM, so its only
    //     cheat-relevant numeric field — the item AMOUNT — is wrapped in SecureLong so a
    //     memory scanner cannot find/edit a plaintext quantity (the other fields are plain:
    //     id/no/lv/opt are not economy values a casual cheat targets).
    //   - It HOLDS Secure*, but EMITS PLAIN: ToStatusDtos deobfuscates into the standard
    //     L2C ItemStatus DTO the Store already ingests. The published event is identical to
    //     a server response, so the client Store is UNCHANGED across Dev/Release/Steam and
    //     NEVER carries Secure* (the hard rule — Secure* is backend-only, never on a Store).
    //
    // Item is LOAD-ONLY today (no IItemBackend; quantity changes happen inside the
    // Facility/Mail mutation backends in a later phase). The model still earns its place
    // now: it establishes the genv-parity pattern and gives those future mutations an
    // obfuscated items model to validate spends against (cheat-relevant invariants live in
    // the backend, against this model — never against the display-cache Store).
    public sealed class LocalItemModel
    {
        // The authoritative item entries. Mutated only through LoadFrom (full replace), so
        // callers never see a partially-rebuilt list.
        private readonly List<ItemModelEntry> entries = new List<ItemModelEntry>();

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (G1: full
        // replace is the only freshness guarantee). Every entry is built via
        // ItemRowMapper.MapToModel, which sets Amount through a (SecureLong)-cast from the
        // plain row value — so no Secure* field is ever left `default` (default(SecureLong)
        // deobfuscates to a plaintext 0 a scanner could lock onto).
        public void LoadFrom(IEnumerable<ItemRow> rows)
        {
            entries.Clear();
            foreach (ItemRow row in rows)
            {
                entries.Add(ItemRowMapper.MapToModel(row));
            }
        }

        // Builds the PLAIN L2C ItemStatus item list from the model for publishing. Delegates
        // each entry to ToDto so the Secure*->plain unwrap lives in ONE place (the same
        // single-source-of-truth split LocalFacilityModel uses). No LoadedForSaveId stamp here —
        // Item is load-only; the saveId-freshness guard is a mutation concern owned by the
        // mutation domains (Facility.Buy validates against the facility model's stamp).
        public List<Item> ToStatusDtos()
        {
            var items = new List<Item>(entries.Count);
            foreach (ItemModelEntry entry in entries)
            {
                items.Add(ToDto(entry));
            }
            return items;
        }

        // Reports whether the stack item with the given item_no holds AT LEAST `amount`. The
        // cross-domain spend guard (Facility.Buy validates material sufficiency against THIS
        // model — the cheat-defense check, never the display-cache ItemStore): finds the entry
        // by item_no and compares the deobfuscated SecureLong amount. Materials are stack
        // items (one folded row per item_no — see SeedDefaultItems), so a by-item_no lookup is
        // the correct identity here. Returns false when no entry exists (you can't spend what
        // you don't have), so a caller rejects insufficient without a NullReferenceException.
        // The (long) cast is the single implicit deobfuscation hop on the Secure* amount, so
        // the comparison runs on the plaintext value a scanner cannot locate in RAM.
        internal bool HasStack(int itemNo, long amount)
        {
            foreach (ItemModelEntry entry in entries)
            {
                if (entry.No == itemNo)
                {
                    return (long)entry.Amount >= amount;
                }
            }
            return false;
        }

        // Deducts `amount` from the stack item with the given item_no — the post-commit half
        // of a cross-domain spend (Facility.Buy mutates this model AFTER its tx commits, the
        // mutate-after-commit rule). Assumes HasStack already validated sufficiency for this
        // item_no (the caller checks every material before the first await), so this is a pure
        // apply with no re-validation. The new amount is re-wrapped through (SecureLong) so the
        // Secure* field is never left `default` (default(SecureLong) deobfuscates to a
        // plaintext 0 a scanner could lock onto) — mirroring ApplyMove/AddBought in the
        // facility model. Returns the affected entry so the caller can build a negative-delta
        // Item DTO (for ItemDiffEvent) using the entry's item_id, Lv, and Opt — those
        // identity/display fields are needed by ItemStore.HandleItemDiff to match the cache
        // entry (by Id) and apply the post-state Lv/Opt. A missing entry is a caller-contract
        // violation (HasStack would have rejected); returns null in that case rather than throw.
        internal ItemModelEntry SpendStack(int itemNo, long amount)
        {
            foreach (ItemModelEntry entry in entries)
            {
                if (entry.No == itemNo)
                {
                    entry.Amount = (SecureLong)((long)entry.Amount - amount);
                    return entry;
                }
            }
            return null;
        }

        // Builds the PLAIN L2C Item DTO for ONE entry — the single Secure*->plain unwrap used by
        // ToStatusDtos (the full status load). Amount is deobfuscated via the explicit double
        // cast (I64Id)(long): SecureLong -> long is the only implicit hop C# allows and the DTO
        // field is the wrapper I64Id, and C# will not chain two user-defined implicit
        // conversions (SecureLong -> long -> I64Id). Id/No reuse ItemRowMapper.Map's wrapper
        // casts; Lv/Opt are plain. internal (not public): ItemModelEntry is an internal
        // model-only type, so the factory that consumes it stays internal.
        internal Item ToDto(ItemModelEntry entry)
        {
            return new Item
            {
                Id = (ItemId)(ulong)entry.Id,
                No = (ItemNo)entry.No,
                Amount = (I64Id)(long)entry.Amount,
                Lv = entry.Lv,
                Opt = entry.Opt,
            };
        }
    }

    // One item in the authoritative model. Settable plain class (not a readonly record) so
    // ItemRowMapper.MapToModel can build it field-by-field, mirroring the ItemRow POCO style.
    // `internal` (not private) because ItemRowMapper lives in a sibling file and constructs
    // it; it is not part of the public model surface.
    //
    // Only Amount is Secure*-wrapped — it is the economy quantity a RAM scanner targets. Id
    // (item_id) and No (item_no) are plain longs/ints: identity/type, not cheat-relevant
    // values; Lv/Opt are plain gameplay data.
    internal sealed class ItemModelEntry
    {
        public long Id { get; set; }

        public int No { get; set; }

        public SecureLong Amount { get; set; }

        public int Lv { get; set; }

        public string Opt { get; set; }
    }
}
#endif
