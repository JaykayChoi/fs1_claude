#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.L2C;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // DB-query layer for the localbackend `items` table (the "DB queries" half of the
    // domain's two-class split; LocalItemBackend is the API/business half). The ONLY
    // place that knows the items SQL + row shape (ItemRow / ItemRowMapper).
    //
    // The interface lets a domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite in localbackend, so the interface is
    // for test-mockability, not runtime swapping.
    public interface ILocalItemDatabase
    {
        // The active save's items as L2C DTOs. Empty list when no active save.
        UniTask<List<Item>> GetActiveSaveItemsAsync();

        // The active save's raw item rows (no wrapper conversion). Empty list when no active
        // save. This is the load entry point for the in-memory authoritative model
        // (LocalItemModel.LoadFrom): the model needs the plain row values so it can wrap the
        // cheat-relevant amount in SecureLong itself. GetActiveSaveItemsAsync (DTO form) is
        // kept for direct callers/tests; both run the same SELECT.
        UniTask<List<ItemRow>> GetActiveSaveItemRowsAsync();

        // The cross-domain item-write primitive: deduct `amount` from a stack item's row
        // (item_no) for `userId`. This is the ONLY conn-taking method on the items DB — it
        // lets another domain's write tx (LocalFacilityDatabase.SaveBuyAsync, which spends
        // facility-buy materials) deduct items while the items SQL stays here, in the items
        // DB. It does NOT open its own tx: the CALLER owns `conn`, so this MUST be called
        // inside an existing RunInTransactionAsync (so the facility insert + every item
        // deduction commit atomically as one unit — a partial spend would let a buy charge
        // materials without persisting the facility, or vice versa).
        void DeductStack(SQLiteConnection conn, long userId, int itemNo, long amount);

        // The cross-domain item-GRANT primitive: add the given attachment rewards to a save's
        // items rows inside the CALLER's tx, and return each affected row's POST-STATE so the
        // caller can mirror it into the in-memory model + publish an ItemStatusEvent. This is
        // the receive-side counterpart of DeductStack (used by LocalMailDatabase's receive tx,
        // which owns `conn`); it does NOT open its own tx, so it MUST be called inside an
        // existing RunInTransactionAsync (so the mail-state flip + every item grant commit
        // atomically). Routing mirrors the New-Game seed + the go server's IncItemGroupToDiff:
        //   - stack (non-unique) item_no: stack-MERGE — UPDATE the existing row's amount when
        //     one exists, else INSERT a new row (minted item_id, lv 0, opt '{}'). ONE row per
        //     stack item_no (the items-table invariant), so the post-state is one entry per no.
        //   - unique item_no (ItemTypeEx.IsUniqueType): one row per unit — INSERT `amount`
        //     rows, each a freshly-minted item_id, amount 1, lv 0, opt '{}' (the go server's
        //     unique-opt machinery is intentionally not ported). The post-state is `amount`
        //     separate entries.
        // `grants` is the per-item_no requested totals (already folded across all attachments
        // being granted in this call). cms classifies each item_no's EItemType. A nonexistent
        // CMS item_no is skipped (no row to type — same as the seed's null-row skip).
        //
        // ★ MANDATORY RULE — facility/crew item grants go through THIS shared pipeline, IDENTICAL on
        //   go and localbackend, with NO EXCEPTIONS. EVERY facility-type / crew-type item grant at
        //   EVERY site (cheat/item, mail attachment, crew hire/inn, New-Game seed, quest reward,
        //   trade, and any future grant site) MUST route through this ITEMTYPE router on the
        //   localbackend side and its go twin (witem.IncItemGroupToDiff → finalizeFacilityOrCrewActionInc).
        //   NEVER bypass it with a direct crews/facilities INSERT (e.g. a backend calling
        //   InsertCrewForGrant/InsertFacilityForGrant itself) or a direct model add — a shortcut that
        //   "reaches the same end state" is STILL a violation: it skips the type-routing, per-item cap,
        //   GetItem accumulation, item-diff/response shape, and facility/crew side-effect fan-out this
        //   router guarantees. The go and localbackend routing MUST stay equivalent with no per-side
        //   variation — if one side changes the pipeline, the other changes identically in the SAME task.
        //
        // ITEMTYPE ROUTER (the localbackend mirror of the go server's saveInventoryBatch routing —
        // witem.IncItemGroupToDiff → diff → saveFacilitiesBatch / saveCrewsBatch / items): each
        // granted item_no is classified by its CMS EItemType and routed to the right table, so a
        // facility/crew grant NEVER creates a phantom items-table row:
        //   - facility-type (ItemTypeEx.IsFacilityType): `amount` rows INTO the facilities table
        //     via LocalFacilityDatabase.InsertFacilityForGrant (mint facility_id + state=Inventory
        //     + InitialOpt) on THIS conn. NOT added to the returned items list.
        //   - crew-type (ItemTypeEx.IsCrewType): an idempotent crew_no upsert INTO the crews table
        //     via LocalCrewDatabase.InsertCrewForGrant on THIS conn (binary ownership — one row per
        //     crew_no, regardless of amount). NOT added to the returned items list.
        //   - everything else (including vault Money/Exp): the existing items-table path below
        //     (stack-merge / unique-row), added to the returned list.
        // The optional `sink` collects the facility/crew grants (minted facility_ids + granted
        // crew_nos) so the CALLER can publish L2C.FacilityBuy / L2C.CrewHire and mirror the
        // facility/crew models post-commit (the localbackend event bridge — DispatchResponseEffects
        // does NOT run in localbackend). A null sink means the caller does not consume facility/crew
        // grants (the production / track-reward / cargo paths, whose grants are never facility/
        // crew typed) — the facility/crew rows are STILL routed correctly to their tables, only the
        // post-commit publish is skipped (it would have nothing to publish anyway).
        //
        // PER-ITEM MaxAmount CAP (the single localbackend chokepoint, mirroring the go server's
        // per-grant cms.CanIncItemAmount in witem.finalizeItemActionInc): before granting each
        // item_no, an over-cap grant (current held + requested > MaxAmount; MaxAmount == 0 =
        // unlimited) is DROPPED WHOLE — not inserted, not in the returned/sink list — so the
        // caller's model mirror and response auto-exclude it. The owned-count is read from the
        // item_no's OWN table (items for default/vault, facilities-by-facility_no for facility,
        // crews-by-crew_no for crew), matching where its grant lands. The source consumption is
        // NOT reverted (the over-cap output is lost), exactly like go. Full semantics + the
        // accepted multi-source edge: see the impl.
        List<ItemRow> GrantAttachments(
            SQLiteConnection conn, long userId,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            GrantSideEffects sink = null);

        // The New-Game starter-item seed primitive, mirroring the OUTCOME of lobbyd
        // giveDefaultItems (auth/defaults.go) WITHOUT porting the FItemDiff/IItemAction
        // machinery (outcome-only; seed input is trusted CMS data, no cheat surface). It is
        // a conn-TAKING write that participates in a CALLER-owned transaction (the
        // LocalSaveDatabase New-Game composite) and NEVER opens its own tx — so the items
        // INSERTs commit atomically with the users/save_state INSERTs and every other
        // domain's seed. Synchronous conn.* only (never await inside the caller's
        // RunInTransactionAsync lambda). The minted item_id (MAX+1 per save) is SQL, so it
        // lives here. Routing (ItemTypeEx): skip facility-type and crew-type (their own
        // domains); everything else — including vault-type Money/Exp (e.g. Gold) — is seeded.
        void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultItemRow> rows);

        // TX-owning grant of folded item rewards (the cheat/newUniqueItem create path). Wraps
        // GrantAttachments in its OWN RunInTransactionAsync so the cheat backend — which owns no
        // conn — can grant items without threading a caller tx (unlike the mail-receive grant,
        // which must share the mail tx). Returns each affected row's POST-STATE. The optional
        // `sink` collects facility/crew grants the router routed out of the items table (so a
        // cheat facility/crew grant surfaces the minted facility_ids + granted crew_nos for the
        // caller to publish + mirror) — null for an items-only grant. tx-owning.
        UniTask<List<ItemRow>> GrantItemsAsync(
            long userId, IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            GrantSideEffects sink = null);

        // TX-owning grant (amount > 0) or consume (amount < 0) of a SINGLE stack item row (the
        // cheat/item path), returning the row's POST-STATE so the caller mirrors it into the
        // shared items model + publishes an ItemStatusEvent. Grant routes through the stack-merge
        // primitive (GrantAttachments); consume deducts via DeductStack and re-reads the row. The
        // caller has validated sufficiency for the consume case. A nonexistent CMS item_no yields
        // a null post-state (no row). tx-owning.
        // `trackUpsert` (null 허용): GetItem 적립의 track 행 upsert 를 이 tx 의 마지막에
        // 함께 기록 (R2 localbackend same-tx 규칙) — grant 경로(cheat item 지급)만 전달한다.
        // `newUserLevel` (null 허용): Part D — when a cheat Exp grant/consume crosses a UserLevel
        // threshold, the caller passes the new level and it is written to users.level IN THIS tx.
        UniTask<ItemRow> CheatStackAsync(
            long userId, int itemNo, long amount, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null);

        // TX-owning DELETE of a SINGLE unique item row by item_id (the cheat/delUniqueItem path —
        // the inverse of CheatStackAsync's grant). Removes the one items row keyed (user_id,
        // item_id) in its OWN tx (the cheat backend owns no conn). The caller has validated the row
        // exists against the in-memory model, so this is a pure DELETE. tx-owning.
        UniTask CheatDelUniqueAsync(long userId, long itemId);
    }

    public sealed class LocalItemDatabase : ILocalItemDatabase
    {
        private readonly LocalBackend backend;

        public LocalItemDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<List<Item>> GetActiveSaveItemsAsync()
        {
            // DTO form: delegate to the raw-row query (single source of the SELECT) and map.
            List<ItemRow> rows = await GetActiveSaveItemRowsAsync();
            return rows.Select(ItemRowMapper.Map).ToList();
        }

        public async UniTask<List<ItemRow>> GetActiveSaveItemRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<ItemRow>();
            }

            return await backend.Db.QueryAsync<ItemRow>(
                "SELECT user_id, item_id, item_no, amount, lv, average_cost, opt " +
                "FROM items WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        // Deducts `amount` from the stack item's row in the SAME tx the caller already owns.
        // Synchronous conn.* only (never await inside a RunInTransactionAsync lambda) — the
        // caller (LocalFacilityDatabase.SaveBuyAsync) invokes this from inside its
        // RunInTransactionAsync(conn => ...) so the deduction commits atomically with the
        // facility insert. One row per stack item_no (the seed/spend invariant), so the
        // `WHERE item_no = ?` UPDATE hits exactly that single row.
        //
        // FAILURE MODE if that invariant ever breaks: this UPDATE deducts EVERY row sharing the
        // item_no, but the model side (LocalItemModel.SpendStack) deducts only the FIRST matching
        // entry. They agree today only because materials are stack items (one folded row per
        // item_no, guaranteed by the seed fold) and no unique-type item is a facility material.
        // If a future facility ever lists a unique-type material (multiple rows per item_no),
        // validate-vs-deduct diverge (over-deduction + model/DB mismatch) — deduct by the specific
        // item_id then (mirroring SpendStack's entry identity), or guard that a material item_no
        // resolves to exactly one row.
        public void DeductStack(SQLiteConnection conn, long userId, int itemNo, long amount)
        {
            conn.Execute(
                "UPDATE items SET amount = amount - ? WHERE user_id = ? AND item_no = ?",
                amount, userId, itemNo);
        }

        // Grants attachment rewards into the items rows inside the CALLER's tx (the receive tx
        // owned by LocalMailDatabase), returning each affected row's post-state. Synchronous
        // conn.* only (never await inside a RunInTransactionAsync lambda). See the interface
        // doc for the stack-merge / unique-row routing. The minted item_id continues the
        // per-save MAX(item_id)+1 sequence (the same minter the seed/buy use), advanced once
        // per inserted row so unique grants get distinct ids.
        public List<ItemRow> GrantAttachments(
            SQLiteConnection conn, long userId,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            GrantSideEffects sink = null)
        {
            var result = new List<ItemRow>();
            if (grants.Count == 0)
            {
                return result;
            }

            long nextItemId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);

            foreach (KeyValuePair<int, long> g in grants)
            {
                int itemNo = g.Key;
                long amount = g.Value;
                if (amount <= 0)
                {
                    continue;
                }

                CmsItemRow ir = cms.GetItem(itemNo);
                if (ir == null)
                {
                    // No CMS row to classify — skip (mirrors the seed's null-row skip). A
                    // reward referencing an unknown item_no grants nothing rather than
                    // inserting an untyped row.
                    continue;
                }

                // ITEMTYPE ROUTER (the localbackend saveInventoryBatch mirror): a facility/crew-type
                // grant is routed OUT of the items table into its own domain table BEFORE the
                // items-path cap/insert below, so it never lands as a phantom items row.
                // Default/vault items fall through to the existing items path.
                if (ItemTypeEx.IsFacilityType(ir.ItemType))
                {
                    GrantFacility(conn, userId, ir, amount, cms, sink);
                    continue;
                }
                if (ItemTypeEx.IsCrewType(ir.ItemType))
                {
                    GrantCrew(conn, userId, ir, amount, sink);
                    continue;
                }

                // Per-item MaxAmount cap — the localbackend mirror of the go server's per-grant cap
                // check (witem.finalizeItemActionInc -> cms.CanIncItemAmount(totalOwned, amount,
                // GetItemMaxAmount(row)) at world/witem/item.go:609/626, invoked for EVERY grant
                // via IncItemGroupToDiff). This is the SINGLE chokepoint that makes the localbackend
                // grant path enforce caps IDENTICALLY to the go server: every localbackend grant — mail
                // receive, track reward, cheat item, facility produced-items/harvest-all — routes
                // through GrantAttachments, so dropping here auto-propagates to the in-memory model
                // mirror AND the published response (both are built from the RETURNED `granted`
                // list, NOT from the caller's pre-grant amounts).
                //
                // Semantics, mirrored verbatim from go (cms/support_item.go):
                //   - GetItemMaxAmount: MaxAmount == 0 means UNLIMITED (go returns math.MaxInt);
                //     here that is long.MaxValue so the cap test below can never reject it.
                //   - CanIncItemAmount: reject when `owned + amount > max` (the post-grant total
                //     would EXCEED the cap; `owned + amount == max` PASSES, landing exactly at the
                //     cap), OR when `owned + amount` overflows (candi <= owned — the int64 guard).
                //   - `owned` is the current DB total HELD for this item_no — the localbackend analog of
                //     go finalizeItemActionInc's `totalOwned` (the item group's GetAmount()). One
                //     folded row for a stack item; N amount-1 rows for a unique item — SUM(amount)
                //     yields the held total in both cases. Reading the DB (not the in-memory model)
                //     keeps the check correct even when an earlier grant in THIS same tx already
                //     bumped the row (stack-merge updates the row before the next item_no's check).
                //
                // On overflow the WHOLE grant of THIS item_no is DROPPED (all-or-nothing per item,
                // NOT clamped to the cap), exactly like go's action.Raise(err) + OverflowItems path
                // that skips the errored action from the DB save, the model apply, and the response.
                // It is NOT added to `result`, so the caller's model mirror + response exclude it.
                // The SOURCE consumption is intentionally NOT reverted (produced_count already
                // decremented, mail already marked received, etc.) — the over-cap output is simply
                // LOST, mirroring the go server (the consuming side commits regardless of overflow).
                //
                // ACCEPTED EDGE (unreachable today): online IncItemGroupToDiff runs per source
                // product-row with an incrementally-updated `owned`, while localbackend aggregates all
                // sources for one item_no into `grants` before this single check. For a SINGLE
                // source this is identical. The ONLY divergence is a multi-source-same-capped-item
                // grant in ONE call (e.g. two facilities producing the same capped Goods in one
                // harvest): online may partially grant the first source then drop the rest, while
                // localbackend drops the whole aggregate. This is unreachable in current CMS data — all
                // 135 Goods items are uncapped (MaxAmount == 0) — so per-source incremental
                // semantics are intentionally NOT replicated.
                long max = ir.MaxAmount == 0 ? long.MaxValue : ir.MaxAmount;
                long owned = conn.ExecuteScalar<long>(
                    "SELECT IFNULL(SUM(amount), 0) FROM items WHERE user_id = ? AND item_no = ?",
                    userId, itemNo);
                long candi = owned + amount;
                if (candi <= owned || candi > max)
                {
                    // Over cap (or int64 overflow) — drop the whole grant of this item_no: no
                    // INSERT/UPDATE, and not added to `result` (so the model + response exclude it).
                    continue;
                }

                if (ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    // Unique: one row per unit, each its own item_id (amount 1).
                    for (long i = 0; i < amount; i++)
                    {
                        long mintedId = nextItemId++;
                        conn.Execute(
                            "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                            "VALUES (?, ?, ?, ?, ?, '{}')",
                            userId, mintedId, itemNo, 1L, 0);
                        result.Add(new ItemRow
                        {
                            UserId = userId,
                            ItemId = mintedId,
                            ItemNo = itemNo,
                            Amount = 1L,
                            Lv = 0,
                            Opt = "{}",
                        });
                    }
                    continue;
                }

                // Stack: merge into the existing row when present, else insert a new one. ONE
                // row per stack item_no, so the lookup hits at most a single row.
                List<ItemRow> existing = conn.Query<ItemRow>(
                    "SELECT user_id, item_id, item_no, amount, lv, average_cost, opt " +
                    "FROM items WHERE user_id = ? AND item_no = ?",
                    userId, itemNo);

                if (existing.Count > 0)
                {
                    ItemRow row = existing[0];
                    long newAmount = row.Amount + amount;
                    conn.Execute(
                        "UPDATE items SET amount = ? WHERE user_id = ? AND item_id = ?",
                        newAmount, userId, row.ItemId);
                    result.Add(new ItemRow
                    {
                        UserId = userId,
                        ItemId = row.ItemId,
                        ItemNo = itemNo,
                        Amount = newAmount,
                        Lv = row.Lv,
                        // Preserve the existing stack's average_cost (this normal-grant path
                        // does not change the recorded cost — only the cargo unload blend does).
                        AverageCost = row.AverageCost,
                        Opt = row.Opt,
                    });
                }
                else
                {
                    long mintedId = nextItemId++;
                    conn.Execute(
                        "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                        "VALUES (?, ?, ?, ?, ?, '{}')",
                        userId, mintedId, itemNo, amount, 0);
                    result.Add(new ItemRow
                    {
                        UserId = userId,
                        ItemId = mintedId,
                        ItemNo = itemNo,
                        Amount = amount,
                        Lv = 0,
                        Opt = "{}",
                    });
                }
            }

            return result;
        }

        // Routes a facility-type grant into the facilities table (the saveFacilitiesBatch mirror).
        // Mints `amount` separate facility rows (a facility item with amount N grants N distinct
        // facility instances, each its own facility_id — go's per-unit IncStack FacilityIds loop),
        // each via the static LocalFacilityDatabase.InsertFacilityForGrant on THIS conn (so the
        // rows commit inside the grant tx). The facility_no is resolved from the item's CMS row
        // (FacilityNoRows[0].No — the client mirror of the go server's row.FacilityNo[0]; mail/cheat
        // grants carry no chosen FacilityNo so the [0] fallback is the deliberate DD4 path). An
        // item with no FacilityNo mapping is warned + skipped (mirrors the seed / the go server's
        // warn-and-skip), granting nothing rather than minting a row with an unresolved type.
        //
        // PER-TYPE CAP (the facility branch of finalizeFacilityOrCrewActionInc): the owned-count
        // is the number of facilities of THIS facility_no already in the facilities table — NOT an
        // items-table read (a facility never lands in items). An over-cap grant (owned + amount >
        // MaxAmount; the cap is the facility's associated item's MaxAmount, 0 = unlimited) is
        // DROPPED WHOLE — no rows inserted, nothing added to the sink — exactly like the items cap.
        //
        // Minted ids + the facility_no are recorded in the sink so the caller publishes one
        // L2C.FacilityBuy per minted facility + mirrors each into the facility model (AddBought).
        // A null sink only skips that recording — the rows still persist (a non-publishing caller,
        // e.g. a production grant, never passes a facility item anyway).
        private void GrantFacility(
            SQLiteConnection conn, long userId, CmsItemRow ir, long amount,
            ICmsProvider cms, GrantSideEffects sink)
        {
            // Resolve the facility_no (DD4 [0] fallback — mail/cheat carry no chosen no).
            if (ir.FacilityNoRows == null || ir.FacilityNoRows.Count == 0)
            {
                Debug.LogWarning(
                    $"[ItemGrant] facility-type item_no {ir.No} has no FacilityNo mapping " +
                    "(CmsItemRow.FacilityNoRows empty); skipping facility grant.");
                return;
            }
            int facilityNo = ir.FacilityNoRows[0].No;

            // Per-type cap: owned facilities of this facility_no + amount must not exceed the
            // associated item's MaxAmount (0 = unlimited). Over-cap drops the WHOLE grant.
            long max = ir.MaxAmount == 0 ? long.MaxValue : ir.MaxAmount;
            long owned = conn.ExecuteScalar<long>(
                "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                userId, facilityNo);
            long candi = owned + amount;
            if (candi <= owned || candi > max)
            {
                return;
            }

            string opt = LocalFacilityDatabase.InitialOptFor(cms.GetFacility((FacilityNo)facilityNo));
            for (long i = 0; i < amount; i++)
            {
                long mintedId =
                    LocalFacilityDatabase.InsertFacilityForGrant(conn, userId, facilityNo, opt);
                sink?.Facilities.Add(new GrantedFacility
                {
                    FacilityId = mintedId,
                    FacilityNo = facilityNo,
                    Opt = opt,
                });
            }
        }

        // Routes a crew-type grant into the crews table (the saveCrewsBatch mirror). Crew
        // ownership is binary and keyed by crew_no (no per-instance id), so a real grant is an
        // idempotent crew_no upsert via the static LocalCrewDatabase.InsertCrewForGrant on THIS
        // conn — a crew the user already owns is a no-op (no duplicate row, the go ON DUPLICATE
        // KEY no-op). crew_no is resolved from the item's CMS row (CrewNoRows[0].No — the client
        // mirror of the go server's row.CrewNo[0]); a crew item with no CrewNo mapping is warned +
        // skipped (mirrors the seed / the go server). Only a NEWLY inserted crew is recorded in the
        // sink (so the caller publishes exactly one L2C.CrewHire for a real grant + mirrors it into
        // the crew model — a redundant grant of an already-owned crew adds nothing).
        //
        // PER-TYPE CAP (the crew branch of finalizeFacilityOrCrewActionInc): the go server runs
        // cms.CanIncItemAmount(owned, amount, MaxAmount) for crew TOO, where `owned` is the binary
        // 0/1 ownership of this crew_no. A crew typically has MaxAmount == 1, so a grant of
        // amount ≥ 2 (e.g. `cheat item <crewItemNo> 2`) overflows (0 + 2 > 1) and the GO SERVER
        // rejects it, and an already-owned crew + amount 1 also overflows (1 + 1 > 1). We mirror
        // that here: over-cap (owned + amount > MaxAmount, 0 = unlimited) DROPS THE WHOLE grant —
        // no INSERT, nothing recorded in the sink — exactly like the facility and items branches.
        // Without this the localbackend path would grant one crew for ANY amount, silently diverging
        // from the go server's reject (the go server↔localbackend parity gap H1).
        private void GrantCrew(
            SQLiteConnection conn, long userId, CmsItemRow ir, long amount, GrantSideEffects sink)
        {
            if (ir.CrewNoRows == null || ir.CrewNoRows.Count == 0)
            {
                Debug.LogWarning(
                    $"[ItemGrant] crew-type item_no {ir.No} has no CrewNo mapping " +
                    "(CmsItemRow.CrewNoRows empty); skipping crew grant.");
                return;
            }
            int crewNo = ir.CrewNoRows[0].No;

            // Binary ownership (0/1) of this crew_no is the cap base; over-cap drops the whole grant.
            long max = ir.MaxAmount == 0 ? long.MaxValue : ir.MaxAmount;
            long owned = conn.ExecuteScalar<long>(
                "SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?",
                userId, crewNo);
            long candi = owned + amount;
            if (candi <= owned || candi > max)
            {
                return;
            }

            bool inserted = LocalCrewDatabase.InsertCrewForGrant(conn, userId, crewNo);
            if (inserted)
            {
                sink?.CrewNos.Add(crewNo);
            }
        }

        // Grants folded item rewards in this DB's OWN tx (the cheat/newUniqueItem create path),
        // returning each affected row's post-state. Reuses GrantAttachments (the shared grant
        // routing: stack-merge vs unique-one-row-each) inside a RunInTransactionAsync so the
        // cheat backend needs no conn. The post-state is captured in a closure var (the
        // LocalMailDatabase.SetMailReceivedAsync pattern).
        public async UniTask<List<ItemRow>> GrantItemsAsync(
            long userId, IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            GrantSideEffects sink = null)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                granted = GrantAttachments(conn, userId, grants, cms, sink);
            });
            return granted;
        }

        // Grants (amount > 0) or consumes (amount < 0) a single stack item row in this DB's OWN
        // tx (the cheat/item path), returning the row's post-state. Grant reuses GrantAttachments
        // (one-entry grants dict → stack-merge, post-state returned directly). Consume deducts via
        // DeductStack then re-reads the row to compute the post-state. The caller has validated
        // sufficiency for consume, and that itemNo is a real, stackable CMS item, so this is a
        // pure apply. amount == 0 never reaches here (the backend rejects InvalidParam earlier).
        public async UniTask<ItemRow> CheatStackAsync(
            long userId, int itemNo, long amount, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null)
        {
            ItemRow post = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                if (amount > 0)
                {
                    // Grant: stack-merge via the shared primitive (one entry → one post-state row).
                    var grants = new Dictionary<int, long> { { itemNo, amount } };
                    List<ItemRow> rows = GrantAttachments(conn, userId, grants, cms);
                    if (rows.Count > 0)
                    {
                        post = rows[0];
                    }
                }
                else
                {
                    // Consume: deduct the negative magnitude, then re-read the single stack row.
                    DeductStack(conn, userId, itemNo, -amount);
                    List<ItemRow> rows = conn.Query<ItemRow>(
                        "SELECT user_id, item_id, item_no, amount, lv, average_cost, opt " +
                        "FROM items WHERE user_id = ? AND item_no = ?",
                        userId, itemNo);
                    if (rows.Count > 0)
                    {
                        post = rows[0];
                    }
                }

                // GetItem 적립의 track upsert — 같은 tx 의 마지막 (items < main_quests/
                // play_tracks 락 순서). null 이면 no-op (consume 경로는 항상 null).
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
                // Part D — users.level write-only shadow (no-op when null). users(5) is a lower lock
                // rank than items(8), but this is a single-user single-writer localbackend DB with no
                // cross-row contention, so the trailing UPDATE is safe here.
                LocalUserLevel.WriteInTransaction(conn, userId, newUserLevel);
            });
            return post;
        }

        // Deletes the single unique item row keyed (user_id, item_id) in this DB's OWN tx (the
        // cheat/delUniqueItem path — the inverse of CheatStackAsync's grant). The caller validated
        // the row exists against the in-memory model, so this is a pure DELETE with no re-read.
        public async UniTask CheatDelUniqueAsync(long userId, long itemId)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "DELETE FROM items WHERE user_id = ? AND item_id = ?",
                    userId, itemId);
            });
        }

        // Conn-TAKING unique-instance DELETE for a CALLER-owned transaction — the auction
        // register's unique-escrow leg (the DB→DB edge, like LocalFleetDatabase.InsertShipForBuild):
        // the items row leaves the warehouse atomically with the auctions INSERT. Throws when the
        // row is absent (the backend pre-validated existence against the items model, so a miss is
        // a caller-contract violation and must roll the whole tx back rather than half-commit a
        // listing whose escrow was never taken). Static: the items SQL stays in this class, the
        // caller needs no instance plumbing inside its tx lambda.
        public static void DeleteUniqueForEscrow(SQLiteConnection conn, long userId, long itemId)
        {
            int affected = conn.Execute(
                "DELETE FROM items WHERE user_id = ? AND item_id = ?",
                userId, itemId);
            if (affected != 1)
            {
                throw new System.InvalidOperationException(
                    $"auction escrow delete matched {affected} rows for item_id {itemId}");
            }
        }

        // Seeds the New-Game starter inventory into the items table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Routing (ItemTypeEx): skip facility-type and crew-type (their own domains);
        // everything else — including vault-type Money/Exp (e.g. Gold) — is seeded.
        //   - stack (non-unique): ONE row per item_no, amount summed across default rows
        //     (matches the go server's IncItemGroupToDiff accumulation by item_no).
        //   - unique (Maseki..SeasonPass): Amount rows, each its own item_id, lv=0, opt='{}'
        //     (the go server's unique-opt machinery is intentionally not ported).
        //
        // item_id minter (Option A): next id = MAX(item_id)+1 for this save (1 for a fresh
        // save), incremented per inserted row. Unique per save (PK is (user_id, item_id));
        // deterministic for a fixed default set; id reuse after a future deletion is
        // acceptable under the casual-cheat single-player model and does not arise at New
        // Game (no deletions).
        public void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultItemRow> rows)
        {
            long nextItemId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);

            // Stack items accumulate by item_no into a single row (id, summed amount).
            var stackByNo = new Dictionary<int, (long ItemId, long Amount)>();
            bool seededUnique = false;

            foreach (CmsDefaultItemRow d in rows)
            {
                CmsItemRow ir = d.ItemNoRow;
                if (ir == null)
                {
                    // Mirror the go server's "No cms item" skip for an unresolved row.
                    continue;
                }
                if (!ItemTypeEx.BelongsInItemsTable(ir.ItemType))
                {
                    // Facility-type / crew-type land in their own domains. Crew-type rows
                    // ARE re-routed (LocalCrewDatabase.SeedDefaults consumes this same list
                    // on the same conn — go saveItemsBatch mirror). Facility-type default
                    // ITEMS have NO re-route yet: none exist in current CMS data, so nothing
                    // is dropped today, but one added later would be silently lost in localbackend
                    // until a SeedDefaultFacilitiesFromItems mirror is added. (The separate
                    // CmsDefaultFacility table IS seeded — a different path from
                    // facility-type default items.)
                    continue;
                }

                // Observability (NOT validation): warn when a default grant exceeds the item
                // cap. MaxAmount == 0 means unlimited (mirrors the go server GetItemMaxAmount).
                // The full ValidateDiff is deliberately not ported (trusted CMS data); this
                // only surfaces a misconfigured row — it still inserts.
                if (ir.MaxAmount != 0 && d.Amount > ir.MaxAmount)
                {
                    Debug.LogWarning(
                        $"[ItemSeed] default item_no {d.ItemNo} amount {d.Amount} " +
                        $"exceeds MaxAmount {ir.MaxAmount}");
                }

                if (ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    seededUnique = true;
                    for (int i = 0; i < d.Amount; i++)
                    {
                        conn.Execute(
                            "INSERT INTO items " +
                            "(user_id, item_id, item_no, amount, lv, opt) " +
                            "VALUES (?, ?, ?, ?, ?, '{}')",
                            userId,
                            nextItemId++,
                            d.ItemNo,
                            1L,
                            0);
                    }
                }
                else
                {
                    if (stackByNo.TryGetValue(d.ItemNo, out var existing))
                    {
                        stackByNo[d.ItemNo] = (existing.ItemId, existing.Amount + d.Amount);
                    }
                    else
                    {
                        stackByNo[d.ItemNo] = (nextItemId++, d.Amount);
                    }
                }
            }

            foreach (KeyValuePair<int, (long ItemId, long Amount)> kv in stackByNo)
            {
                conn.Execute(
                    "INSERT INTO items " +
                    "(user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, ?, ?, '{}')",
                    userId,
                    kv.Value.ItemId,
                    kv.Key,
                    kv.Value.Amount,
                    0);
            }

            // Observability: make the data-untested unique branch visible rather than silent
            // — no current CMS default item resolves to a unique type.
            if (!seededUnique)
            {
                Debug.Log(
                    "[ItemSeed] no unique-type default items — unique seed branch not " +
                    "exercised (Risk #5)");
            }
        }
    }

    // The facility/crew side-effects a GrantAttachments call routed OUT of the items table, for
    // the CALLER to consume post-commit (the localbackend event bridge — DispatchResponseEffects does
    // NOT run in localbackend). Filled inside the grant tx (collected, not published — publishing happens
    // after the tx commits, the mutate-after-commit rule). A grant with no facility/crew item
    // leaves both lists empty. The caller publishes one L2C.FacilityBuy per Facilities entry and
    // one L2C.CrewHire per CrewNos entry, and mirrors each into the facility/crew model.
    public sealed class GrantSideEffects
    {
        // Each facility minted by the grant (one entry per minted facility_id). The caller calls
        // LocalFacilityModel.AddBought(FacilityId, FacilityNo, Opt) per entry (the single id
        // source so model == DB) and publishes one L2C.FacilityBuy carrying its DTO.
        public List<GrantedFacility> Facilities { get; } = new List<GrantedFacility>();

        // Each crew_no NEWLY granted by the grant (an already-owned crew is excluded — it added
        // nothing). The caller mirrors each into the crew model (a plain crew_no entry, unassigned)
        // and publishes one L2C.CrewHire carrying its DTO.
        public List<int> CrewNos { get; } = new List<int>();
    }

    // One facility minted by a facility-type grant — the minted facility_id, the resolved
    // facility_no, and the initial opt (so the caller's model mirror + published DTO match the
    // DB row exactly, under the single minted id).
    public sealed class GrantedFacility
    {
        public long FacilityId { get; set; }

        public int FacilityNo { get; set; }

        public string Opt { get; set; }
    }
}
#endif
