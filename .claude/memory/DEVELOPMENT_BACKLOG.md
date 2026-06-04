# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. (For cross-cutting deferred tasks bound to
trigger conditions — "before live launch", "before implementing X" — see `TODO.md` instead.)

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

## Prologue cutscene (+ SQLite users alignment)

Intro story cutscene (3 black title cards + 5 fullscreen AI-image cuts with subtitles, ~18.85s,
auto-play, no skip/input) shown once per user between login and Homestead, gated by a
`users.is_prologue_seen` flag that works **identically in server mode and Steam offline mode**.
Bundled with a prerequisite offline-schema refactor that gives SQLite a `users` table mirroring the
go server.

- **Status:** consensus plan approved (Architect + Critic, plus an owner-approved adversarial
  round), **pending execution approval**. Ready to implement in a fresh session.
- **Plan (authoritative, read first):** `.omc/plans/prologue-cutscene-plan.md` — phases, file:line
  anchors, pre-mortems, test plan, ADR, all review-added gates.
- **Spec (requirements + interview decisions):** `.omc/specs/deep-interview-prologue-cutscene.md`.
- **PRD (authoritative for sequence/timing/styling values — do not re-derive):**
  `reference/ai_img/prologue/prd.md`. Images: `reference/ai_img/prologue/{1..5}.png`
  (measured 1608×978 / 1672×941, NOT 1920×1080 — display via scale-to-fill crop, assets as-is).

### Execution is staged — do NOT interleave

**Stage A (standalone; land + verify fully green first): SQLite `users` refactor.**
Replace `save_files` with a `users` table (server columns ∪ local slot columns; `server_flag` /
`ban_status` / `last_lobbyd_id` / `last_pushd_id` and the `UNIQUE(account_id, server_id)` index
deliberately omitted); rekey ALL domain tables `save_id TEXT` → `user_id INTEGER` (FK → users,
CASCADE; `save_state` is single-PK); collapse the three-migration chain (`0001`/`0002`/`0003`) into
one rewritten `Migration_0001` (pre-release; `Validate` allows a single-entry chain). Load-bearing
gotchas (full detail in plan §0):

- `LocalBackend.cs:506-507` count guard and `:782-789` `VerifyCurrentSchemaSanityAsync` predicate
  are hardcoded to `save_files` — semantic repoint to `users` or every offline open bricks.
- Mint-timing inversion: `LocalSaveBackend.CreateNewSaveAsync:139` mints the id before the
  composite tx; AUTOINCREMENT requires `INSERT users → last_insert_rowid() → seed domains`.
- `SaveId` keeps its name but retypes Guid→long (`user_id`); checked `long→uint` narrowing for
  `UserId`; `RunLocalAuthBackendTests.cs:155,159` assert `AccountId == UserId == ActiveOwnerId`
  and MUST be rewritten (the split breaks them by design).
- Stale dev DBs (`LocalBackend_*.db`) are **refused (TooNew), not wiped** — blocks even New Game;
  operator deletes the file; an old-schema-refuse test case is required.
- HARD completion gate: `rg "save_files|save_id" FS1/Assets/Scripts/ --glob '*.cs'
  --glob '!**/graphify-out/**'` ⇒ 0 production hits.
- Update `.claude/rules/SQLITE_SCHEMA.md` (fresh snapshot; port the 12-step-rebuild + additive
  exemplar commentary from the deleted migrations).

**Stage B (after Stage A is green): the prologue feature.**

- **Server:** MySQL migration `users.is_prologue_seen TINYINT NOT NULL DEFAULT '0'` (+
  `/db-schema-update`); `wdb.FUser` + `GetUser` + `UpdateUserIsPrologueSeen`; two-struct hop —
  `genv` field, `session.go:522` copy, session accessor; `newLoginPacket` (`auth.go:304-336`);
  protocol via `l2c.yml`/`c2l.yml` + codegen (never hand-edit `*_gen.*`); idempotent
  `POST /secure/user/prologueCompleted` (handler updates `s.Store().User`).
- **Client presentation — persistent overlay, NOT a scene:** `PrologueOverlay` following the
  `LoadingOverlay` precedent (`ProjectLifetimeScope.cs:56,837-843`; DontDestroyOnLoad UIDocument,
  root-scope DI — no scene asset, no Build Settings, no child LifetimeScope). `GameSceneService`
  is untouched. Single branch at `LoginViewModel.LoginAsync` (`:153-169`, after `LoadAllAsync`):
  flag 0 ⇒ `await prologueOverlay.PlayAsync()` over the still-loaded LoginScene, then BOTH branches
  call the existing `LoadHomesteadAsync()` (overlay's final black frame covers the load, fades out
  after reveal). Completion fires fire-and-forget via an `IPrologueBackend` port (Remote → API;
  Local → `users` UPDATE, same idempotent logic). Failure ⇒ teardown + same `LoadHomesteadAsync`
  exit; flag stays 0 ⇒ replays next login.
  Two overlay-specific gates: PanelSettings `sortingOrder` above the persistent HUD (HUD is created
  beneath the overlay before it fades out), and explicit teardown (release 5 textures, hide root).
  Offline read side: `LocalAuthBackend.AuthenticateAsync` (`:64-146`) synthesizes the Login packet —
  set its `IsPrologueSeen` from the local `users` row; `AccountStore` exposes the flag to the
  gating branch in both modes.
- **Config:** `PrologueConfig` SO mirroring the GameConfig pattern (narrow `IPrologueConfig`,
  Addressables, VContainer) — every PRD §5/§7 timing/size/address lives there, nothing hardcoded.
- **Localization:** new `Prologue` **StringTable** (CommonUI pattern — NOT CMS, no user data work);
  8 keys, ko exactly per PRD §4, en translated during implementation.
- **Assets:** copy the 5 PNGs to `Assets/Content/Prologue/Art/`, Addressables `prologue-1..5`.

### Prerequisites before implementation

**User:** none. (Optional, any time: regenerate the 5 images at 1920×1080 for zero-crop display —
current images work as-is via cover-crop.)

**Claude (during implementation):** everything above; verification per plan §Verification — go
build/vet/test, codegen zero-diff baseline then regen, unity-cli compile + SaveMigration + all
RunLocal* runners 0 failed, e2e: offline New Game → overlay plays → Homestead with functional HUD →
Continue skips; mid-quit replays. After each stage lands, refresh the knowledge graphs
(`/graphify-update 둘다` — Stage A reshapes Backend/Local, Stage B touches both client and server).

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
