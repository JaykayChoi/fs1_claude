#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Item domain's in-memory authoritative model — the localbackend mirror of lobbyd's
    // `genv` item store (LOCALBACKEND.md §3/§4, STEAM_BUILD_MODE.md § Cheat-Defense Layer 2).
    //
    // Role and boundary (the pattern the other 4 localbackend domains copy):
    //   - This model is the runtime SOURCE OF TRUTH for the player's items in localbackend, loaded
    //     from the encrypted DB at login. It lives in the player's RAM, so its only
    //     cheat-relevant numeric field — the item AMOUNT — is wrapped in SecureLong so a
    //     memory scanner cannot find/edit a plaintext quantity (the other fields are plain:
    //     id/no/lv/opt are not economy values a casual cheat targets).
    //   - It HOLDS Secure*, but EMITS PLAIN: ToStatusDtos deobfuscates into the standard
    //     L2C ItemStatus DTO the Store already ingests. The published event is identical to
    //     a server response, so the client Store is UNCHANGED across Dev/Release/Steam and
    //     NEVER carries Secure* (the hard rule — Secure* is backend-only, never on a Store).
    //
    // Item is LOAD-ONLY (no IItemBackend): every item-quantity change happens inside the
    // OTHER domains' mutation backends (Facility.Buy spends materials; Mail receive /
    // Cheat item / Track reward grant) against this SHARED singleton — cheat-relevant
    // invariants live in those backends, validated against this model, never against the
    // display-cache Store.
    public sealed class LocalItemModel
    {
        // The authoritative item entries. Mutated only through LoadFrom (full replace), so
        // callers never see a partially-rebuilt list.
        private readonly List<ItemModelEntry> entries = new List<ItemModelEntry>();

        // The save id the model was last loaded for — the localbackend freshness stamp the
        // cross-domain item mutators gate on (mirrors LocalFacilityModel / LocalFleetModel /
        // LocalMailModel.LoadedForSaveId). null until the first stamped load; a mismatch
        // against backend.ActiveSaveId means this shared singleton model is stale for a
        // different save (a save switch before the Item loader re-populated it), so a mutation
        // that validates against it must reject InvalidState. SaveId? so "never loaded" is
        // distinct from "loaded for the empty-Guid save", and SaveId's == lifts to nullable.
        internal SaveId? LoadedForSaveId { get; private set; }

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

        // Overload that ALSO stamps the loaded save id (the freshness guard's source). The
        // login load path (LocalItemBackend.LoadAndPublishAsync) calls this so a cross-domain
        // item mutation (the Cheat backend, Facility.Buy, Mail.Receive) can later assert this
        // shared model was loaded for the active save. Separate from LoadFrom(rows) so the
        // existing load-test seam (which calls LoadFrom(rows) directly) is unaffected. Mirrors
        // LocalMailModel.LoadFrom(rows, saveId).
        public void LoadFrom(IEnumerable<ItemRow> rows, SaveId loadedForSaveId)
        {
            LoadFrom(rows);
            LoadedForSaveId = loadedForSaveId;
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

        // Reports the total amount currently owned for the given item_no — the localbackend mirror
        // of go finalizeItemActionInc's `totalOwned` (item.go:658-667). The cross-domain GRANT
        // cap check (Mail.Receive / ReceiveAll validate against THIS model the way go validates
        // against its genv `Inven.MapByItemNo` — never the display-cache ItemStore). For a stack
        // item there is one folded row per item_no, so this returns that row's amount; for a
        // unique item there is one amount-1 row per instance, so summing yields the instance
        // count (go's `GetAmount()` over the item group). Returns 0 when nothing is owned. The
        // (long) cast is the single implicit deobfuscation hop on each Secure* amount, so the
        // sum runs on the plaintext value a scanner cannot locate in RAM.
        //
        // INTENTIONAL DIVERGENCE from go (user-confirmed): go reads a MAINTAINED per-item_no
        // aggregate — `Inven.MapByItemNo[no].GetAmount()`, an O(1) single value already folded at
        // grant/spend time. This model is a FLAT row list mirroring the items DB table (keyed by
        // item_id), so it has no by-item_no index and SUMS the matching rows on read instead.
        // Kept deliberately: the result is identical on valid data (a stack item is one folded
        // row); adding a second by-item_no index would reintroduce the dual-structure sync burden
        // the facility assigned_crew_no drop (Migration_0006) removed; single-player inventories
        // are tiny so the O(n) scan is a non-issue; and summing is strictly MORE defensive — if
        // the one-folded-row-per-stack invariant were ever violated it still returns the true
        // total, whereas go's map cannot even represent that state.
        internal long OwnedAmount(int itemNo)
        {
            long total = 0;
            foreach (ItemModelEntry entry in entries)
            {
                if (entry.No == itemNo)
                {
                    total += (long)entry.Amount;
                }
            }
            return total;
        }

        // The DISTINCT item_no set currently held in the model — the iteration source for the
        // storage-capacity gate's UsedGoods sum (LocalStorageGuard sums OwnedAmount over the
        // Goods-typed nos). A stack item has one folded row per item_no; a unique item has one
        // amount-1 row per instance, so a unique item_no appears once here and OwnedAmount sums
        // its instances. Reads only the plain No field (no Secure* unwrap), so it is a cheap
        // read. internal — the same-assembly storage guard consumes it. Made public-surface via
        // internal so the editor test runner (which drives the model) is unaffected; the guard
        // is the only runtime caller.
        internal IEnumerable<int> DistinctItemNos()
        {
            var seen = new HashSet<int>();
            foreach (ItemModelEntry entry in entries)
            {
                if (seen.Add(entry.No))
                {
                    yield return entry.No;
                }
            }
        }

        // Reports the current weighted-average acquisition cost of the stack item with the
        // given item_no — the localbackend mirror of the itemstore stack's average_cost the cargo
        // load reads (the SOURCE cost a load blends into the destination cargo slot) and the
        // unload's blend reads (the existing stack cost the incoming cargo cost blends with).
        // For a stack item there is one folded row per item_no, so this returns that row's
        // cost; returns 0 when no entry exists (no stack to cost). The (int) cast is the single
        // implicit deobfuscation hop on the Secure* cost, so it runs on the plaintext value a
        // scanner cannot locate in RAM.
        internal int StackAverageCost(int itemNo)
        {
            foreach (ItemModelEntry entry in entries)
            {
                if (entry.No == itemNo)
                {
                    return (int)entry.AverageCost;
                }
            }
            return 0;
        }

        // Applies a granted item row to the model AND overwrites its average_cost with the
        // DB-returned blended ABSOLUTE value — the post-commit half of a cargo UNLOAD grant
        // (mirrors the server writing the freshly-blended average_cost as an absolute UPDATE).
        // Identical upsert-by-item_id semantics to ApplyGrant (a stack merge re-uses the row's
        // item_id, a brand-new row carries a minted id), with the additional average_cost
        // write so model == DB on the cost too. The amount + cost are re-wrapped through
        // (SecureLong)/(SecureInt) so neither Secure* field is ever left `default`. Returns the
        // entry so the caller can build the post-state Item DTO for the ItemDiffEvent.
        internal ItemModelEntry ApplyGrantWithCost(
            long itemId, int itemNo, long amount, int averageCost, int lv, string opt)
        {
            foreach (ItemModelEntry existing in entries)
            {
                if (existing.Id == itemId)
                {
                    existing.No = itemNo;
                    existing.Amount = (SecureLong)amount;
                    existing.AverageCost = (SecureInt)averageCost;
                    existing.Lv = lv;
                    existing.Opt = opt;
                    return existing;
                }
            }

            var entry = new ItemModelEntry
            {
                Id = itemId,
                No = itemNo,
                Amount = (SecureLong)amount,
                AverageCost = (SecureInt)averageCost,
                Lv = lv,
                Opt = opt,
            };
            entries.Add(entry);
            return entry;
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

        // Applies a granted item row to the model — the post-commit half of a cross-domain
        // GRANT (Mail.Receive grants attachment rewards AFTER its tx commits, the
        // mutate-after-commit rule). The DB layer (LocalItemDatabase.GrantAttachments) is the
        // id authority: it mints/merges the items rows inside the receive tx and returns each
        // affected row's POST-STATE (item_id, item_no, amount, lv, opt). This method mirrors
        // that exact post-state into the in-memory model so model == DB, then returns the
        // entry so the caller can build the post-state Item DTO for the ItemStatusEvent.
        //
        // Upsert by item_id (the DB's stable instance key): a stack merge re-uses the existing
        // row's item_id (so this finds + overwrites the amount); a brand-new stack row or a
        // unique row carries a freshly-minted item_id (so this inserts). The amount is
        // re-wrapped through (SecureLong) so the Secure* field is never left `default`. Using
        // the DB-returned post-state (not a model-side recompute) guarantees the model and the
        // items table can never disagree on the granted amount or the minted id.
        //
        // WARNING: this overload does NOT touch AverageCost — use it ONLY for cost-0 grants (mail,
        // cheat, quest reward). A grant that CHANGES the stack's acquisition cost (cargo unload)
        // MUST use ApplyGrantWithCost, or the model's AverageCost diverges from the items row the
        // DB just wrote an absolute average_cost to.
        internal ItemModelEntry ApplyGrant(long itemId, int itemNo, long amount, int lv, string opt)
        {
            foreach (ItemModelEntry existing in entries)
            {
                if (existing.Id == itemId)
                {
                    existing.No = itemNo;
                    existing.Amount = (SecureLong)amount;
                    existing.Lv = lv;
                    existing.Opt = opt;
                    return existing;
                }
            }

            var entry = new ItemModelEntry
            {
                Id = itemId,
                No = itemNo,
                Amount = (SecureLong)amount,
                Lv = lv,
                Opt = opt,
            };
            entries.Add(entry);
            return entry;
        }

        // Finds the item entry with the given item_id, or null when absent — the cross-domain
        // DELETE guard (the dev cheat/delUniqueItem validates the target exists against THIS model
        // AND reads its item_no to confirm the unique type, the localbackend mirror of go
        // handleDelUniqueItem's `myInven.MapByItemId[packet.Id]` lookup + `item.ToUniqueItem()`
        // type check). A by-item_id lookup is the correct identity for a unique instance (one row
        // per instance), matching the server, which keys the delete on the instance id. internal —
        // ItemModelEntry is an internal model-only type, so the cheat backend (same assembly) reads
        // the entry's plain No/Lv/Opt to build the removal DTO; the Secure* amount is not read here.
        internal ItemModelEntry FindById(long itemId)
        {
            foreach (ItemModelEntry entry in entries)
            {
                if (entry.Id == itemId)
                {
                    return entry;
                }
            }
            return null;
        }

        // Removes the item row with the given item_id from the model — the post-commit half of the
        // dev cheat/delUniqueItem (the inverse of ApplyGrant: a delete drops the whole instance row
        // rather than upserting it). Mutate-after-commit, like SpendStack: the DB DELETE commits
        // first, then this drops the in-memory entry so model == DB. Returns the dropped entry so
        // the caller can build the removal Item DTO (amount 0, the go DiffToProtoStatus post-state
        // of a consumed unique) using the entry's item_id/No/Lv/Opt; returns null when no entry
        // matched (a caller-contract violation — HasItemId would have rejected ItemNotFound first).
        internal ItemModelEntry RemoveById(long itemId)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Id == itemId)
                {
                    ItemModelEntry removed = entries[i];
                    entries.RemoveAt(i);
                    return removed;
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

        // The stack's weighted-average acquisition cost (the localbackend items.average_cost
        // mirror). SecureInt-wrapped like Amount: it is a cheat-relevant economy value the
        // cargo blend reads/writes, so a RAM scanner must not find a plaintext cost. ABSOLUTE
        // per-item value (NOT a delta) — the cargo unload grant writes the blended cost over
        // the prior one. 0 for every seeded/normal-grant stack (no recorded cost).
        public SecureInt AverageCost { get; set; }

        public int Lv { get; set; }

        public string Opt { get; set; }
    }
}
#endif
