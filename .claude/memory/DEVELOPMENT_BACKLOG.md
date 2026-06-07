# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. (For cross-cutting deferred tasks bound to
trigger conditions — "before live launch", "before implementing X" — see `TODO.md` instead.)

---

## Storage (창고) facility system

Settlement storage: a unique placeable facility with a level, gating how many Goods the settlement
can hold. Spans go server + localbackend (offline SQLite) + Unity client UI. Five components:
① uniqueness via the generic Item.MaxAmount system, ② level (opt JSON + `facility/levelUpStorage`
API + `storagelevel` console cheat + per-level sprite), ③ capacity gate at the diff-validation
choke point, ④ `fleets.cargo` plumbing, ⑤ top-bar used/total display.

- **Status:** consensus plan APPROVED (Planner → Architect → Critic, 9/9 criteria, no
  reservations). Nothing implemented — awaiting explicit execution approval.
- **Spec (binding, AC1–AC17):** `.omc/specs/deep-interview-storage-system.md`
- **Plan (10 phases + RALPLAN-DR + ADR + consensus changelog):** `.omc/plans/storage-system-impl.md`
- **Supporting artifacts:** `.omc/state/storage-plan-architect-review.md`,
  `.omc/state/storage-plan-critic-review.md`, `.omc/state/storage-explore-server.md`,
  `.omc/state/storage-explore-client.md`
- **Execution entry:** read spec + plan, run plan Phase 0 pre-flight (hard stop on CMS gaps), then
  phases 1→10 in order. Verification commands are in plan Phase 10.

### Settled decisions — do NOT re-interview (deep interview + 2 user escalations)

| Topic | Decision |
|---|---|
| Capacity unit | SUM of Goods `amount` (wood 30 + ore 20 = 50 used); Goods type only — Money/Exp/Facility never count |
| Capacity validity | Only while a storage facility is **Placed**; none owned or kept-in-inventory → capacity 0 |
| Level wire format | Raw `opt` JSON string passthrough on `co.facility` (NO typed Level proto field) |
| Level default | Storage inserts into `facilities` with `opt='{"level":1}'`; non-storage keeps `'{}'` |
| Overflow handling | Whole-transaction hard-fail, **UNIFORM on every Goods grant path including non-declinable rewards** (quest/pass/checkin/guild/shop/comeback). Soft-lock accepted until a sell/discard UI exists. Rejected: mailbox-fallback, capacity-exempt rewards |
| Boundary semantics | `used + net == capacity` **PASSES** (≤); balanced Goods exchange (−10 wood +10 iron) nets to 0 |
| Grandfathering | Over-capacity goods are never removed; only new acquisition blocked (gate only fires on net-positive Goods delta) |
| receiveAll | **Restructure to a per-mail tx loop** — fitting mails received, overflowing stay unreceived. Rejected: keep one-batch (whole-batch fail). No proto change (client reconciles via MailStatus re-fetch) |
| levelUpStorage | +1 per call; target row N+1: user level ≥ `UnlockLevel`, deduct `MaterialItemNos/Amounts`; max = last StorageLevel row (7) → error; failures mutate nothing |
| Cheat | Console command `storagelevel {level}` — force-set, no material/unlock checks, only validates the CMS row exists; works online + offline |
| Sprite | Storage renders `StorageLevel[level].Sprite` (`Facility_Storage1..7`), ignores `Facility.Sprite`; update on level change = respawn that one facility instance |
| Fleet cargo | Parse struct `{ItemNo, Amount(int64), AverageCost(int32 — avg purchase price per unit in gold, rounded)}`; memory + client delivery only, NO consumers/mutations yet (future: port market buys go to cargo, not items) |
| Top bar | 4th currency item next to Gold/Gem/Labor, always visible, `"X/0"` when no storage placed, **red text when used > total** |
| Uniqueness | Generic only — storage Item row MaxAmount=1 rides the existing MaxAmount path; **no `FacilityType==Storage` purchase guard anywhere** |

### Verified code anchors (saves re-exploration; all confirmed in source)

**go server:**
- `route/facility/buy.go:42-46` — generic uniqueness ALREADY works: in-memory
  `facility.MapByFacilityNo` count → `cms.CanIncItemAmount` → `serr.CodeItemLimitExceeded`.
  Remaining work is only the opt init at `:69-74` (`Opt: "{}"` → storage `{"level":1}`) + tests.
- `world/witem/item.go:213-223` `ValidateDiff` is a thin wrapper; `:225-249` `ValidateOptionalDiff`
  is the real body — **the capacity hook goes in the BODY**. Four live callers bypass the wrapper:
  `world/wticket/ticket.go:357`, `:399`, `route/checkin/ticket.go:159`,
  `route/checkin/online.go:449` — the last **discards the returned error** ("just gather
  warnings") and must be changed to honor it. Any newly-found discarded-return site gets the same
  fix.
- `route/mail/mail_receive_all.go:95-128` — today ONE combined diff + ONE tx (to be reworked
  per-mail); `:133-138` `wtrack.AccumulateGetItems` standing hook (GO_RULE.md) — **must be
  preserved over the success set in the rewrite**, else track/quest progress silently stops
  counting receiveAll items (critic-blocking finding).
- User level is **derived, not stored** (`users` has no level column; the `heroes` join in
  `wdb/account.go:169` is legacy): vaults merge into `FInven.MapByItemNo` at `wdb/item.go:45`, so
  total Exp is in memory; derive via `cms.FUserLevelRow{No, ExpToNextLevel, RequiredTotalExp}`
  (`RequiredTotalExp` is **int32** — cast to int64; beyond top threshold = max level). Exp constant:
  `cms.ItemNoExp`. Helper goes in `cms/ex.go`, precomputed in `postLoad()` (CmsEx rule).
- `genv/facility.go:10-22` `FFacilityItem` has `Opt string` (currently never parsed) and **no
  FacilityType field** — resolve type via `cms.Facility[item.No].FacilityType`. Facility store at
  `genv/store.go:266`.
- levelUpStorage response mirrors `l2c.FFacilityBuy{ItemDiff, Facility}` (buy.go:93-96); materials
  consumption mirrors buy.go:48-67 (`GetStackable`/`ConsumeStackItemToDiff`/`ValidateDiff`).
  Spend-only → **no GetItem hook**. DB tx mirrors `SaveFacilityBuy`: lock order items(8) →
  facilities(11).
- `fleets.cargo` exists in MySQL (migration `20260607144340`, JSON NULL); `toProtoFleet` at
  `route/fleet/fleet.go:453+` has no cargo yet.
- Cheats are JSON packet endpoints (`route/cheat/cheat.go`) — add `POST /cheat/storageLevel`.
- New error code `CodeStorageCapacityExceeded` via serr codegen (locate descriptor in pre-flight);
  levelUp failures reuse `CodeInvalidParam` / `CodeInvalidState` / `CodeInsufficientItem`.

**localbackend / client:**
- Offline single choke point (verified): `LocalItemDatabase.GrantAttachments`
  (`LocalItemDatabase.cs:154`) — mail (`LocalMailDatabase.cs:238,262`), cheat
  (`LocalItemDatabase.cs:265,287`), track rewards (`LocalTrackDatabase.cs:67`) ALL route through
  it → put the offline capacity gate inside its entry path (validating against the in-memory
  `Secure*` model, never DB reads); per-backend audit is only a backstop.
- SQLite has **no cargo column** → `Migration_0004_FleetCargo` (`ALTER TABLE fleets ADD COLUMN
  cargo TEXT NULL`) in `Backend/Local/Migrations/SaveMigrations.cs`; update
  `.claude/rules/SQLITE_SCHEMA.md` after.
- STEAM_BUILD_MODE hard rules apply: storage level + goods amounts `Secure*`-wrapped on the local
  backend MODEL only; client Stores stay pure caches fed by published L2C events.
- Console command: new `StorageLevelCommand` under `Game/DebugTools/Console/Commands/`
  (CheatItemCommand pattern — ctor-inject `ICheatBackend`, `Scope = Homestead | Ocean`, reflection
  auto-registers, no DI edits). Extend `ICheatBackend` (+ `IFacilityBackend.LevelUpStorageAsync`)
  with Remote + Local impls.
- Sprites imported: `Facility_Storage1..7` in Addressables group `Art_Facility`
  (`Content/Homestead/Art/Facility/`). Sprite branch goes in
  `Game/World/Homestead/FacilitySpawner.cs`.
- `TopBarViewModel` currently has Gold/GemCount/Labor ReactiveProperty — storage is the 4th; used =
  `IItemStore` Goods sum, total = `IFacilityStore` placed-storage level → `CmsStorageLevel`
  Capacity; red via BEM USS modifier (e.g. `top-bar__storage--over`).
- StorageLevel CMS exists on BOTH sides already: `{No(=level), Capacity, UnlockLevel,
  MaterialItemNos[], MaterialItemAmounts[], Sprite}` — go `cms_gen.go:406` / schema
  `cms_type.yml:275`; Unity `Cms.cs:488`. `EFacilityType.Storage = 10` exists. `co.facility` /
  `co.fleet` have NO opt/cargo fields yet — codegen descriptors at
  `go/codegen/protopro/desc/{co,c2l,l2c}.yml`.

### Prerequisites before implementation

**User — CMS data only (implementation HALTS on mismatch; report, never edit CSV):**
1. A Facility row with `FacilityType=Storage` exists; its backing Item row has `MaxAmount=1` and
   `ItemType=Facility`.
2. `StorageLevel` rows no=1..7 exist with `Sprite` values matching the imported
   `Facility_Storage1..7` addressable keys, plus sane `Capacity`/`UnlockLevel`/material data.

**Claude — during implementation (no user action):** proto/serr codegen additions (`co.facility.opt`,
`co.fleet_cargo` + `fleet.cargos`, `c2l/l2c facility_level_up_storage` + `cheat_storage_level`,
`CodeStorageCapacityExceeded`), SQLite Migration_0004, everything else per plan phases 2–10.

### Test layers (all enumerated in the plan)
- go pure unit tests (plan Phase 6a — table-driven, no DB): capacity math, NET delta, gate
  boundary, `UserLevelFromExp`, opt parse, cargo JSON.
- go kaiju integration tests (Phase 6b): uniqueness / levelUp / cheat / capacity (incl. per-mail
  receiveAll + GetItem-hook assertion) / grandfathering / keep→re-place / cargo round-trip.
- Unity editor MenuItem runners (Phase 9): localbackend mirrors + client opt parse +
  unit-grade pure assertions (LocalStorageGuard math, TopBarViewModel formatting).
- AC8/AC15/AC16 (sprite + top-bar visuals) are play-mode-only — no automated coverage by design.

### Known accepted consequence (remember)
Reward grants (quest/pass/checkin/guild) hard-fail while storage is full → a player can be unable
to claim a reward until space frees up; no discard/sell UI exists yet. Explicit user decision;
follow-up feature: sell/discard UI (also listed in the plan ADR follow-ups).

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
