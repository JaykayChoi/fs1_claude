# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. (For cross-cutting deferred tasks bound to
trigger conditions — "before live launch", "before implementing X" — see `TODO.md` instead.)


---

## Crew assignment (ships table / DefaultShip seeding / facility+fleet assignCrew)

Crew-assignment re-homing established by the user-authored RDB migration
`go/mig/migrations/20260607235416-create-ships-table.sql`: `facilities.assigned_crew_no` is
DROPPED; `crews.assigned_id` (BIGINT: facility_id OR ship_id, 0=unassigned) +
`crews.ship_cabin_idx` (TINYINT) are ADDED; a `ships` table (user_id, ship_id BIGINT, ship_no,
fleet_idx) is created. Six components, each implemented identically in go lobbyd AND Unity
localbackend: ① DefaultShip seeding at user setup, ② crew-assign data model (`co.crew.assigned_id`
on the wire; `co.facility.assigned_crew_no` + new `co.ship.assigned_crew_nos` as derived
memory-only views), ③ `fleet/status` gains top-level `ships: array.co.ship`, ④ `facility/assignCrew`
API, ⑤ `fleet/assignCrew` API, ⑥ cleanup of every reader/writer of the dropped column. Client
stores updated (map containers); **no UI work**.

- **Status:** deep-interview PASSED (ambiguity 12%) → consensus plan **APPROVED** (Planner →
  Architect SOUND-WITH-CHANGES → Critic REVISE → fixes → APPROVED). Nothing implemented — awaiting
  explicit execution approval.
- **Spec (binding; goal/constraints/non-goals/AC/ontology + full interview transcript):**
  `.omc/specs/deep-interview-ship-crew-assign.md`
- **Plan (phases 0–5 + parity matrix + RALPLAN-DR + ADR + consensus changelog):**
  `.omc/plans/ship-crew-assign-impl.md`
- **Supporting artifacts:** `.omc/state/di-ship-crew-go-explore.md` (go ground truth),
  `.omc/state/di-ship-crew-unity-explore.md` (Unity ground truth),
  `.omc/state/ship-crew-assign-architect-review.md`, `.omc/state/ship-crew-assign-critic-review.md`
- **Execution entry:** read spec + plan + both explore reports, then plan phases 1→5 in order.
  Verification commands in plan Phase 5.
- **Recommended execution mode: `ralph`** (sequential verification loop — NOT team/autopilot).
  Rationale: hard serial gates (U1 → Phase 1 codegen → everything; generated types gate all
  compilation), go↔localbackend parity is tightly coupled (build go first, then mirror offline —
  parallel agents on the two halves drift on validation order/reject codes), the Unity editor is a
  single resource (runners must serialize), and the plan's Phase 5 exit criteria fit ralph's
  iterate-until-verified loop. ralph's internal ultrawork parallelizes safe spans (e.g. go
  wdb/genv/route files). Launch in a fresh session with:
  `/oh-my-claudecode:ralph .omc/plans/ship-crew-assign-impl.md 플랜대로 구현 — 시작 전에 이
  backlog 섹션(.claude/memory/DEVELOPMENT_BACKLOG.md "Crew assignment")을 읽을 것.`

### ⚠ Critical override (the one trap)

**`ship_cabin_idx` is 1-BASED; cabin 1 = the captain's cabin.** `fleet/assignCrew` with
`crew_nos=[3,7,1]` writes crew 3 → cabin 1 (captain), crew 7 → 2, crew 1 → 3 (`crew_nos[i] →
ship_cabin_idx = i+1`). `0` = not on any ship (facility-assigned or unassigned). Roster
reconstruction: crews where `assigned_id == ship_id` ORDER BY `ship_cabin_idx` ASC. The go explore
report says "idx 0 = captain" in several places — **that is WRONG**; spec/plan override it.

### Settled decisions — do NOT re-interview (deep interview, 3 rounds + topology round)

| Topic | Decision |
|---|---|
| Source of truth | `crews.assigned_id` (+`ship_cabin_idx`) is the ONLY persisted assignment state; `co.facility.assigned_crew_no` + `co.ship.assigned_crew_nos` are derived memory-only, rebuilt from the crew map, never written to DB |
| Semantics | Declarative last-write-wins **full replace + auto-move**: `crew_nos` is the ship's new whole roster; absent members → 0/0; crews on another ship are pulled automatically; empty array clears roster; facility `crew_no=0` unassigns; occupied target facility auto-unassigns its previous crew |
| Type partition | `ECrewAssignType [ship, facility]` (enum.yml:3-4) partitions crews — fleet/assignCrew only ever displaces from other SHIPS; facility only from other facilities |
| Validations (both APIs, both backends, same reject codes) | crew exists; crew_assign_type matches API; target exists/owned; `len(crew_nos) ≤ cms.Ship.MaxAssignableCrew`; duplicate crew_no in array → error; facility must be in `crew.assignable_facilities` **UNLESS that array is empty = ANY facility allowed (wildcard)** |
| Response shapes | `facility_assign_crew {facilities: array.co.facility, crews: array.co.crew}`; `fleet_assign_crew {ships: array.co.ship, crews: array.co.crew}` — every affected entity included (duplicated info accepted deliberately for client convenience) |
| fleet/status | top-level `ships: array.co.ship` (flat, NOT nested in co.fleet) |
| co.ship | `{id (cms.ship_id), no (cms.ship_no), fleet_idx, assigned_crew_nos: array.cms.crew_no}` |
| co.crew | gains `assigned_id` ONLY (typed **`cms.ui64_id`** — uint64, same width as facility/ship ids; NOT `i64_id`); cabin idx is NOT on the wire (order travels via co.ship array) |
| Endpoints | `POST /secure/facility/assignCrew` `{facility_id, crew_no}`; `POST /secure/fleet/assignCrew` `{ship_id, crew_nos}` (user later said "ship/assignCrew"/"assigned_crew_nos" informally — locked names are these) |
| Seeding | `giveDefaultShips` after `giveDefaultFleets`; ship_id minted like facility_id (new `wship.GenId()` sqflake); fleet_idx from CMS DefaultShip; idempotent (`CountShips>0`); **NO crew assignment at signup** (user deliberately removed `default_ship.assigned_crew_nos` from CMS schema) |
| Derived-field load order | `RebuildDerivedAssignments(store)` is the SINGLE sanctioned helper; its contract INCLUDES force-loading the crew store; called by facility/status, fleet/status, AND keep. Offline mirror has the same contract (force-loads crew rows if model unloaded; never relies on `ILocalStatusLoader` Order) |
| Keep interaction (architect F1) | facility keep MUST (a) run the rebuild first (else it can't know which crew to clear), (b) clear the crew's assignment **in the SAME `gDbe.NewBatch()`** as the facilities UPDATE (lock order facilities→crews); `wdb.KeepFacility` signature takes the crew_no. Offline: same SQLite tx. Closes the facility-delete dangling-id chain (kept → item-Dec DELETE) |
| Offline column drop | offline SQLite `facilities.assigned_crew_no` is dropped for parity (12-step rebuild migration) |
| Offline Secure* | `assigned_id`/`ship_cabin_idx` are PLAIN fields (pointer/slot, not amount/cap/level; target independently validated; matches crew model's "wraps nothing" contract + facility precedent) |
| Client containers | `FacilityStore` → `Dictionary<FacilityId, Facility>` (assignCrew handler upserts EVERY response entry; single-entry handlers route through same upsert); new `ShipStore` (map by ship id); `CrewStore` ingests both assignCrew packets (upsert by No) in addition to `CrewStatus` full-replace |
| Parity check semantics | STRUCTURAL/SEMANTIC, not byte equality — instance ids differ by construction (sqflake online vs `MAX(id)+1` offline) |
| Accepted consequences | every assignment-showing emission forever owes a derived rebuild (single-helper discipline + call-order tests); cabin-index gaps if an assigned crew item is deleted (first-by-index stays captain); offline has no crew-Dec path today (documented asymmetry) |

### Verified code anchors (all confirmed in source; details in the two explore reports)

**go server:**
- Seeding chain: `route/auth/defaults.go:19-30` `giveDefaults` (items→facilities→fleets→mails);
  `giveDefaultFacilities` :65-117 (the template: `wfacility.GenId()`, `wdb.CountFacilities` guard);
  `wfacility/facility.go:13-21` Init/GenId sqflake (mirror as `wship`). Crews have NO seed — rows
  arrive via crew-type items (`saveCrewsBatch` `wdb/crew.go:48-87`, new columns default 0, unchanged).
- `wdb/crew.go:16-40` `LoadCrew` — must add `assigned_id, ship_cabin_idx` to SELECT+scan. NEW
  `SaveCrewAssignments` lives in crew.go: ALL per-crew UPDATEs in ONE `gDbe.NewBatch()`.
- `wdb/facility.go` dropped-column break sites (remove): LoadFacility :19,:41; SaveFacilities
  :81,:98; SaveFacilityBuy :169,:174; saveFacilitiesBatch :238-239,:271,:279; KeepFacility :135.
  RETAIN (derived by design): `genv.FFacilityItem.AssignedCrewNo`, `co.facility.assigned_crew_no`
  (co.yml:119), `toProtoFacility` mapping (route facility.go:73), handleKeep memory zeroing (:121).
- API flow template: `route/facility/facility.go` `handleMove` :129-192 (bind → validate → store →
  DB → memory mirror → respond); `handleKeep` :78-127; reject codes via `rtutil`
  (InvalidParam/InvalidState/General). Routes register in each domain's `Route(secure)`.
- `route/fleet/fleet.go`: Route :34-39, `handleStatus` :44-80 (lazy `wdb.LoadFleet` +
  repairStuckPositions), `toProtoFleets` :445-451. `route/crew/crew.go`: `/crew/status` only,
  `toProtoCrews` :42-48 (add AssignedId). `genv/crew.go:6-8` `FCrewItem{No}` (add fields);
  `genv/store.go:266-267` FStore.Facility/.Crew (add .Ship).
- Codegen: `id.yml` has NO `ship` entry (add `ship: uint64` → `cms.FShipId`); `ui64: uint64` exists
  :20-22 (`cms.FUi64Id`). Descriptors `go/codegen/protopro/desc/{co,c2l,l2c}.yml`: crew struct
  co.yml:123-125, facility :99-122, fleet_status l2c.yml:334-337. Array syntax: `array.cms.<type>` /
  `array.co.<struct>`. Run: `cd go/codegen && go build -o codegen.exe . && ./codegen.exe -target=all
  -output=all`. STALE outputs that the re-run fixes: `cms_gen.go:140-142` + `Cms.cs:156-178`
  (`AssignedCrewNos` remnants).
- RDB lock order (GO_RULE.md): add `ships` near facilities(11)/crews(12) BEFORE writing any ships tx.

**localbackend / client:**
- `LocalCrewBackend.cs:27` privately `new`s `LocalCrewModel` → promote the MODEL (not the backend)
  to DI singleton; inject into crew/facility/fleet backends; `RunBootDiSmoke` asserts the crew model
  reference-equality. Backend stays load-only `ILocalStatusLoader` (Order 2); assignCrew authorities
  are `LocalFacilityBackend`/`LocalFleetBackend` (cross-domain same-tx template:
  `LocalFacilityBackend.BuyAsync` item-spend via `itemDb.DeductStack`, `LocalFacilityDatabase.cs:215`).
- Offline SQLite (SQLITE_SCHEMA.md): crews has NO assigned_id/ship_cabin_idx; facilities STILL HAS
  `assigned_crew_no`; NO ships table. → `Migration_0005` (crews +2 cols, CREATE ships) +
  `Migration_0006` (facilities 12-step rebuild drop), registered in `SaveMigrations.cs` (currently 4).
- Seeding: `LocalSaveDatabase.CreateNewSaveAsync` :429-433 composite tx (5 `SeedDefaults` calls; NO
  defaultShipRows param yet — add + plumb from `LocalSaveBackend` via `ICmsProvider`). Offline ids =
  `MAX(id)+1`. Old-column strips: `FacilityRowMapper` :73-74,:121; load SELECT
  `LocalFacilityDatabase.cs:132-136`; `KeepFacilityAsync` zeroing :170-174.
- Client: DTOs in `Network/Co_gen.cs` (Facility HAS AssignedCrewNo; Crew has No only; NO Ship DTO) —
  fixed by codegen. Routes `NetworkConfig.cs:95-105`; Req* methods `LobbyClient.cs` (:107 facility,
  :163 crew, :175 fleet). Stores in `Models/`: FacilityStore List+single-entry today; CrewStore
  subscribes CrewStatus only; NO ShipStore. DI `ProjectLifetimeScope.cs` (stores :460-466, eager
  :1009-1017; models :688/:717). Path root: `FS1/Assets/Scripts/`.
- Test harness: Editor/Diagnostics `[MenuItem]` runners via `unity-cli menu "FS1/Test/Run Xxx Tests"
  --ignore-version-mismatch`; harness rules (DrainAndResetPoolAsync, one at a time, RunBootDiSmoke
  last in play mode). Existing: RunLocalCrewLoadTests (closest template), RunLocalFacilityTests,
  RunLocalFleetLoad/MutationTests, RunSaveMigrationTests, RunStoreLifecycleTests,
  RunItemStoreBusinessTests (store-test pattern).

### Prerequisites before implementation

**User:** none — the RDB schema changes (ships table, crews columns, facilities column drop) are
applied to the dev DB and `DefaultShip.csv` is current. (Defensive note for the executor: if go
runtime verification hits missing-column errors, check migration state with `go/mig` status.)

**Claude — during implementation:** id.yml `ship: uint64`; co/c2l/l2c descriptor additions; codegen
run; `wship` package; wdb/genv/route work; SQLite migrations 0005/0006; backend ports + resolvers;
stores; tests — all per plan phases 1–5. Note: the three uncommitted files (RDB migration,
`cms_type.yml`, `MYSQL_SCHEMA.md`) are INPUTS — do not rewrite.

### Test layers (full matrices in plan Phase 5)
- go: `TestFacilityAssignCrew` / `TestFleetAssignCrew` (happy/displace/occupied/unassign/all 6
  rejects incl. wildcard pass; `crew_nos[0] → ship_cabin_idx==1`; relog-order survival),
  `TestFleetStatusShips`, `TestGiveDefaultShips` (idempotency), call-order tests for BOTH facility
  and fleet status (derived fields correct before crew/status ever ran), keep-while-assigned;
  regression gate on ALL existing suites.
- Unity offline: RunSaveMigrationTests (+0005/0006 incl. rebuild data preservation),
  RunLocalShipLoadTests, RunLocalCrewAssignTests (full go matrix mirror + save-reload roster order +
  offline keep-while-assigned + reject-code equality); regression gate on existing runners;
  RunBootDiSmoke crew-model assertion.
- Client stores: FacilityStore multi-entry upsert, ShipStore ingest, CrewStore assignCrew upsert
  (RunItemStoreBusinessTests pattern) + ShipStore lifecycle.

---

## Auction (player-to-player marketplace)

Fixed-price player marketplace. "Auction" is the symbolic name only — there is no bidding. Ported
from the UWO reference ("CashMarket") and adapted to lobbyd conventions.

- **Status:** design complete, ready for implementation.
- **Plan & spec:** `.omc/plans/auction-server-impl.md` — data model, value flow, Redis index,
  proto/codegen, Go package layout, CMS schema & data spec, and implementation phases.
- **Reference source:** `reference/old_uwo/server` (lobbyd `auction.ts` / packet handlers / txn / SP
  / redis scripts).
- **Scope (v1):** register / query / buy / cancel / receiveProceeds / reregister; stackable +
  unique items; single in-game currency (Gold); Redis ZSET browse index; explicit-collect
  settlement; online only (excluded from the Steam offline build).

### Prerequisites before implementation

**User — CMS data only, entered in Excel under `fs1_design_docs/excel/`:**

1. **`AuctionItem.xlsx`** (new sheet) — one row per item that may be listed on the marketplace. A
   row present = that item is auctionable.

   | Column | Meaning |
   |---|---|
   | No | row id |
   | ItemNo | cms item no |
   | PriceMin | min listing price (`0` = no lower bound) |
   | PriceMax | max listing price (`0` = no upper bound) |

   Include the stackable items and the unique items chosen to be tradeable (e.g. maseki).

2. **`Const.xlsx`** (add rows) — economy constants (recommended values; final values are the
   designer's call):

   | Name | Value | Meaning |
   |---|---|---|
   | AuctionListingFeePermil | 50 | listing fee = `price × permil / 1000` (5%); **set 0 → no listing fee** |
   | AuctionSaleCommissionPermil | 150 | sale commission deducted from seller proceeds (15%) |
   | AuctionListingDurationSec | 172800 | listing lifetime (48h) |
   | AuctionActivationCooltimeSecMin | 300 | min activation delay before buyable/visible (5m) |
   | AuctionActivationCooltimeSecMax | 1200 | max activation delay (20m) |
   | AuctionMaxListingsPerUser | 10 | max concurrent active listings per user |
   | AuctionHistoryLimitDay | 28 | sold/done history retention window |
   | AuctionProductsPerPage | 50 | query page size |

**Claude — no user action (done during implementation):**

- **DB schema** — migration creating the `auctions` table (global shared, world DB). No user work
  needed; included here for reference:

  ```
  auctions (
    id PK (sqflake), seller_user_id, buyer_user_id, state,
    product_category, product_no, price, count, extra JSON,
    create_time_us, expiration_time_us, transaction_time_us
  )
  ```

- **CMS schema** — add the `auction_item` table and the `auction_category` / `auction_sort_policy`
  enums to the codegen descriptors, then run codegen (the user only fills the Excel data above).
- **Proto / error / id** — `co` / `c2l` / `l2c` message pairs, auction error codes, and the
  `auction_product` id, via descriptors + codegen.

---

## Trade goods price (시세 / town trade price)

Per-(town, good) market price. The stored value is a **price percent anchored at 100**, not a coin
amount: it mean-reverts via a random walk and reacts to buy/sell volume; events
(SOAR/SLUMP/FAD/GLUT/대유행) clamp it into high/low bands. The absolute coin price is computed only
at buy/sell read time. Ported from the UWO reference; recomputed **hourly per town** by a realmd
scheduled job. Server-only port (the only client-facing piece here is the read packet + a pubsub
push).

- **Status:** not started. The realmd **schedule framework it runs on is done** (cron scheduler +
  per-server fan-out + server-list provider). Needs a dedicated design pass before implementation —
  there is no FS1 plan/spec yet.
- **Plan & spec:** to create — `.omc/plans/trade-goods-price.md`. Infra it builds on:
  `.omc/plans/realmd-schedule-framework.md` (implemented). The detailed UWO porting spec is the
  Reference source below.
- **Reference source (UWO):** scheduler `reference/old_uwo/server/node/src/realmd/schedule/townTrade.ts`
  (registered in `schedule/index.ts`); price formula `formula/index.ts:622-648`; Lua under
  `redis_script/town/` (`tradeTimeSchedule`, `tradeTransactionSchedule`, `updateTradeEvents`,
  `tradeExpireEvent`, `loadTrade…`); CMS `cms/{tradeGoodsDesc,tradeDesc,tradeEventDesc,
  tradeEventCategoryPriceDesc,tradeAreaTileDataDesc,townDesc}.ts`; client read
  `lobbyd/packetHandler/common/getTownTradePricePercents.ts`; buy/sell `…/town/tradeBuy.ts`; pubsub
  `lobbyd/lobbyPubsub.ts:178-260,322-329`.

### Price model (port exactly — it is a percent, pivot 100)

- **Time walk** (`tradeTimeSchedule.lua`): per cycle `percent += addition`, where direction is
  biased toward a pivot (100, or active-event band midpoint) with `60 ± (percent−pivot)` probability
  and asymmetric magnitude around 100; clamp to the per-good `[bottom, top]` or the active event
  band. Mean-reverts to 100.
- **Transaction adjust** (`tradeTransactionSchedule.lua`): `addition = floor(volumeRatio × netQty /
  marketPriceVolume)`; `marketPriceVolume` scales with population × a 30-day launch ramp. Net volume
  is accumulated by buy(+)/sell(−) (`HINCRBY`) and DEL'd atomically each cycle.
- **Absolute price** at read/buy/sell (`formula/index.ts:622-648`):
  `ceil(basisDucat × pricePercent × tradeGoodsPricePercent / 10000)`, then building buff / WPE /
  stat% / tax.
- **Events:** SOAR/SLUMP (per-good, on threshold cross), FAD/GLUT (per-category, world-capped
  `TradeEventPerWorld`), 대유행 (region-scheduled, budget-tracked). UNPOPULAR/폭증 is stubbed off in
  UWO — skip. The dead 3-tier (10/20-min) schedule in the UWO header comment is also dead — skip.
- **Cadence:** once per hour per town (`'0 * * * *'` + per-town timezone stagger by `town.rtc`).

### Build order (on top of the schedule framework)

1. CMS tables + Const/Define keys (user data — below).
2. Redis key layer + port the Lua scripts.
3. Buy/sell volume accumulation (`HINCRBY` into the counts hash).
4. Hourly recompute job: expire events → time-walk → transaction-adjust → raise events → publish.
5. Client read packet (`GetTownTradePricePercents`) + the price calc.
6. Pubsub push (`trade_all_updated`, `trade_event_occurred` / `_expired`).

### Prerequisites — User (CMS data, Excel under `fs1_design_docs/excel/`)

The price job needs these design tables (names illustrative — match FS1 CMS conventions):

| CMS table | Key columns the price job uses |
|---|---|
| TradeGoods | `basisDucat`, category, `localBitFlag`, `marketPriceVolumeBase`, `marketPriceTopPercent`, `marketPriceBottomPercent`, `eventTimeMin/Max`, season |
| Town | `townSize`, `rtc` (timezone), `nationId`, `marketPriceStartTime` |
| Trade (town × good) | `townId`, `tradeGoodsId`, `tradeGoodsPricePercent` (per-town modifier), `tradeGoodsQuantity` |
| TradeEvent (대유행 defs) | `tradeEventType`, `majorTrendHour`, `timeMin/Max`, budget consts, category list |
| TradeEventCategoryPrice | per-category event price bands (vogue / excess min-max) |
| TradeAreaTileData | `majorTrandStartDate`, `majorTrandId` (drives 대유행 scheduling) |
| MarketPriceDateVolume | day 1..30 → volume rate (launch ramp) |
| Const (~25 keys) | `MarketPriceTimeRatio`, `MarketPriceVolumeRatio`, `MarketPriceMin/Max`, `Trade{Soaring,Nosedive,Vogue,Excess}Price{Min,Max}`, `TradeGoodsChartMaxDisplaySession`, `MarketVolumePeopleBase/Default`, `TradeEventPerWorld`, `TradeEventRate`, `MajorTrendLimit`, budget + end-price consts |
| Define | `TownTradeScheduleIntervalMin` (=60) |

(`Const` / `Define` are CMS-exported key-value data in UWO, not source constants — port the actual
numbers from the CMS export.)

### Prerequisites — Claude (during implementation)

- **DB schema:** UWO keeps **all live price state in Redis** (per-server) — no MySQL price/volume/
  event tables. MySQL is touched only for buy/sell side-effects (cargo / ducats / reputation) + a
  per-user restock cache (`user_town_bought_trade_goods`). → only a restock-cache migration is
  needed (and even that is Redis-backed at runtime in UWO; see undecided).
- **Redis keys to implement:** `townTradePricePercents:{town}` (current 시세), `…PrePricePercents:{town}`
  (chart prev), `townTradeAllSessionPricePercents:{town}:{good}` (chart history),
  `townTradeTransactionCounts:{town}` (volume, DEL'd each cycle), `townTradeEvents:{town}` +
  `…EventExpirations:{town}`, plus 대유행 budget keys.
- **Proto / CMS schema / codegen:** the read packet (`GetTownTradePricePercents`) + pubsub event
  packets; CMS descriptors for the tables above; then run codegen.

### Open questions (for external review — packet: `go/docs/dist_session_review.md`)

- **Fan-out axis.** FS1's scheduler is `RegisterGlobal` / `RegisterPerServer` (per **server**). UWO
  loops **per town** inside one hourly cron with a per-town timezone stagger. Map "per town" onto a
  per-server job that iterates towns? Where does the stagger live, or drop it (recompute all towns
  at the top of the hour)? World-capped events (FAD/GLUT/대유행) must be selected **once globally**,
  then prices recomputed per town — do not naively push everything into `RegisterPerServer`.
- **Storage.** Keep all price state in Redis like UWO (lost on a full flush — UWO accepts it, prices
  re-seed at 100), or persist some to MySQL?
- **Cadence.** Hourly (UWO) vs faster — faster cycles change the random-walk volatility feel.
- **Atomicity.** UWO does read-counts → compute → write-percents → DEL-counts as one Lua unit while
  buys `HINCRBY` concurrently. Port as a Redis script (or WATCH/MULTI) so concurrent buys aren't
  lost between read and DEL.

### Undecided / considerations

- **Events scope for v1.** Minimum viable = time-walk + transaction-adjust only (prices move, no
  booms/busts). Events add a lot of CMS + logic — candidate v2.
- **Single realmd runs all servers** (FS1 decision): the job fans out per-server via the provider,
  then per-town within each. Confirm towns are enumerable per server from CMS (`Town.nationId` →
  server mapping).
- **Percent representation.** Keep UWO's percent-of-base (pivot 100) indirection; buy/sell, restock,
  chart, and seasonal weighting all assume it. Do not switch to absolute coin prices.
- **Hardest parts** (budget time here): the time-walk bias math (exact integer truncation), Lua→Go
  atomicity, and the fan-out axis decision.
- **Client display** (Unity price UI) is a separate FS1 task, out of scope for this server port.

---

## Related deferred / open items (not features — pointers)

- **Distributed-session architecture review** — kick / pushd per-user / ownership design is
  implemented and integration-tested; open design questions (sweep removal, accountId-keying,
  ack-on-no-session, two ownership records) are written up for external review in
  `go/docs/dist_session_review.md` (§7). Pending external answers.
- **changeServer cross-server kick** — dormant. When server-switch is enabled, FS1's
  per-(account,server)-row ownership will not kick the account's session on a different server; an
  explicit account-level prior-session kick must be added. Tripwire documented at
  `go/lobbyd/session/kick_subscriber.go` (`pendingKicks`). Cross-cutting — also belongs in `TODO.md`.
- **realmd idle scheduler** — after the ownership-cleanup sweep was removed, realmd boots the
  schedule framework with **zero jobs** (its server-list provider still refreshes a `GetServers`
  cache with no consumer). Keep it warm for the trade job above, or strip realmd to admin-only until
  the first real job lands.
