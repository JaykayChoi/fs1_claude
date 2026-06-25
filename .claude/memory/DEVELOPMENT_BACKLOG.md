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
  settlement; online only (excluded from the Steam localbackend build).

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

## Go refactoring (server review remediation)

Backend-wide remediation of a full Go server review — architecture review + per-server code
review + adversarial re-verification of every Critical/High finding against the source.
Scope: gatewayd / lobbyd / realmd / pushd / common / cms / serr / mig / integration.
183 raw findings were triaged into ~60 implementable tasks; several initially-Critical
claims were refuted or downgraded on re-verification, so **trust the plan file, not memory
of the review**.

- **Status:** review + re-verification complete; **zero fixes applied yet**. Every task is
  specced (files, exact change, named tests, acceptance criteria) and ready for any session.
- **Plan & spec:** `.claude/memory/GO_REFACTORING.md` — fully self-contained: as-built
  architecture context, the re-verification triage table, and all tasks. Finding IDs
  (ARCH-x/GW-x/RM-x/PD-x/LC-x/LR-x/LD-x/CM-x) are internal labels defined in that file;
  no other document exists or is needed.
- **Task structure:** P0 hotfix batch (T-01..T-23 — small independent diffs, each with a
  named test); P1 security (T-30 secrets→env+rotation, T-31 internal-RPC shared-secret
  middleware, T-32 OAuth aud/issuer/alg, T-33 appsealing input safety, T-34 mig destructive
  guards, T-35 selfjwt); P2 concurrency/availability (T-40..T-43 pushd races, T-44 logout
  unification, T-45 login/logout atomicity, T-46 body limits, T-47 500-not-logout error
  semantics, T-48..T-50 wredis/sqflake, T-51 realmd eviction job + leader lock, T-52..T-56);
  P3 feature-gated workstreams (T-60 IAP pipeline, T-61 facility placement validation,
  T-62 PII erasure, T-63 metrics, T-64 rate limiting, T-65..T-68); P4 deferred/dropped
  table with reasons.

### How to execute (essentials for a fresh session)

- Read `GO_REFACTORING.md` top-to-bottom first. The triage table at the top records where
  the re-verification REVERSED the initial review — e.g. go-redis v9.6.1 already enforces
  3s socket timeouts (no "infinite Redis hang"); dead registry nodes already vanish in ≤30s
  via the heartbeat-freshness cutoff (eviction job = hygiene, not correctness); the lobbyd
  self-SIGINT on Redis loss must be KEPT (degrade-in-place would allow dual-node writes) and
  only needs jitter; `users.last_lobbyd_id` is read only by the self-healing login CAS.
- Suggested order: P0 batch → T-30 (operator rotation has lead time) + T-56 (named-env
  config loader — unblocks every `IsProduction()`-keyed guard) → T-31 / T-34 / T-40 / T-41 /
  T-44 → remaining P2 → P3 as each feature approaches.
- Generated files (`serr/error_gen.go`, `cms/*_gen.go`, `proto/*_gen.go`) are changed via
  the codegen descriptors + re-running codegen, never edited directly — T-47 (new
  `HandleServerError` handle) and T-46 (new `CodeRequestTooLarge`) both go through codegen.
- Build `go build ./...`; tests `go test ./...` (wdb/session tests need the local dev
  MySQL+Redis); the integration suite runs serially against local MySQL+Redis. The
  integration harness injects per-instance `LD_SQFLAKE_NODEID` — T-50's uniqueness guard
  must not break it (spec accounts for this).
- Hard gates baked into the plan: T-47 ships only together with the Unity client change
  (client must treat HTTP 500/`HandleServerError` as retryable, not quit); T-32/T-35 must
  land before apple/google/email login routes are registered; T-60 (purchases table with
  UNIQUE(store, transaction_id) + idempotent credit) before monetization; T-61 phase 2
  needs user-authored CMS data (expansion→grid size, facility footprints) — request, do not
  invent; T-30 rotation + git-history scrub is an operator action.

### Top items (severity-ordered shortlist)

- **Security:** real DB/AES/API secrets committed to git + passwordless Redis everywhere
  (T-30); unauthenticated GM / realmd-admin / pushd-noti control planes (T-31); OAuth
  verifiers check no audience and Apple returns a populated identity even on FAILED
  verification (T-09 hotfix + T-32); `mig reset` = unguarded DROP DATABASE wired into the
  build pipeline (T-34); `cheat/setBoolVar` lacks the dev gate → any user can flip global
  economy bypass flags on a cheat build (T-05).
- **Crash/correctness:** pushd `FStore.Channels` unguarded map — one Noti+Chat collision
  kills the whole process, unrecoverable (T-40); gatewayd public endpoint panics on
  `Platform:"NA"` (T-02); guest-login guard fall-through issues sessions to linked accounts
  (T-01, latent until the route is wired); unique-item diff bugs — wrong type assert panics,
  discarded slice disables bad-unique validation (T-03/T-04); static sqflake nodeId →
  duplicate PKs the moment two instances run from the same config (T-50); login/new-user
  creation is non-atomic — bricked accounts + permanent population drift on mid-failure
  (T-45).
- **Incident amplification:** transient DB errors map to 400+HandleClose → mass session
  eviction during any DB blip, and 5xx is invisible to monitoring (T-47); no request body
  limits in any daemon — unauthenticated multi-GB POST buffered up to 3× (T-46); fleet-wide
  simultaneous self-shutdown on Redis loss needs per-node jitter (T-52).
- **Honest-test debt:** the realmd eviction integration test (H1) asserts an eviction loop
  that does not run (its env var maps to a config key nobody reads) and passes vacuously;
  the Redis-outage F-tests are skipped on a premise the shipped client version disproves —
  both get rewritten in T-48/T-51.

---

## Editor Play-Mode-exit Addressables teardown fix (prologue NRE + uncleaned HUD)

On Editor **Stop** (exit Play Mode), runs where the **prologue cutscene actually plays** throw a
`NullReferenceException` (`ResourceManager.TransformInternalId` via the editor-only
`AssetDatabaseProvider` deferred `LoadImmediate` from `DelayedActionManager.LateUpdate`), log
`Some objects were not cleaned up when closing the scene` listing the DontDestroyOnLoad HUD
prefab clones, and leave the HUD painted on the Game view. Fixing the editor symptoms also closes a
latent **build** Addressables handle leak.

- **Status:** consensus-refined plan complete (Planner → Architect → Critic); **zero changes
  applied**. Ready for any session.
- **Plan & spec:** [`.omc/plans/editor-playmode-exit-addressables-teardown.md`](../../.omc/plans/editor-playmode-exit-addressables-teardown.md)
  — full ordered steps, exact file:symbols, risks R1–R5, acceptance AC1–AC8, ADR. Trust the plan,
  not this summary.
- **Scope:** editor-only NRE has no build impact; the missing `OnDestroy` release IS a build leak.
  Fix is client-only (`FS1/`), no server/CMS work.

### Root cause (two layers)

- **Unity-internal, editor-only:** under the "Use Asset Database (fastest)" Play Mode Script,
  `AssetDatabaseProvider.LoadImmediate` is deferred via `DelayedActionManager` and can run after
  `ResourceManager` teardown begins → NRE. Absent in a built player.
- **Our trigger:** `PrologueOverlay` (DontDestroyOnLoad, loads textures via
  `IAssetLoader.LoadCachedAsync`) has **no `OnDestroy`**, so its release runs only on the normal hide
  paths; on Play-Mode exit it dies without releasing → handle leak + teardown-time texture access
  races the provider shutdown → the NRE aborts that teardown frame → HUD left painted. Dormant on
  saves where `is_prologue_seen=true`; only fires when the prologue replays on a **fresh save**.

### Chosen approach (A′ — mirror the existing precedent, do NOT build a new subsystem)

The codebase already solves this in a sibling: `DialogueOverlayView.OnDestroy → ReleaseCached`
(`FS1/Assets/Scripts/Views/Dialogue/DialogueOverlayView.cs:178-185`). Mirror it. Do **not** add an
`Application.exitCancellationToken` / owned-CTS subsystem to the loader (0 codebase precedent,
shared-singleton blast radius — explicitly rejected in the plan).

1. **`PrologueOverlay`** (`FS1/Assets/Scripts/Views/Prologue/PrologueOverlay.cs`): add
   `OnDestroy() => Teardown()`. `Teardown()` **already exists** (`:405-427`, already releases) — only
   add an idempotency guard (`tornDown`) + `skipCts?.Cancel()` to it; do not create a second one.
   Close the in-flight-preload gap by registering each address in `loadedAddresses` **before** the
   await at `:231-233` (the loader inserts the handle into `cachedHandles` synchronously before its
   own await, so an in-flight handle is then releasable).
2. **`AddressablesAssetLoader`** (`FS1/Assets/Scripts/Core/Assets/AddressablesAssetLoader.cs`):
   replace the immediate `Addressables.Release(handle)` in the four `OperationCanceledException`
   catch blocks (`:34, :63, :94, :118`) with a `ReleaseWhenSafe` helper (release now if
   `IsValid && IsDone`, else `handle.Completed += release`). Reason: cancelling a UniTask await does
   **not** cancel the underlying Addressables load — it still completes and increments the refcount,
   so releasing an in-flight handle is unsafe. `Dispose()=>ReleaseAll()` stays as-is.
3. **Conditional editor hook (only if needed):** Step 0 below decides. If `OnDestroy` already fires
   before the provider teardown, skip it. If not, add an `#if UNITY_EDITOR`
   `EditorApplication.playModeStateChanged == ExitingPlayMode` early shutdown routed through the
   existing `PersistentHudCoordinator` — not a new `PersistentUiRoot`/`RuntimeShutdownRegistry`.

### How to execute (essentials for a fresh session)

- **Step 0 first — verify teardown ordering.** Temp-`Debug.Log` in the new `PrologueOverlay.OnDestroy`
  and in `AddressablesAssetLoader.Dispose()` (`:179`); repro and check whether they run **before** the
  NRE → decides whether the Step 3 editor hook is needed at all. Remove temp logs after.
- **Reproduction requires a fresh save** (the prologue only plays when `is_prologue_seen=false`).
  Negative control: an existing save (prologue seen) → Stop → must be clean (AC4).
- **Second latent leak — `LoadingOverlay`** (`FS1/Assets/Scripts/Core/UI/LoadingOverlay.cs:74`,
  `LoadCachedAsync("loading-compass")`, DontDestroyOnLoad, no `OnDestroy`). **Do not blindly copy the
  prologue fix:** `loading-compass` is also loaded by `LoginView` through the loader's single-entry
  `cachedHandles` cache (no per-consumer refcount), so a per-overlay `ReleaseCached` would
  use-after-release the handle LoginView still holds. Decision in the plan: leave shared addresses to
  the loader's container-teardown `ReleaseAll`; scope the `OnDestroy`-release pattern to **single-owner**
  addresses (prologue textures) only. Track LoadingOverlay as a deliberate item.
- `DialogueOverlayView` already releases correctly (`:178-185`, intentionally holds textures until
  `OnDestroy`, `:81-82`) — no change. Audit the other DontDestroyOnLoad overlays
  (`CinematicSkipOverlayView`, `TutorialGuideOverlayView`, `ToastMsg`, `ConsoleCommand`) for the same
  missing-release gap and any `OnDestroy`/`OnDisable` that **spawns** GameObjects (the literal
  warning hint).
- Validate: repro matrix (fresh + existing save), `unity-cli editor refresh --compile` +
  `console --type error,warning`, EditMode boot DI smoke green (DI_GUIDE Rule 5), optionally one run
  on the "Use Existing Build" Play Mode Script (validation only — not the fix).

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
