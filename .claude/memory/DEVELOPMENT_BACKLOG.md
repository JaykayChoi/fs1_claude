# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. (For cross-cutting deferred tasks bound to
trigger conditions — "before live launch", "before implementing X" — see `TODO.md` instead.)

---

## Track / MainQuest (japchae track port — server slice + client TrackStore + Steam offline)

Port the japchae track-system skeleton into fs1 and implement **MainQuest** (fs1's version of
japchae's guide quest) as a complete server vertical slice — `/track/status`, GetItem progress
accumulation, play-track pre-accumulation (`UsePlayTrack`), `/track/mainquest/reward` — plus a
client **TrackStore** fed by `ReqTrackStatus` in the post-login chain, and Steam-offline parity
(status load + accumulation). fs1 uses a single `TrackingType` enum (no japchae `QuestType`
mapping layer).

- **Status:** consensus plan complete and review-approved (Architect REVISE → 11 items applied;
  Critic APPROVED → 4 notes applied; 13/13 citation spot-checks verified). Ready for
  implementation. Execution itself was NOT started.
- **Plan (primary implementation doc):** `.omc/plans/track-mainquest-impl.md` — phases A–H with
  file:line targets, RALPLAN-DR options, risks, verification gates, ADR. **Read this first; it is
  the execution source of truth.**
- **Spec (requirements + decision evidence):** `.omc/specs/deep-interview-track-mainquest.md` —
  user-locked decisions R1–R10, tracking-type semantics, acceptance criteria (11), japchae↔fs1
  reference maps, test plan rationale.
- **Review records:** `.omc/state/architect-review-track-mainquest.md`,
  `.omc/state/critic-review-track-mainquest.md`.
- **Reference source:** `reference/old_japchae/go` — `lobbyd/route/track/` (status.go,
  guide_quest_reward.go, track.go), `lobbyd/world/wtrack/` (track.go, guide_quest.go,
  play_track.go), `lobbyd/wdb/track.go`, `lobbyd/genv/track.go`, `cms/support_track.go`,
  `lobbyd/route/cheat/cheat.go:742-782` (guideQuestGoTo). fs1 has the same structure block-commented
  file-for-file, already module-renamed (`fs1/`, `Hero`→`User`) — restore fs1's comments, consult
  japchae for behavior.
- **Scope (this slice):** server = full MainQuest feature (status + accumulation + play tracks +
  reward + cheat goto + kaiju); client = TrackStore + `ReqTrackStatus` only (NO reward call, NO
  quest UI, dialogue columns unused); Steam = SQLite tables + `LocalTrackBackend` status load +
  offline accumulation (NO offline reward). Untouched japchae subsystems (festival/pass/event/
  day-mission/hunt/achievement/coupon/quest-group) stay commented as-is.

### Working-tree state a fresh session MUST know

The CMS prerequisites are **already done and sitting UNCOMMITTED in the working tree** (user-made,
verified compiling — do not redo, do not revert):

- `go/codegen/schema/cms_type.yml` — `use_play_track: bool` added to `main_quest`
- `go/cms/data/MainQuest.csv` + `FS1/Assets/Editor/CmsRawData/MainQuest.csv` — `UsePlayTrack`
  column (both rows `0`)
- `go/cms/cms_gen.go` / `FS1/Assets/Scripts/Cms/Cms.cs` — `FMainQuestRow.UsePlayTrack`
- `go/cms/enum_gen.go` / `FS1/Assets/Scripts/Cms/Enum.cs` — `TrackingTypeGetItem = 2` (Max=3);
  also carries a pre-existing `EFacilityState` cleanup (Building/Producing removed — zero
  references, safe, was a lagging enum.yml regen)
- Plus codegen side-outputs (`CmsMainQuestTable.asset`, `Editor/Cms/*`)

So: CMS/enum codegen is DONE; only **proto + error codegen** remain (plan phase A). Relevant
packages build clean (`go build ./lobbyd/... ./cms/... ./proto/c2l/... ./proto/l2c/... ./proto/co/...
./botm/kaiju/... ./serr/...`); pre-existing breakage in `botm/ps`, `botm/bot`, `proto/botm2v`,
`proto/botv2m` is unrelated legacy ("Needs cleanup" folders) — ignore it.

### Locked decisions (R1–R10 — do NOT re-litigate; evidence in the spec)

| # | Decision |
|---|---|
| R1 | Missing `main_quests` row on `track/status` → **japchae lazy**: memory defaults to quest 1, NO insert on status; first DB write is the progress/reward upsert |
| R2 | `play_tracks` persists via **deferred flush** online (dirty flag → session periodic/logout flush); **same-tx** offline |
| R3 | GetItem hook sites = **mail receive/receiveAll + cheat item + facility buy**; `default~` grants excluded; standing rule goes into GO_RULE.md (every future acquisition path must hook). **Audited at HEAD: this set is COMPLETE for active code** — `item/opt.go` and `user/comeback.go` are fully `/* */`-commented (comeback grants rebate diamonds → future hook site when restored; likewise shop/checkin/port-trade/facility-collect when they land) |
| R4 | Track-not-loaded → **restore `PendingTrackDiffs`**, fixing japchae's arg-order bug (resolver passes `Cond1` into `addCnt`; correct order: `(s, p.TrackingType, p.Added, p.Cond1, p.Cond2, diff)`) |
| R5/R6 | **Steam included**: status load + accumulation; offline reward deferred |
| R7 | CMS prerequisites already in working tree (above) |
| R8 | Unused japchae subsystem comment blocks **stay as-is** |
| R9 | Test plan 1–8 + restore `cheat_guide_quest_go_to` as `cheat_main_quest_go_to` (enables reward integration test — current CSV has no completable quest: row 1 Production=TODO, row 2 HasItem) |
| R10 | CMS rows appended after full completion → resume at **next sequential** quest (japchae's jump-to-last is a quirk; do not copy) |

### Tracking-type semantics (core logic)

| Type | Kind | Progress source | Reward validation |
|---|---|---|---|
| Production=0 | current-state | TODO (count source undesigned) | always incomplete + `// TODO` |
| HasItem=1 | current-state | live inventory of `ConditionValue1` | `inv >= QuestCount` at reward time |
| GetItem=2 | accumulating | hook on acquisition; `ConditionValue1`=ItemNo exact match | `count >= QuestCount` |

Accumulation: (1) current-quest count when `GetItem && !UsePlayTrack && !Rewarded && cond match`,
cap `QuestCount`; (2) play_tracks for the **static CMS-derived key set** — ALL MainQuest rows with
`UsePlayTrack && accumulating`, future quests included (pre-accumulation is the point); key format
`"type:cond1:cond2"`. A `UsePlayTrack` quest reads progress from play_tracks, not its own count.
Production/HasItem are fs1-original — japchae's enum starts at GetItem; only the GetItem path is a
true port.

### Must-not-miss gotchas (found in consensus review — each silently breaks if skipped)

1. **`GWdbUpdatePlayTrack` declaration is ALREADY LIVE** at `go/lobbyd/genv/genv.go:56` — do NOT
   redeclare when restoring `genv/track.go` (duplicate declaration = compile error). Uncomment the
   assignment at `go/lobbyd/world/world.go:62`.
2. **`wtrack.Init()` restore**: uncomment `go/lobbyd/lobbyd.go:22` (import) + `:176` (call). Missed
   → play-track key set never builds → ALL play-track accumulation silently no-ops.
3. **Facility-buy GetItem keys on the backing item**: `facilityRow.ItemNoRow.No` (used at
   `route/facility/buy.go:41`), NOT `FacilityNo` — online D4 and offline G4 both.
4. **Proto IDs are positional** (template `struct_gen_go.tmpl:41` assigns by YAML list index).
   Shipped client has `C2L TrackStatus=148`, `TrackGuideQuestReward=140`, `CheatGuideQuestGoTo=40`,
   `C2lMax=149`. Rename entries **in place** (`track_guide_quest_reward`→`track_main_quest_reward`,
   `cheat_guide_quest_go_to`→`cheat_main_quest_go_to`); never insert/reorder. Verify IDs unchanged
   after codegen (Go + C#). Error codes in `error.yml` are positional too — append at END (max=33).
5. **MainQuestArr ordering invariant**: `MainQuestArr[0]`-defaults and the R10 `No+1` advance assume
   consecutive ascending Nos from 1 — port japchae's test (`cms/cms_test.go:1748-1755`) and guard
   `cms.MainQuest[No+1] != nil` in `RefreshMainQuest`.
6. **Cheat stub adapt**: fs1 `route/cheat/cheat.go:72-90` has the GetItem hook commented in place,
   but it references `genv.NewTrackDiff(s, cms.QuestDomainGlobal)` (fs1 signature is no-arg) and a
   `TrackingTypeSpendItem` branch (type doesn't exist) — adapt, don't paste verbatim.
7. Client `L2C.TrackStatus` + `C2L TrackStatus=148` already exist in generated client code
   (`Network/C2L_gen.cs:169`, `L2C_gen.cs:1639`) — after l2c.yml gains `main_quest`, regen updates
   them; no manual edits to `*_gen.cs`.

### Key fs1 anchors (verified file:line)

- `genv/store.go:261` (`PendingTrackDiffs`) + `:276` (`Track`) commented; `NewStore()` init `:418`
- `route/session.go:54` — `// track.Route(secure)`; `session/session.go:715` — `flushDirtyStore`
  body commented (manager periodic loop `:938` + logout `:608` already call it)
- Status handler symbols all LIVE: `gconf.ResetCycleHour` (gconf.go:215), `timeop.TimeAtHour`
  (timeop.go:39), `server.GetAge` (social/server/server.go:305), `User.RegServer` (genv/user.go:120)
- Client patterns: `Models/FleetStore.cs` (store), `Network/Clients/ILobbyClient.cs` +
  `LobbyClient.cs` (`[Idempotent]` + `SendWithRetry`), `NetworkConfig.Routes`,
  `Backend/Remote/RemotePostLoginGameStateLoader.cs:31` (add track after mail),
  `ProjectLifetimeScope.cs` register ~:460 / eager resolve ~:958
- Steam recipe: `.claude/rules/LOCALBACKEND.md` §6; `LocalItemModel` shared-singleton anchor
  `ProjectLifetimeScope.cs:671`; new SQLite migration appends after `Migration_0001` (chain is a
  single rewritten baseline); update `SQLITE_SCHEMA.md`
- Tests: kaiju `prepareDevToPlay`/`removeKaijuFromDb` + FS1-CLEANUP markers
  (`go/lobbyd/wdb_test.go::removeTestAccount`, `go/integration/harness/cleanup.go` — separate
  module, not covered by root `go build ./...`); client Editor runners pattern
  `Editor/Diagnostics/RunItemStoreBusinessTests.cs`, offline `RunLocalItemLoadTests` +
  `LocalBackendTestSupport` drain helpers (run one at a time, `RunBootDiSmoke` last in play mode)

### Prerequisites before implementation

**User:** none — all CMS data work is already in the working tree (see above).

**Claude (all during implementation, per plan phases A–H):** proto descriptors
(`co.main_quest` type, `l2c.track_status` `main_quest` field, in-place renames) + `error.yml`
append (`quest_incomplete`, `already_rewarded`) + proto codegen; GO_RULE.md updates (locking order
`13. main_quests`, `14. play_tracks` BEFORE writing tx code, + the R3 GetItem-hook standing rule);
server restoration B–E; client F; Steam G; tests/docs H. Definition of done = the spec's 11
acceptance criteria + the plan's Verification Steps (build gate, ID diff, `go test`, unity-cli
compile, Editor runners all `0 failed`). Post-landing: Fix GO_FRAMEWORK.md's stale L5/L6 note
(route importing `social/server` is established convention).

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
