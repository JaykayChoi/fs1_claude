---
paths:
  - "**/*.go"
---

# Go Server Coding Guide

> **Maintenance**: If Go server work changes these patterns or conventions (new DB patterns, error handling, API flow, lock order, time handling, etc.), update this file to match the actual server codebase.

## File Naming Style

Go source files: `snake_case` (lowercase + _ + lowercase)

## Coding Style

> CamelCase or camelCase is base

### Naming

| Element | Convention | Example |
|---------|-----------|---------|
| Interface | `i` or `I` + CamelCase | `iFoo`, `IFoo` |
| Enum (constants collection) | `e` or `E` + CamelCase | `eState` |
| All other types | `f` or `F` + CamelCase | `fPlayer` |
| Global variable | `g` or `G` + CamelCase | `gEnv` (omit G when grouped by package) |
| Global function/constant | CamelCase | `GetPlayer` |
| Local variable/function | camelCase | `playerCount` |
| Struct self-reference in member function | `this` | |

### Source File Layout

```go
package ...

import (
    ...
)

// type declarations
type ...

// const declarations
const ...

// global variable declarations
var ...

// main and exported(global) functions
func main() { ... }

// type member functions

// local functions
```

### Error

- Error string starts with lowercase letter
- Wrap with `%w`: `fmt.Errorf("cannot make directory: %w", err)`

### Logging

- Use zapper (JSON)
- Message starts with uppercase letter
- Keys: `CamelCase`
- Example: `zapper.Info("Cleanup app", "Name", gCtx.Name, "Runtime", elapsed)`

## Database Naming Style

### Tables

- Plural + snake_case: `accounts`, `heroes`, `found_monsters`
- Do NOT prefix with `user_` or `player_`

### Columns

- snake_case with suffix rules:
  - `_id` — used as Id in code
  - `_no` — CMS type
  - `_dt` — datetime
  - `_sec` — time duration as seconds
  - `_ms` — time duration as milliseconds

## API Coding Flow — CRITICAL

**Write APIs MUST follow this exact sequence:**

1. Read packet + validate
2. Read session + validate state (`session.Default(c)`)
3. **Build changes** (compute diff using in-memory state, e.g. `witem.IncItemGroupToDiff`)
4. **Save to DB** (`wdb.SaveInventory` etc.)
5. **Save to memory** (update `s.Store()` fields from the built changes)
6. **Send packet** (response)

Step 3 is optional and may be skipped when not needed.

**Why the memory save is not optional:**

`build changes` reads from in-memory Store state. If you save to DB but forget to update memory, the next API call in the same session will build its changes against stale memory — producing silent data-loss bugs.

Classic bug pattern: "Player buys item — DB has `gold -= 100`, `items += 1 potion`, but memory still shows old gold. Next API call computes 'can afford' from stale memory → gives another free purchase."

Read APIs (`status` endpoints) are the only exception: they just `load → cache in memory → respond`.

## Store & Cache Pattern

- `session.FSession` → `genv.FStore` (player's full game data cache)
- New Store fields must be **pointer** types (or slices/maps — nil-checkable)
- `status` API: if nil → load from DB, cache, return. If cached → return cache.
- Non-status APIs: if Store field is nil, return `CodeInvalidState` (client must call `status` first)
- **Every write API must mirror its DB change into `s.Store()` before responding.**

## Error Code Convention — specific reason, not generic invalid_state

`invalid_state` (`CodeInvalidState`, `handle:close` → the client toasts AND **quits the app**) is
ONLY for "the player's session / store-load state makes this impossible right now, or the state is
genuinely invalid/unexpected" — e.g. a non-status API called before `status` loaded the Store
(above), a `selector.RefreshVersion()` failure, an already-authorized session re-authorizing, or an
unreachable `switch` default. It is NEVER for a routine, recoverable validation rejection.

A normal rejection — a precondition the player can act on (facility not placed, no recipe set, no
crew, output uncollected, storage at max level, …) — MUST use a **specific reason code** with
`handle:toast`, so the player is told exactly why and the game keeps running (closing the app on a
production mis-click was the bug this convention prevents). Add the code to
`go/codegen/protopro/desc/error.yml` (append at the end — positional integers, never reorder) and
re-run codegen. The header comment on `invalid_state` in `error.yml` is the authority; mirror the
same specific codes in the localbackend `LocalXxxBackend` (`LOCALBACKEND.md`).

## RDB Locking Order — CRITICAL (deadlock prevention)

**Before writing ANY transaction code (`gDbe.NewBatch`) that touches multiple tables — verify the access order listed below.**

Current order:
1. **accounts**
2. **guests**
3. **apple_accounts**
4. **google_accounts**
5. **users**
6. nicknames
7. **vaults**
8. **items**
9. **mails**
10. **mail_pendings**
11. **facilities**
12. **crews**
13. **shipyards**
14. **ships**
15. **fleets**
16. **main_quests**
17. **play_tracks**
18. **crew_unhired_records**
19. **ports**
20. **guilds**
21. **guild_members**
22. **guild_applicants**
23. **guild_items**
24. **auctions**
25. **auction_sales**
26. **friends**
27. **friend_requests**
28. **friend_blocks**
29. **guestbooks**
30. **friend_give_daily**
31. **friend_daily**
32. **facility_help_boosts**
33. **guild_notices**

`crew_unhired_records`(18) is DELETEd in the crew/hire transaction, which acquires
`items(8) → crews(12) → main_quests(16) → crew_unhired_records(18)` — a valid ascending
subsequence (`play_tracks`(17) is deferred via `FlushDirty`, never acquired in that tx).
`ports`(19) is touched ALONE by the inn generator (single-table write, no multi-table
ordering concern), but is listed so any future same-tx write keeps order.

`shipyards`(13) sits between `crews`(12) and `ships`(14). The two shipyard transactions are
both valid ascending subsequences: fleet/buildShip acquires `items(8) → shipyards(13)` (a
material deduct is not a GetItem acquisition, so no `main_quests`), and fleet/getShip acquires
`shipyards(13) → ships(14)` (creating a ship is not an item grant, so no `main_quests`). The
`crews`/`ships` placement is REQUIRED and the alternative between `ships`/`fleets` is REJECTED:
there, getShip's `shipyards → ships` would become descending and DEADLOCK. No shipyard tx
touches `facilities`/`crews`, and no facility/crew tx touches `shipyards`, so the insertion
adds no opposite-order acquisition.

`fleets` sits after `ships` and before `main_quests`. This keeps `facilities`(11) strictly
before `fleets`(15), so a transaction that touches both (the facility-consume-from-cargo saves)
acquires `items → facilities → fleets → main_quests`, and `SaveTradeBuy`'s `items → fleets →
main_quests` (no facilities) is a valid subsequence of it — both agree, no opposite-order
acquisition is possible.

`guilds`(20), `guild_members`(21), `guild_applicants`(22), and `guild_items`(23) sit after
`ports`(19) and before `auctions`(24). `guild_id` is minted BEFORE the transaction via
`wguild.GenId()` (a 64-bit sqflake, mirroring how `wauction.GenId()` mints `auctions.id` pre-tx),
so `users.guild_id` can be written FIRST and every guild composite is users-first ascending — no
composite ever needs guilds-before-users. The canonical order is `users(5) → items(8) →
guilds(20) → guild_members(21) → guild_applicants(22) → guild_items(23)`; each mutation acquires a
subsequence of it (create `users → items → guilds → guild_members`; join/approve/leave/kick
`users → guilds → guild_members`; disband `users → guilds → guild_members → guild_applicants`).
Storage lives at `guild_items`(23) AFTER `guilds`(20), but neither storage tx touches the `guilds`
table: deposit acquires `items(8) → guild_items(23)`, and withdraw (a Goods grant) acquires
`users(5) → items(8) → main_quests(16) → guild_items(23)`. There is NO `guilds` FOR UPDATE — FS1's
batch model cannot lock-and-read a row inside a batch — so the distinct-slot cap is only a
handler-side count pre-check before the tx, the same accepted mild count-race as the member/vice
caps and the auction domain (a shared vault means two members adding two new item_nos can both pass
the pre-check, a cosmetic over-by-one, not state corruption). The `guild_items` decrement carries an
`amount >= ?` conditional guard as the concurrency backstop (a lost race matches 0 rows and rolls
the whole tx back).

`auctions`(24) and `auction_sales`(25) are LAST by design: every auction transaction touches
its value tables first and the auction rows last — register `vaults(7) → items(8) → auctions`,
buy `vaults(7) → mails(9) → auctions DELETE(24) → auction_sales INSERT(25)` (item delivery is
mail-borne: buy/cancel INSERT a delivery mail instead of granting items, so those two chains
never touch items/main_quests — acquisition semantics run at mail receive), cancel `mails(9) →
auctions DELETE`, receiveProceeds `vaults → main_quests(16) → auction_sales UPDATE(25)`,
reregister `vaults → auctions UPDATE` — all ascending subsequences.
The two tables are the uwo-style hot/cold split: `auctions` holds ACTIVE listings only (row
existence == listed; bounded by users × max slots because buy MOVES the row), `auction_sales`
is the cold sold→done archive. The buy concurrency guard is therefore the conditional
`DELETE FROM auctions WHERE id=? AND bidder_user_id=0` (ModifySingle) — a lost race matches 0
rows, fails the batch, and rolls the whole tx (including the archive INSERT) back. Do NOT
"improve" this into a SELECT … FOR UPDATE on `auctions` at the START of the tx — locking
auctions before vaults/items is a descending acquisition and can deadlock against every other
auction tx.

`friends`(26) through `facility_help_boosts`(32) are the friend (친구) domain, appended after
`auction_sales`(25) with one rank per table. The `friend_help` transaction acquires the ascending
subsequence `items(8) → main_quests(16) → friends(26) → friend_give_daily(30) → friend_daily(31) →
facility_help_boosts(32)`: it grants the helper `ItemNo(4)`(하트, money type) through the standard
item-diff + GetItem `main_quests` track-diff pipeline, bumps `friends.intimacy` on BOTH edges,
increments the give/receive daily counters, and upserts the boost. It does NOT lock
`facilities`(11) — the boost lives in the `facility_help_boosts` SIDE TABLE, written only here, so a
cross-user help never clobbers the owner's concurrent facility write. The SEPARATE settlement
transaction is what locks `facilities`(11) and merely READS `facility_help_boosts`(32) (a read needs
no lock-order slot but the rank is fixed so any future same-tx write stays ascending). `friends`
holds two symmetric rows per friendship (A→B, B→A); recommend/search/visit/help/guestbook all filter
`server_id` and test `friend_blocks` both directions.

When adding a new table: add it to the order list in this file first, then write the transaction code.

### Session-level lock

The handler in `session.go` for APIs in `/secure` locks `session.FSession` for the entire API duration.

## Storage Capacity Gate — STANDING RULE

Settlement storage caps how many Goods a user can hold. The gate lives **inside
`witem.ValidateOptionalDiff`**, so every API that validates its item diff is covered
automatically (semantics and edge cases: `world/witem/storage.go`).

- **Never add per-route capacity checks** — a new Goods-granting API is covered as long
  as it follows the API Coding Flow (build diff → `ValidateDiff` → save → memory).
- **Never discard the `ValidateDiff`/`ValidateOptionalDiff` return value.**
- Mail receiveAll is a per-mail loop: each successful mail builds + commits its OWN
  trackDiff in its OWN per-mail transaction (see the GetItem rule below).

## users.level Write-Only Shadow (Part D) — STANDING RULE

`users.level` is a **write-only shadow** of the Exp-derived user level: gameplay still
derives level from the Exp vault item (`witem.MeetsUserLevel` reads the live amount), and
nothing reads `users.level` back into memory. The column exists only so the value is
queryable out-of-band.

Detection is **centralized** in `witem.UserLevelDeltaFromDiff(inven, diff)` — Exp only ever
enters by folding `cms.ExpItemNo` into an item-diff, so one detector at the diff layer covers
every grant site. The **write** threads per route: the detector's `newLevel` is passed as a
nil-safe `*int32` into the route's tx-owning `wdb.Save*`, where `appendUserLevelUpdate`
UPDATEs `users.level` FIRST in the batch (users rank 5).

- **BINDING:** any new `witem.IncItemGroupToDiff` site that can fold `cms.ExpItemNo` MUST call
  `witem.UserLevelDeltaFromDiff` (PRE-`ApplyToInventory`, so it reads the OLD Exp total) and
  thread the result into its `Save*`. Skipping it silently drifts `users.level`.
- The post-commit `world.go` `FItemApplyListener.OnAction` Exp branch CANNOT host the write
  (it runs after the tx commits) — it carries only a pointer comment to this rule.
- **Currently wired sites:** facility settlement (`route/facility/get_produced_items.go`,
  `get_all_produced_items.go`), the cheat item grant (`route/cheat/cheat.go`), and mail
  attachment receive (`route/mail/mail_receive.go`, `mail_receive_all.go` — `wmail.ResolveAttachment`
  applies no `ItemType` filter, so an attachment CAN carry `cms.ExpItemNo`; `receiveAll`'s
  per-mail loop detects and writes per mail, mirroring its per-mail `trackDiff`). Any site that
  builds an item diff via `IncItemGroupToDiff` WITHOUT wiring the detector is a real gap —
  find such sites by grepping `IncItemGroupToDiff` call sites and checking each against this list.

## GetItem Accumulation — STANDING RULE (single transaction)

**Every item-acquisition write API MUST accumulate its granted items into a GetItem track
diff and commit that diff in the API's SINGLE transaction** — with exactly two intentional
exemptions:

- `default~` grants (defaultItem/defaultFacility at user creation), and
- **track reward self-grants** (`/track/mainquest/reward` granting its RewardItemNos):
  a quest reward feeding quest progress is circular, and japchae's guide-quest reward
  likewise did not accumulate. If a main quest's reward ItemNo ever equals another GetItem
  quest's ConditionValue1, revisit this exemption deliberately — do not "fix" it by
  accumulating without design review.

### How it works — one tx, no second write

There is NO separate post-commit hook function. Each acquisition route does, in order:

1. Build the diff locally: `trackDiff := genv.NewTrackDiff()`, then loop EVERY granted item
   calling `wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, amount, int(itemNo), 0, trackDiff)`.
   A multi-item grant within ONE transaction (e.g. a multi-product facility collect) aggregates
   ALL its items into the ONE `trackDiff` before committing — `AccumulateToDiff` continues the
   running count within the same diff. (Exception: `mail receiveAll` is a per-mail loop — N
   transactions — so it builds a FRESH per-mail `trackDiff` each iteration and commits it in that
   mail's own tx; never a separate post-commit trackdiff tx. See `route/mail/mail_receive_all.go`.)
2. Pass `trackDiff` into the route's EXISTING `wdb.Save*` as its one nil-safe
   `trackDiff *genv.FTrackDiff` parameter. That Save appends `saveTrackDiffBatch(userId,
   trackDiff, batch)` AFTER its domain (item/facility/mail) writes, before `batch.End()`, so the
   `main_quests` row commits in the SAME transaction as the grant. Non-acquisition callers pass
   `nil` (no-op). There are NO `*WithTrackDiff` variants — one additive param per Save.
3. After the tx commits, apply to memory once: `wtrack.ApplyTrackDiff(s, trackDiff)`.
4. Attach to the response ONLY when something changed: `if trackDiff.HasChange() {
   resp.TrackDiff = genv.ToProtoTrackDiff(trackDiff) }`. A no-change diff is left off the wire
   so the client skips it; the client consumes a present TrackDiff with no `status` re-fetch.

### Atomicity asymmetry — main_quests in-tx, play_tracks deferred

`saveTrackDiffBatch` writes the **`main_quests`** row only, so only the quest-progress row is
durable-atomic with the grant. **`play_tracks` is intentionally NOT written in the API tx** — it
is deferred via `FTrack.FlushDirty` at session-cycle flush / logout (play_tracks is non-economy
progress telemetry, lock rank 15). A crash between commit and the deferred flush can lose
play-track accumulation; this is pre-existing and intentional — do not "fix" it by writing
play_tracks in the tx.

### Invariant — callers are always Track-loaded

Every acquisition mutation is behind the `ValidateStoreComplete` gate (Track latches loaded at
`track/status`, the last login-sweep step), so `Store().Track` is ALWAYS loaded at these sites.
There is no "Track unloaded → buffer it" path and no `PendingTrackDiffs` mechanism.

Current acquisition sites are discoverable — grep `wtrack.AccumulateToDiff`, the hook every
acquisition route calls. Each site's per-route keying/timing (which ItemNo it keys on, the
PRE-mutation count it snapshots, etc.) lives in that handler's header comment, not here.

One structural exception worth stating in the rule itself: **`mail receiveAll` is a per-mail loop
(N transactions)** — it commits a fresh `trackDiff` in each mail's OWN tx rather than one combined
tx, so a single over-capacity mail can't block the batch. Details in `route/mail/mail_receive_all.go`.

Future acquisition sites not yet ported from `reference/old_japchae_go` (comeback rebate, shop buy,
checkin rewards) will each need this hook when added.

## DB Functions (affected rows)

MySQL used by the server: `clientFoundRows=true` is set, so update queries report matched rows.

- `ModifySingle` — expect exactly 1 row updated
- `ModifyN(n)` — expect exactly n rows (pass length of items)
- `Modify` — don't care about affected rows (use for tests / cleanup)

Prefer `ModifySingle` and `Modify` over raw queries — prevents accidental mass-update disasters.

**`INSERT INTO ... ON DUPLICATE KEY`**: use `ModifyN` (1 = inserted, 2 = updated, 0 = no change — but with `CLIENT_FOUND_ROWS`, 0 becomes 1).

## Time

All time values stored and handled in **local time zone of the server** including the database (`loc=Local` in DSN). Currently `Asia/Seoul`.

### Three-layer naming convention — do NOT mix them up

| Layer | Suffix | Example | Notes |
|-------|--------|---------|-------|
| DB column | `_dt` | `end_dt`, `created_dt` | DATETIME, server/DB local tz |
| Go struct field | `XxxTime` (`time.Time`) | `EndTime`, `CreatedTime` | In-memory runtime type |
| Proto / client-facing | `_unix_sec` or `_um` | `end_unix_sec`, `reset_um` | Unix epoch seconds or millis |

- **Never use `_dt` in proto yaml** — client communication is always Unix epoch
- **DB DATETIME NULL** → scan into `sql.NullTime`, convert via `dbe.ToTime(&nt)`. NULL → `time.Time{}` (zero value)
- **Do not add a separate `HasXxx bool` flag** — use `t.IsZero()` to detect NULL/unset state
- **Saving a zero time as NULL**: use `interface{}`; if `!t.IsZero()` pass the time, else pass `nil`
- **Use `dbe.UnixSecNow()`** instead of `time.Now()` when inserting current time into DATETIME(0) — avoids off-by-one second from Go's rounding vs truncation

### Duration/interval suffixes

- Packet: `_sec` (seconds) or `_ms` (milliseconds)
- Go: `time.Duration`

### Example pattern

```go
// in-memory (genv)
type FFacilityItem struct {
    EndTime time.Time // zero == DB NULL
}

// DB load — column is `end_dt`
var endDt sql.NullTime
rows.Scan(..., &endDt, ...)
item.EndTime = dbe.ToTime(&endDt)

// DB save — column is `end_dt`
var endDt any
if !f.EndTime.IsZero() { endDt = f.EndTime } else { endDt = nil }
builder.AddValues(..., endDt, ...)

// Proto mapping — field is `end_unix_sec` (NEVER `end_dt`)
endUnixSec := cms.FI64Id(0)
if !f.EndTime.IsZero() { endUnixSec = cms.FI64Id(f.EndTime.Unix()) }
return co.FFacility{ ..., EndUnixSec: endUnixSec }
```

---

## CmsEx Rule — No Raw CMS Array Loops

**Never iterate a CMS `XxxArr` slice to find a row by a non-primary field.** Instead, add a derived map to `go/cms/ex.go` and use that.

### Correct pattern

```go
// ex.go defines: var EnumTextByEnum map[string][]string
texts, ok := cms.EnumTextByEnum["EConstructCategory"]
```

### Wrong pattern (do not do this)

```go
// O(n) scan — forbidden
for _, row := range cms.EnumTextArr {
    if row.Enum == "EConstructCategory" {
        texts = row.Texts
        break
    }
}
```

### How to add a new derived container

1. Add a package-level `var` in `go/cms/ex.go`
2. Add a `loadXxx()` function that populates it from `XxxArr` after `loadCms()` runs
3. Call `loadXxx()` from `postLoad()`
4. Use the map at callsites — never the array

---

## Pub/Sub Channel Key Convention — node-id keys only

Redis pub/sub channel keys MUST contain only **node ids** (lobbyd/pushd node id), never
`user_id` or `account_id`. Per-user / per-account routing happens via an **in-memory map**
inside the owning node, not via a per-entity channel (which would force O(users) subscriptions
and constant subscribe/unsubscribe churn). Node-id keys keep subscriptions O(nodes); the node
holds an in-memory `userId→session` (or `accountId→waiter`) map and routes the payload itself.

The two sanctioned patterns:

- **Dup-login kick (lobbyd↔lobbyd)** — UWO style. Per-node channel `lobbyd:kick:{nodeId}`; each
  node subscribes only its own channel; payload carries `accountId` + a `type` (req/ack); an
  in-memory `pendingKicks` map (`accountId→ack-waiter`) routes the ack. No `kick:confirmed:{accountId}`
  channel, no nonce. See `go/lobbyd/session/kick_subscriber.go`.
- **pushd per-user notify / game events** — japchae style (`reference/old_japchae/go/pushd`).
  NO per-user pub/sub at all. lobbyd RPCs the **owning pushd** (resolved via the user's
  `last_pushd_id` → `notifier.resolvePushdAddrByNodeId`) at its HTTP endpoint (e.g.
  `/personalMsg`); the pushd delivers via its in-memory `getSessionByUserId` map. Do NOT use
  `notify:user:{userId}` / `game:user:{userId}` pub/sub channels.

**Chat / broadcast channels are a different category** — `chat:guild:{guildId}`,
`chat:global:server:{serverId}`, `system:server:{serverId}` are audience-scoped (multi-recipient,
not a single user), so they do NOT follow the per-user rule and may remain entity-keyed.

## Redis Key Namespace

One line per key family — see the symbol that builds each key for the exact format:

- `tradePricePercents:{serverId}:{portNo}` (`genv.tradePricePercentsKey`) — per-port per-goods price percent hash
- `tradePricePercentLastAdvanced` (`genv.tradePricePercentLastAdvancedKey`) — realmd mean-reversion advance stamp, one field per serverId
- `tradeTaxPermille:{serverId}` (`genv.tradeTaxPermilleKey`) — per-port 총독 tax rate, one field per portNo
- `townCommerce:{serverId}:{portNo}` (`genv.townCommerceKey`) — town commerce level/exp hash
- `tradeBought:{serverId}:{userId}:{portNo}` (`genv.tradeBoughtKey`) — per-user per-port bought state
- `tradeEvents:{serverId}:{portNo}` (`genv.tradeEventsKey`) — per-port active trade events, one field per goodsNo
- `townInvestAccum:{serverId}:{userId}` (`genv.townInvestAccumKey`) — per-user investment accumulator, one field per portNo
- `townExpDecayLastAdvanced` (`genv.townExpDecayLastAdvancedKey`) — realmd commerce-exp decay advance stamp, one field per serverId
- `auction:products:{id}` (`wauction.productKey`) — one hash per active listing (the browse-index payload; soft cache, rebuildable from MySQL)
- `auction:scores:{serverId}:{category}:recent` / `...:price` (`wauction.recentKey` / `wauction.priceKey`) — the browse-index ZSETs (member = listing id as a STRING — sqflake ids exceed Lua's 2^53 double range)
- `auction:salePrices:{serverId}:{category}:{productNo}:{day}` (`wauction.salePriceKey`) — 시세 per-day sale-price bucket hash `{count,sum,min,max}`, written best-effort at buy, TTL (window+2) days (wauction/saleprice.go)
- `live:lobbyd:*`, `live:pushd:*`, `live:pushd-notify:*` — node liveness registry

The living inventory of every key family (used for integration-test cleanup) is the `patterns`
slice in `go/integration/harness/cleanup.go` (`FS1-CLEANUP` marker) — check there for the current
set rather than trusting this list to stay exhaustive.

---

# Adapted Folder Structure

5 folders that have been adapted for the FS1 project.

## Inter-Folder Dependencies

```
codegen/ ──generates──> cms/*_gen.go, proto/*_gen.go
    │
    └── schema/  (YAML schema definitions)
         ├── CMS Schema → cms/ code generation
         └── Proto Schema → proto/ code generation

cmstool/ ──uses──> codegen/schema, codegen/option
    │
    └── Excel → CSV conversion and validation

runner/ ──uses──> common/*, AWS SDK, Fyne UI
```

## 1. cms/ — Design Data Runtime Package

Runtime data layer that loads design data from CSV files and provides them as in-memory Map/Slice.

| File | Role |
|------|------|
| `cms.go` | `Init(csvPath, locale)` entry point, CSV loading (reflection-based) |
| `csvdec/csvdec.go` | CSV row iterator, field mapping via struct tags (`field:"Name"`) |
| `csvdec/decode.go` | Type-specific decoders (primitive types) |
| `vector.go` | Vector utilities |
| `*_gen.go` (5) | Files generated by codegen: cms_gen, cmstype_gen, const_gen, enum_gen, id_gen |

**Core Interface:** `ICmsTable` — CSV row ↔ struct mapping

## 2. cmstool/ — CMS Excel→CSV Export Tool

CLI tool that reads CMS data from Excel workbooks, validates against schema, and exports to server/client CSV.

| File | Role |
|------|------|
| `cmstool.go` | CLI entry point (flags: env, filter, file, output) |
| `internal/exporter.go` | Export orchestration (per-sheet processing, UTF-8 BOM) |
| `internal/validator.go` | Sheet ↔ schema validation |
| `internal/helper.go` | Utility functions |

**Config Paths:** `cms.sourcePath`, `cms.serverPath`, `cms.clientPath`, `cms.unityDestPath`, etc.

## 3. codegen/ — Code Generator

Core tool that reads YAML schemas and generates Go/C# code. Handles both CMS and Protocol pipelines.

```
codegen/
├── codegen.go              # CLI (flags: env, output, target)
├── option/                 # Output/target selection (all/golang/unity, all/cms/proto)
├── cmspro/                 # CMS code generation
│   ├── pro.go, golang.go, unity.go, unity_asset.go
│   └── *.tmpl (13)        # Go/C# templates
├── protopro/               # Protocol code generation
│   ├── pro.go, golang.go, unity.go
│   └── template/*.tmpl (4)
└── schema/
    ├── schema.go            # CMS schema: Enum, Field, Struct, Id, Ref definitions
    ├── decode.go            # YAML parsing
    ├── util/util.go         # Type check/mapping
    └── proto/proto.go       # Protocol schema: Struct, Field, Type definitions
```

**CMS Field Types:** Normal, Id, Ref (Foreign Key / Field Reference / Back Reference)
**Protocol Field Types:** Primitive, Array, Set, Table, Enum, Cms, Error
**Type Mapping:** `int32`→`int`, `time.Time`→`DateTime`, `FVector`→`Vector3`

## 4. proto/ — Protocol Definitions (Auto-Generated)

Network protocol message definitions generated by codegen from YAML schemas.

| Directory | Direction | Description |
|-----------|-----------|-------------|
| `co/` | — | Common structs |
| `c2l/` | Client → Lobby | Client→Lobby messages |
| `l2c/` | Lobby → Client | Lobby→Client messages |
| `c2p/`, `c2pf/` | Client → Push | Client→Push |
| `p2c/`, `pf2c/` | Push → Client | Push→Client |
| `l2g/` | Lobby → Game | Lobby→Game |
| `g2l/` | Game → Lobby | Game→Lobby |
| `c2e/`, `e2c/` | Client ↔ Gatewayd | Client↔Gatewayd (proto package retains historical `e` from `etcd`; service renamed to `gatewayd`) |
| `e2g/`, `g2e/` | Gatewayd ↔ Game | Gatewayd↔Game (proto package retains historical `e`) |
| `l2p/`, `p2l/` | Lobby ↔ Push | Lobby↔Push |

**Naming:** `F` prefix structs (e.g., `FClient`, `FServer`, `FPacket`)

## 5. runner/ — Execution/Operations Desktop Tool

GUI (Fyne) + CLI application supporting process management, Git operations, and AWS EC2 operations.

```
runner/
├── runner.go           # CLI (flags: aws, cmd, profile, region, ec2, type...)
├── ui/                 # Fyne GUI (tabs: Run, Zenga, Unlock)
│   ├── main.go         # Main window (tab interface)
│   ├── run.go          # Command/script execution
│   ├── zenga.go        # Game service operations
│   ├── unlock.go       # Git LFS file unlock
│   ├── theme.go        # Custom theme
│   └── *_dialog.go     # Dialogs (3)
├── aws/aws.go          # EC2 List/Start/Stop/Modify, Route53 UPSERT
├── process/process.go  # Process spawn and management
├── gconf/gconf.go      # Configuration management
├── gitop/gitop.go      # Git command execution
├── resource/           # Embedded resources (icons)
└── yml/yml.go          # YAML handling
```

**External Dependencies:** Fyne (UI), AWS SDK v2 (EC2/Route53)

## Common External Dependencies

| Package | Purpose | Used By |
|---------|---------|---------|
| `common/app` | App initialization/cleanup | cmstool, codegen, runner |
| `common/zapper` | Logging | All |
| `common/config` | Configuration management (Viper) | cmstool, codegen, runner |
| `common/xlsx` | Excel processing | cmstool, codegen |
| `strcase` | Naming conversion | codegen, cmstool |
