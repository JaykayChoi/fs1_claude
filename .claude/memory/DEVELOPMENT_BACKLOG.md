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

## Tutorial (client quest-driven cinematic / presentation)

Client-side tutorial framework: for specific main quests, restrict input/view and play a scripted
presentation before the existing dialogue flow. v1 = **Main Quest No.1 fleet-arrival cinematic**.
The framework (`QuestPresentationPipeline` + scene-scoped steps) is built to absorb ~10 tutorials
over time without turning `MainQuestFlowService` into a per-quest exception dump. Unity client only
(`FS1/`); no server work.

- **Status:** design + consensus plan COMPLETE, ready for implementation. (deep-interview spec →
  omc-plan `--consensus` → Architect SOUND-WITH-CONCERNS → 1 blocking fix applied → Critic APPROVED.)
- **Plan (implement from this):** [`.omc/plans/tutorial-presentation-mq1-cinematic.md`](../../.omc/plans/tutorial-presentation-mq1-cinematic.md)
  — 7 dependency-ordered steps with file-level signatures, ADR, acceptance criteria, risks,
  verification, changelog. **This is the authoritative build doc.**
- **Spec (requirements/architecture rationale):** [`.omc/specs/deep-interview-tutorial-presentation.md`](../../.omc/specs/deep-interview-tutorial-presentation.md)
  — the 9 locked decisions, verified-fact citations, and why each choice was made.
- **Consensus reviews (context for the fix):** `.omc/state/ralplan-architect-review.md`,
  `.omc/state/ralplan-critic-review.md`, `.omc/state/ralplan-critic-review-2.md`.
- **Scope (v1):** MQ1 (`No==1`, `State==Ready`) intercepts the immediate dialogue-open, plays the
  arrival cinematic (camera pre-snap → ship slide-in → settle hold), then resumes the existing
  `AcceptMainQuestAsync` flow unchanged. The long-term pipeline + the ④ input/interaction layer
  (`TutorialInteractionDirector` / `TutorialOverlay` for future force-button tutorials) are
  **designed but NOT implemented** in v1 — built when the first force-button tutorial lands.

### Architecture (layering — CLIENT_RULE compliant)

```
[Application / Singleton — ProjectLifetimeScope]
  MainQuestFlowService           (modified: gains pipeline hook + async refactor)
  QuestPresentationPipeline      (NEW; Singleton spine; steps self-register/unregister)
  CinematicPresentationState     (NEW; Singleton App State; IsActive gates deferred-HUD)
  GameplayInputBlockState        (modified: + SetWorldInteractionBlocker)

[Scene / Scoped — HomesteadLifetimeScope]
  Mq1FleetArrivalPresentationStep          (NEW; self-registers to pipeline)
  HomesteadMq1ArrivalCinematicRunner       (NEW; orchestrates camera/ship/cinematic-mode)
  HomesteadMq1CinematicReadinessEntryPoint (NEW; IAsyncStartable; pre-reveal snap+arm)
  CameraFollow / FacilitySpawner / HomesteadShipArrivalBinder (existing; binder gains cinematic API)
```

Rule reminders: Application Service = pure C# Singleton; Scene Binder/Runner = Scoped; a Singleton
MUST NEVER directly depend on a Scoped object — the pipeline holds steps only via
Register/Unregister driven by the step's own `Initialize`/`Dispose` (precedent:
`OceanRedDotTracker` at `ProjectLifetimeScope.cs:486`, `DialogueService` at `:658`). Multi-key
blocker pattern (`HashSet<string>` keys) — extend `GameplayInputBlockState`, never replace.

### Build order (7 steps — implement in this order; compile-check each cluster with `unity-cli editor refresh --compile`)

1. **Foundations (Singletons + constants).**
   - `Models/Application/CinematicPresentationState.cs` (NEW) — slim 1-file App State (one
     `ReactiveProperty<bool> IsActive`): `IReadOnlyCinematicPresentationState` + `ICinematicPresentationState` + sealed class.
   - Extend `Models/Application/IReadOnlyGameplayInputBlockState.cs` (+`IsWorldInteractionBlocked`),
     `IGameplayInputBlockState.cs` (+`SetWorldInteractionBlocker(string,bool)`), and
     `GameplayInputBlockState.cs` (4th `HashSet<string>` blocker, mirrors the existing 3).
   - Add `MainQuestNos` static constant (`FleetArrival = 1`) — never scatter `.Value == 1`.
2. **Gate world tap + camera zoom on the new blockers.**
   - `Game/World/Homestead/FacilityClickHandler.cs` — early-return in its Update guard chain when
     world-interaction is blocked (it reads NO block state today; see `:173-216`). It is added via
     `FacilitySpawner.cs:656-672` `AddComponent + resolver.Inject` — the new ctor/inject param must
     survive that runtime-inject path.
   - `Game/Camera/CameraFollow.cs` — add `IsZoomBlocked`, consulted in `HandleMouseZoom` (`:198`) and
     `HandlePinchZoom` (`:223`); wired from the block state via `GameplayInputBinder` (same pattern as
     `IsAutoFollowSuppressed` at `:101`).
3. **`HomesteadShipArrivalBinder` cinematic API** (NEW methods; do NOT reuse `SuspendForDev`).
   - `private enum CinematicState { None, ArmedEmpty, Playing }`.
   - `CanPlayDockedFleetArrivalCinematic()` (stationary + NearHome + dock resolved),
     `ArmDockedFleetArrivalCinematic()` (→`ArmedEmpty`, holds Empty),
     `PlayDockedFleetArrivalCinematicAsync(approachSeconds, holdSeconds, ct)`
     (→`Playing`, `cinematicArrivalUnixSec = clock.now + approachSeconds`, drives a `UniTaskCompletionSource`),
     `DisarmCinematic()` (pre-reveal rollback).
   - `Update()` MUST branch `if (cinematicState != None) { TickCinematicOverride(); return; }` at the
     very top (else `ApplyShipState()` overwrites the cinematic each frame on the stationary fleet).
   - **Two end-paths MUST stay split** (consensus blocking fix — see Critical gotchas): natural
     `EndCinematicPlay()` → `TrySetResult`; cancel `ForceEndCinematicToDocked(ct)` → `SetDocked` +
     `TrySetCanceled(ct)`.
   - Dock ship = `DefaultFacility` `FacilityNo == 20` (already cached at `:51`); camera target =
     `destWorldPos` (`:425`). Fake arrival time is **binder-local only** — never write fleet/store/
     network/`MoveStartUs`/real arrival fields.
4. **`QuestPresentationPipeline`** (Singleton spine).
   - `IQuestPresentationStep { int Priority; bool CanRun(req); UniTask RunAsync(req, ct); }`,
     `QuestPresentationPipeline : IQuestPresentationPipeline` (Register/Unregister, filter CanRun,
     order by Priority, run sequentially; `Debug.LogWarning` if >1 step matches one request;
     `ct.ThrowIfCancellationRequested()` **between steps AND once more after the loop**),
     `QuestPresentationRequest { MainQuestNo QuestNo; QuestPresentationTrigger Trigger; string SceneKey; }`,
     `QuestPresentationTrigger { BeforeStartDialogue, AfterStartDialogue, BeforeAccept, AfterAccept }`
     (only `BeforeStartDialogue` is WIRED now — YAGNI), `SceneKey.Homestead`.
5. **MQ1 runner + entry point + step (scene-scoped).**
   - `HomesteadMq1ArrivalCinematicRunner` (deps: `CameraFollow`, `HomesteadShipArrivalBinder`,
     `IGameplayInputBlockState`, `ISceneReadinessGate`, `ITrackStore`, `ICinematicPresentationState`):
     `ShouldPlayMq1Cinematic()` = `MainQuest.No.Value==1 && State==Ready && !Rewarded && binder.CanPlay…`;
     `CanPlay() = armedForMq1 || ShouldPlayMq1Cinematic()`; `PrepareBeforeRevealAsync(ct)`
     (atomic commit + rollback — see gotchas); `PlayAsync(ct)`; `Dispose()` exits mode.
   - `HomesteadMq1CinematicReadinessEntryPoint : IAsyncStartable` — `BeginReadiness()` registers a
     5th readiness token in the build callback; `StartAsync` calls `runner.PrepareBeforeRevealAsync`.
   - `Mq1FleetArrivalPresentationStep` (`Priority=100`) — `CanRun` = trigger/scene match +
     `runner.CanPlay()`; self-registers on `Initialize`, unregisters on `Dispose`.
6. **`MainQuestFlowService` async refactor.**
   - `TryRunReadyGate()` keeps all existing guards, then launches `RunReadyGateAsync(no, row)`:
     `await pipeline.RunAsync(BeforeStartDialogue, Homestead, ct)` → `OpenStartDialogue(no, row)`
     (existing `dialogueService.Open(...)` + `AcceptWithPendingGuardAsync` onClosed).
   - Service-owned `CancellationTokenSource`, cancelled in `OnHomesteadSceneExited()`/`Dispose()`.
   - `catch(OperationCanceledException)` → reset `isDialoguePending=false`, **do NOT open dialogue**;
     `catch(Exception)` → log + **still** `OpenStartDialogue` (presentation failure must not block the
     quest). Inject `IQuestPresentationPipeline`. MUST keep zero references to ships/cameras/binders.
7. **DI registration + deferred-HUD gating.**
   - `ProjectLifetimeScope`: register `QuestPresentationPipeline` + `CinematicPresentationState`
     Singletons. **Modify `OnHomesteadRevealed` (`:209`)**: read `CinematicPresentationState.IsActive.Value`
     (the LEVEL); if active, defer `CreatePersistentHud()` and subscribe to the false-edge (Option A,
     mirrors the existing `subscribedToReveal` latch at `:125/195`); else create inline. The
     `persistentHudCreated` once-guard at `:219` keeps it idempotent.
   - `HomesteadLifetimeScope`: register runner (Scoped) + `RegisterEntryPoint` for the step + the
     readiness entry point; add `resolver.Resolve<HomesteadMq1ArrivalCinematicRunner>().BeginReadiness();`
     to `RegisterBuildCallback` (`:85-104`).

### Critical gotchas (these cause real bugs — do not skip)

1. **Cancel-path must NOT swallow OCE (the consensus blocker).** On scene-exit mid-cinematic
   (`OnHomesteadSceneExited → cts.Cancel()`), the binder's `ForceEndCinematicToDocked(ct)` must
   `TrySetCanceled(ct)` (NOT `TrySetResult`) so the `OperationCanceledException` propagates and
   `RunReadyGateAsync` skips `OpenStartDialogue`. With `TrySetResult` the cancel becomes a normal
   completion and the **MQ1 dialogue wrongly opens on the Ocean scene** (DialogueOverlayView is
   DontDestroyOnLoad → it actually renders). Pipeline also calls `ThrowIfCancellationRequested()`
   AFTER the step loop. AC-10 / the throw-injection cancel test guards this — make it BLOCKING.
2. **Pop-in.** Arm the cinematic override **pre-reveal** (holds `Empty`); the `Update()` top branch
   prevents `ApplyShipState()→SetDocked()` from flashing the docked ship during the async gap between
   reveal and `PlayAsync`.
3. **Atomic commit / rollback.** In `PrepareBeforeRevealAsync`, do the ONLY fail-able async op
   (`await WaitUntil(dock resolved, ct)`) BEFORE the synchronous commit block (snap → arm → enter
   cinematic mode → `armedForMq1=true`). If any commit step throws, roll back ALL of: ship→`SetDocked`/
   `DisarmCinematic`, release every input key, `IsActive=false`, `armedForMq1=false`. (Camera SnapTo
   is intentionally NOT reversed — the dock is a legitimate position.)
4. **`MarkReadyOnce()` on EVERY path** (bail, throw, rollback) in `PrepareBeforeRevealAsync`'s
   `finally`, or the scene-readiness gate hangs forever. Register the token in `BeginReadiness`
   (build-callback window), NOT in `StartAsync`.
5. **Deferred-HUD reads the LEVEL, not the edge.** `OnHomesteadRevealed` checks
   `IsActive.Value` so both orderings (cinematic-already-done vs still-active at reveal) create the HUD
   exactly once.
6. **`cinematicPlayTcs?.TrySet*` invariant.** Five call sites (`Dispose`, `OnDestroy`,
   `ForceEndCinematicToDocked`, `EndCinematicPlay`, `DisarmCinematic`) rely on `?.` + `TrySet*` for
   idempotency — NO path may use non-`Try` `SetResult`/`SetCanceled`. Comment the invariant at the field.
7. **`armedForMq1` = visual commitment.** Once armed pre-reveal, the runner MUST complete the play or
   recover the ship to `Docked` (never strand `Empty` with HUD deferred). Hence `CanPlay = armed || Should`.

### Ground-truth corrections (verified — do NOT repeat the naive assumptions)

- **`EFacilityType.Port` does NOT exist** (`Cms/Enum.cs`; values Cropland..Storage, Dock=7, Ship=8).
  Dock ship = `DefaultFacility` with `FacilityNo == 20`; reuse the binder's already-resolved
  `destWorldPos` for the camera target. Do NOT write a new port-type resolver.
- **`MainQuestNo` is a typed-int struct** (`Cms/CmsType.cs`), NOT an enum — use `.Value == 1` /
  `MainQuestNos.FleetArrival`, never `MainQuestNo.No1`.
- **`MainQuestFlowService.TryRunReadyGate()` is currently SYNCHRONOUS** (opens dialogue inline). The
  async split is new work.
- **`MainQuest` IS loaded before reveal** — `LoginViewModel.LoginAsync` awaits `stateLoader.LoadAllAsync()`
  (`:173`, includes `ReqTrackStatus`) BEFORE `LoadHomesteadAsync()` (`:221`). No `WaitUntil(MainQuest != null)`
  needed on the login path (defensive guard optional).
- **The persistent HUD does NOT exist pre-reveal** — it is deferred to reveal on first login
  (`GameSceneService.DeferHudToReveal` → `ProjectLifetimeScope.OnSceneLoaded:190` →
  `OnHomesteadRevealed:209` → `CreatePersistentHud`). There is no hide-all-HUD toggle. Hence HUD
  suppression = extend the deferral (gated on `CinematicPresentationState`), NOT a hide call.

### Locked decisions (from the spec — do not re-litigate)

Code-driven (NOT CMS data-driven; ~10 tutorials → over-engineering avoided); MQ1 input lock = MAXIMUM
(movement + camera drag + zoom + shortcuts + world tap + HUD suppressed); replay on every reload while
`Ready` (no dedup state); stranding guard = armed-flag commitment; `TutorialInteractionDirector` =
Scene Scoped; trigger model = `BeforeStartDialogue` only wired now. Full rationale: see spec §"Confirmed
Decisions".

### Prerequisites

**User — CMS data:** none new for MQ1. Verify existing data only:
- The `MainQuest` `No==1` CMS row has `PrevStartDialogueNo > 0` (else the service logs + immediately
  accepts, skipping the dialogue — and the cinematic still plays, but confirm the dialogue is intended).
- A brand-new account starts at MQ1 `Ready` with the primary fleet (`FleetStore.FirstFleetIdx == 1`)
  already docked at home, and the dock ship `DefaultFacility` (`FacilityNo == 20`) exists in CMS.
- `IHomesteadShipArrivalConfig.ShipDockHoldSeconds` is set to the desired settle-hold duration
  (the slide-in is fixed at `approachSeconds = 3` per the requirement).

**Claude — during implementation:** the 7 build steps above (all code, no user action); DI
registration; a verification `[MenuItem]` runner under `Editor/Diagnostics/` (acceptable — FS1 has no
NUnit).

### Verification (Unity client — `[MenuItem]` runners + `unity-cli`, NOT NUnit)

Per cluster: `unity-cli editor refresh --compile` then `unity-cli console --type error,warning`.
Play-mode validation for the hard-to-test criteria:
- **No visible camera motion** — log camera world pos pre/post reveal; assert it equals `destWorldPos`
  at the reveal frame and is unchanged.
- **No pop-in** — `Debug.LogError` if `ApplyShipState()` is entered while `cinematicState != None`;
  assert it never fires.
- **Input fully locked incl. world tap** — assert all aggregated block bools true (incl.
  `IsWorldInteractionBlocked`, `IsZoomBlocked`) and that `FacilityClickHandler` early-returns.
- **No HUD during cinematic** — assert `persistentHudCreated == false` for the cinematic duration and
  becomes true exactly once on the `IsActive` false-edge.
- **Rollback** — inject a throw into the commit block; assert ship `Docked`, all input released,
  `IsActive == false`, `armedForMq1 == false`, and `MarkReadyOnce` still ran.
- **Cancel regression (BLOCKING)** — trigger Home→Ocean mid-cinematic; assert NO MQ1 dialogue opens on
  Ocean and the ship ends `Docked` with input released.

### Executor-verify follow-ups (non-blocking — confirm during impl)

- The `subscribedToCinematicExit` latch + `OnCinematicActiveChanged` handler are never unsubscribed;
  confirm lifetime is harmless under a Home→Ocean→Home-while-`Ready` replay cycle (the
  `persistentHudCreated` once-guard at `ProjectLifetimeScope.cs:219` absorbs duplicates).
- Confirm the Ocean→Home-while-MQ1-`Ready` re-entry path is unreachable before MQ1 dialogue accept
  (the deferred-HUD suppression does not cover that non-deferred entry; if reachable, add a hide-all
  fallback gated on `CinematicPresentationState`).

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
