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

## Trade Sell API + UI (교역소 판매)

End-to-end sell flow for the 교역소 (trade post), built as the structural **inverse of the shipped
`trade/buy` flow** at every layer: Go server (`go/lobbyd`), the kaiju test-bot mirror
(`go/botm/kaiju`), and the Unity client (`FS1/Assets/Scripts`). Also extends `trade/buy` to return
the port's market goods list and makes the client cache `port_goods` per port. Selling decrements
first-fleet cargo and credits gold to the player's vault.

- **Status:** design + consensus plan complete, ready for implementation. **Zero code applied.**
- **Spec:** [`.omc/specs/deep-interview-trade-sell.md`](../../.omc/specs/deep-interview-trade-sell.md)
  — requirements, acceptance criteria AC-1..AC-22, constraints, non-goals, ontology (deep-interview
  output, ambiguity 11%).
- **Plan:** [`.omc/plans/trade-sell-consensus-plan.md`](../../.omc/plans/trade-sell-consensus-plan.md)
  — **read this first to implement.** Self-contained: per-component steps with file:line anchors,
  RALPLAN-DR decision rationale, ADR, test plan, risks, and the consensus changelog. Architect +
  Critic reviewed and approved; required changes already merged.
- **Review records (background):** `.omc/state/architect-review-trade-sell.md`,
  `.omc/state/critic-review-trade-sell.md`. Explore anchors:
  `.omc/state/deep-trade-{server,client}-explore.md`.

### Scope (8 components, build in this order — codegen FIRST)

1. **C0 — Proto + codegen.** `c2l.trade_sell{port_no, goods_no, price, count}`;
   `l2c.trade_sell{port_no, fleet, item_diff, track_diff(no-op), goods}`; add `port_no`+`goods`
   (`array.co.port_goods`) to `l2c.trade_buy`; add `port_no` to `l2c.trade_port_status`. Edit the
   `go/codegen/protopro/desc/*.yml` descriptors, then run `go/codegen/codegen.exe` (regenerates BOTH
   Go and Unity `*_gen` — never hand-edit generated files).
2. **C1 — Server buy extension.** `handleBuy` returns `port_no`+`goods`; extract a shared
   `computePortGoods` helper from `handlePortStatus`; `handlePortStatus` also sets `port_no`.
3. **C2 — Server `handleSell`** (new `route/trade/sell.go`, `POST /secure/trade/sell`): inverse of
   `buy.go`. Gates: first fleet within port entry distance + not mid-move (→ `port_too_far`); goods
   + count exist in first-fleet cargo (→ specific toast code); server price == `req.price` (→
   `trade_price_changed`). Decrement cargo **preserving `AverageCost`** (drop slot at 0), credit gold
   `price×count` to vault via `item_diff`. Comments `// TODO: 교역품 구매 가격 구현` (price is temp
   `goods.BasePrice`) and `// TODO trade: 이익만큼 경험치 지급`.
4. **C3 — `SaveTradeCargo` TX** (rename `SaveTradeBuy`; both handlers call it). Lock order
   vaults/items(8) → fleets(11) → main_quests(14); memory mirror after commit.
5. **C4 — kaiju mirror.** Add `ReqTradeSell`/`onTradeSell` to `go/botm/kaiju/trade.go` (this is what
   "localbackend parity" means — see decision below).
6. **C5 — Go tests** (`go/lobbyd/trade_test.go`): happy path, price mismatch, no-cargo/insufficient,
   too-far, buy-returns-port_goods; full-stack-sell slot-removal is **mandatory**.
7. **C6/C7 — Client store + backend.** `TradeStore` → `Dictionary<int portNo, List<PortGoods>>`,
   subscribe to `TradePortStatus`+`TradeBuy`+`TradeSell`, overwrite per `res.PortNo` (keep a
   backward-compatible current-port `Goods` accessor); add `ITradeBackend.SellAsync` →
   `RemoteTradeBackend` → `LobbyClient.ReqTradeSell` → `/secure/trade/sell`. Classify `TradeSell` in
   `RewardPopupClassification.NotRewarding`.
8. **C8 — Client sell UI.** Replace the empty Sell-tab placeholder in `MarketPopupView` with a
   sellable-goods list; tapping a row opens a new `MarketSellPopup` (View+VM+Factory+prefab mirroring
   `MarketBuyPopup`) → `SellAsync`. Register in `ProjectLifetimeScope`. After each C# batch, refresh +
   compile via `unity-cli`.

### Locked decisions (do not re-litigate — already consensus-ratified)

- **"go/localbackend 구현" = the kaiju test-bot mirror.** There is **no** `go/localbackend` package
  and **no** Unity `LocalTradeBackend` (trade is hidden in `FS1_STEAM_RELEASE`; only
  `RemoteTradeBackend` exists). The only mirror that exists is the kaiju bot the tests rely on
  (`go/botm/kaiju/trade.go`). This drops the literal request wording — flagged here for the record.
- **Price-changed toast is delivered via the standard auto error path, NOT an explicit
  `ToastMsg.Show`.** Sell mirrors buy's fire-and-forget call; `trade_price_changed` is `handle:toast`
  and auto-toasts via `NetworkClientBase.HandleError`. The text "가격이 변경되었습니다" lives in the
  `ServerError` localization table (never a hardcoded C# string).
- **Client sell-list cargo→goods mapping is deterministic:** intersect the port's tradable goods set
  (`GoodsForPort(portNo)`) with cargo by `ItemNo`, emit one row per `GoodsNo` — because one
  `item_no` can back multiple goods rows (1:N).
- **`AddStackItemToDiff`** is added as the new symmetric gold-credit helper (no existing stack-credit
  helper); `port_goods` (price/percent/buyable_count) stays placeholder until 시세 pricing lands.

### Prerequisites before implementation

**User — CMS / localization data (Claude must NOT invent — flag and wait):**

1. **`ServerError` localization entry** keyed by the `trade_price_changed` CodeStr, KO
   `"가격이 변경되었습니다"` (+ EN), if that table is user-managed CMS data. Without it the player
   sees the raw code string on a price mismatch.
2. **If a new "goods/count not in cargo" error code is added** (e.g. `trade_no_cargo`) — its own
   `ServerError` KO/EN string too. (An existing `handle:toast` code may suffice; confirm at
   implementation time.)

**Claude — no user action (done during implementation):** all proto/error descriptor edits +
codegen, the server handler/TX, the kaiju mirror, Go tests, and the entire Unity client store +
backend + sell UI (incl. the new `MarketSellPopup` prefab via `unity-cli`).

### Related

- **Trade goods price (시세)** section above — once dynamic pricing + real sell-quantity tracking
  land, the `port_goods` values this feature plumbs through (currently `BasePrice`/100/100
  placeholders) become meaningful, and the temp `goods.BasePrice` price source is replaced.

---

## Load / Unload Cargo API + UI (함대 화물 적재·하역)

Full-stack feature to move **goods-category** items between the player's itemstore (창고) and the
first fleet's `fleets.cargo` (선창), with weighted-average acquisition-cost tracking. Three server
APIs (`item/loadCargo`, `item/unloadCargo`, `item/unloadAllCargo`), a new cross-cutting itemstore
`average_cost` field, the Unity client (ports + network + stores), and a drag-to-move StoragePopup
UI with a quantity-input popup and a "모두 하역" (unload-all) button. Built to mirror the shipped
`trade/buy` write-API skeleton at every layer; LocalBackend offline mirror included.

- **Status:** design + consensus plan complete, ready for implementation. **Zero code applied.**
- **Spec:** [`.omc/specs/deep-interview-cargo-load-unload.md`](../../.omc/specs/deep-interview-cargo-load-unload.md)
  — requirements, resolved decisions, acceptance criteria, ontology (deep-interview output,
  ambiguity ~9%).
- **Plan:** [`.omc/plans/cargo-load-unload-plan.md`](../../.omc/plans/cargo-load-unload-plan.md)
  — **read this first to implement.** Self-contained: 32 ordered steps (groups A–G) with file:line
  anchors, RALPLAN-DR rationale, 3-scenario pre-mortem, expanded test plan, ADR, risks, and the
  consensus changelog. DELIBERATE consensus — Architect SOUND + Critic APPROVED; all required
  changes already merged.
- **Review records (background):** `.omc/state/architect-rereview-cargo.md`,
  `.omc/state/critic-rereview-cargo.md`.
- **Explore anchors:** `.omc/state/explore-cargo-api.md` (server trade/buy + cargo patterns),
  `.omc/state/explore-avgcost.md` (the single grant chokepoint), `.omc/state/explore-client-storage.md`
  (StoragePopup + LocalBackend + client network).

### Scope (build in this order — codegen FIRST, then verify each layer before the next)

- **(A) Server proto + codegen.** Add `c2l` requests `FItemLoadCargo{FleetIdx,ItemNo,Count}`,
  `FItemUnloadCargo{FleetIdx,ItemNo,Count}`, `FItemUnloadAllCargo{FleetIdx}`; `l2c` responses
  `FItemLoadCargo{Fleet,ItemDiff}`, `FItemUnloadCargo{Fleet,ItemDiff,TrackDiff}`,
  `FItemUnloadAllCargo{Fleet,ItemDiff,TrackDiff}`. Edit `go/codegen/protopro/desc/*.yml`, run
  `go/codegen/codegen.exe` (regenerates BOTH Go and Unity `*_gen` — never hand-edit generated files).
  Reuse existing error codes (`port_too_far`, `fleet_cargo_full`, `CodeInsufficientItem`,
  `CodeInvalidParam`); append to `error.yml` only if none fit.
- **(B) Server average_cost infra + migration.** Add `AverageCost int32` to `genv.FStackItem`,
  `IncomingCost int32` to the grant action input, `BlendedAverageCost int32` to
  `FItemActionIncStack`. Inject the weighted-average blend at the single chokepoint
  `finalizeItemActionInc` (`witem/item.go:586`). New migration adds `average_cost INT NOT NULL
  DEFAULT 0` to the `items` table; update `.claude/rules/MYSQL_SCHEMA.md`. Author
  `witem/item_avgcost_test.go` (no test file exists in that package today).
- **(C) Server 3 handlers + wdb + routing.** New `route/item/{load_cargo,unload_cargo}.go` mirroring
  `trade/buy.go` validation order; `wdb/item_cargo.go` mirroring `SaveTradeBuy` (lock order
  items → fleets → main_quests, single tx); register routes in `route/item/item.go`. Author
  `route/item/*_test.go`.
- **(D) Client codegen types.** Confirm the 3 request/response DTOs and `co.Fleet.Cargos`
  (`FleetCargo{ItemNo,Amount,AverageCost}`) in `FS1/Assets/Scripts/Network/` (produced by step A).
- **(E) Client backend ports.** New `ICargoBackend` + `RemoteCargoBackend` / `LocalCargoBackend`
  (+ `LocalCargoDatabase`) / `CargoBackendResolverForDev`, registered by build mode in
  `ProjectLifetimeScope` (ports-always). LocalBackend mirrors server validation **and** the
  average_cost blend.
- **(F) Client stores / network.** `ILobbyClient`/`LobbyClient` Req methods + `NetworkConfig` routes;
  `ItemStore` auto-applies `ItemDiffEvent`; `FleetStore` raises `FleetsChanged`.
- **(G) StoragePopup UI.** Per-goods-cell PointerDown/Move/Up drag manager (mirror
  `ScrollViewDragScroll`, goods cells only) → **quantity-input popup** on drop; wire the existing
  `storage-popup__sh-moveall` button → `unloadAllCargo` (ProductionPopup `GetAllProducedItems`
  precedent). Files live at `FS1/Assets/Scripts/{Views,ViewModels}/Storage/` and
  `FS1/Assets/Scripts/UI/Storage/` (uxml/uss already exist — extend). Refresh + compile via
  `unity-cli` after each C# batch.

### Locked decisions (do not re-litigate — consensus-ratified)

- **average_cost is an ABSOLUTE value — never persist it through the delta-accumulating IncStack
  builder.** `saveItemsBatch` uses `amount = amount + VALUES(amount)` (`wdb/item.go:299`); riding
  `average_cost = VALUES(...)` on it corrupts the merge path. Persist via a standalone absolute
  `batch.ModifySingle("UPDATE items SET average_cost = ? WHERE user_id=? AND item_id=?")`, mirroring
  the DecStack precedent at `wdb/item.go:268`. **This was the BLOCKING defect the consensus caught.**
- **Blend is computed ONCE in the first pass of `finalizeItemActionInc`.** That function has a
  re-entrancy guard `if ia.Id != cms.ItemIdInvalid { break }` (`item.go:603`) and can be called
  multiple times — compute `BlendedAverageCost` only in the first-pass block (alongside the `ia.Id`
  assignment), reading old cost from `AppliedGroup().ToStackItem().AverageCost` and totalOwned from
  `item.go:593`. `saveItemsBatch` and `applyItemActionIncStack` only **copy** the blended value.
- **incomingCost rule.** ONLY `unloadCargo`/`unloadAllCargo` grants pass the cargo slot's
  `AverageCost` as incomingCost. Every other acquisition path (GetProducedItems, mail, quest reward,
  defaults, drop, cheat, facility buy, all-produced batch) passes incomingCost = 0 (Go zero value —
  no per-caller code change). Hard preconditions in finalize: if `oldCost==0 && incomingCost==0` →
  result 0 (short-circuit; this is also the perf answer for the all-grants path); if
  `oldAmount+addAmount==0` → 0 (div-by-zero guard). Blend formula (int64 intermediates, truncating,
  identical to `mergeCargo` `buy.go:229`; `FItem.Amount` is `int`, cast explicitly):
  `blended = (oldAmount*oldCost + addAmount*incomingCost) / (oldAmount+addAmount)`.
  Worked example (acceptance): cost 100 × 100 qty + acquire(cost 0) × 100 → cost 50 × 200 qty.
- **load reuses `mergeCargo` (`buy.go:229`)** — it already blends `AverageCost` into the destination
  cargo slot; pass `unitPrice = source itemstore stack average_cost`. The consumed itemstore stack's
  remaining `average_cost` is unchanged. load does **NOT** track quests (cargo row, like trade/buy).
- **unload tracks GetItem quests; load does not.** `unloadCargo`/`unloadAllCargo` accumulate
  `wtrack.AccumulateToDiff(s, TrackingTypeGetItem, count, int(itemNo), 0, trackDiff)` keyed per-itemNo,
  PRE-mutation, one merged trackDiff in the single tx (rule-compliant per GO_RULE.md; document keying
  in the handler header). Response includes trackdiff only when `HasChange()`.
- **Position gate:** moving (non-stationary) fleet → `CodePortTooFar` (`buy.go:110` pattern); only
  docked fleets may load/unload. **Capacity:** reuse `FLEET_CARGO_MAX = 100` (`buy.go:24`) — export
  the const into `genv` (L1) so both `route/trade` and `route/item` import downward; `count>0`
  precondition also guards `mergeCargo`'s divisor. **Goods-only:** facility/unique/other →
  `CodeInvalidParam`; drag enabled on goods cells only. **Unload storage capacity** is auto-gated by
  `ValidateOptionalDiff()` (`witem/storage.go`) — no per-route check.
- **LocalBackend must use the same absolute-write + identical blend helper** (cost-0 short-circuit +
  div-by-zero guard) or online/offline diverge. **unloadAllCargo is a batch server API** (one atomic
  tx, one storage-capacity validation over the merged diff) — not a client loop.
- **Truncation drift over repeated load/unload round-trips is ACCEPTED** (matches existing
  `mergeCargo` trade/buy behavior). Add a ±1 drift-bound round-trip test exercising both blend paths
  (mergeCargo on load, finalize on unload).

### Prerequisites before implementation

**User — none required.** Reuses the existing goods CMS category and existing error codes. The only
possible user touch: if a brand-new `handle:toast` error code is added (none planned), its
`ServerError` KO/EN localization string would be user-managed CMS — flag and wait, do not invent.

**Claude — no user action (done during implementation):** all proto descriptor edits + codegen, the
`items.average_cost` migration + `MYSQL_SCHEMA.md` update, the average_cost chokepoint infra, the 3
handlers + TX + routing, Go tests, and the entire Unity client (ports, network, stores, drag UI +
quantity popup + unload-all button, LocalBackend mirror) verified via `unity-cli`.

### Related

- **Trade Sell API + UI** section above — sibling cargo↔vault flow built on the same `trade/buy`
  skeleton; the `AverageCost`-preserving cargo decrement it specifies (C3) is the same field this
  feature populates. If both land, keep the cargo `AverageCost` semantics consistent across them.

---

## Use Cargo for Item Consumption (선창 fallback when docked)

When the player consumes **stackable goods materials** for a facility action, allow the consume to
draw from the **first fleet's cargo hold (선창, `fleets.cargo`)** as a *fallback* — but only when the
itemstore is short AND FirstFleet is **docked at homestead CMS port No.1**. Order is **itemstore
first, shortfall from cargo**. Cargo is **never transferred** into the itemstore (no auto-load); the
goods are consumed in place, so `items` + `fleets` are updated atomically and the updated fleet
reaches the client only when cargo actually changed. Three surfaces: **Go server (lobbyd)**, **Unity
client display** (red-coloring in 2 spots), and the **Steam offline LocalBackends**.

- **Status:** design + consensus plan complete (Architect SOUND + Critic APPROVED, 2 iterations),
  ready for implementation. **Zero code applied.**
- **Spec:** [`.omc/specs/deep-interview-use-cargo-items.md`](../../.omc/specs/deep-interview-use-cargo-items.md)
  — requirements, resolved decisions, acceptance criteria, technical context, ontology
  (deep-interview output, ambiguity ~8%).
- **Plan:** [`.omc/plans/use-cargo-items-plan.md`](../../.omc/plans/use-cargo-items-plan.md)
  — **read this first to implement.** Self-contained: per-surface steps (A server / B client / C
  offline) with file:line anchors, the lock-order resolution, RALPLAN-DR rationale, ADR, risks,
  verification steps, and the consensus changelog.
- **Review records (background):** `.omc/state/architect-review-use-cargo.md`,
  `.omc/state/architect-review-use-cargo-2.md`, `.omc/state/critic-review-use-cargo.md`,
  `.omc/state/critic-review-use-cargo-2.md`.
- **Explore anchors:** `.omc/state/explore-server-items-cargo.md` (server itemstore/cargo/saves),
  `.omc/state/explore-docking-storage.md` (정박 condition + storage popup),
  `.omc/state/explore-facility-ui-counts.md` (client material-count read sites),
  `.omc/state/explore-offline-cargo-backend.md` (Steam LocalBackend mirror).

### 정박 (docking) definition — the gating condition

- **Client + offline (precise):** FirstFleet's `TargetPosX/Y` within squared-distance ≤
  `OceanConstants.HomeRadiusSqTiles` (16 = 4 tiles) of CMS port **No.1** — this is exactly the
  condition `StoragePopupViewModel.IsFirstFleetAtHomestead()` uses to show the 선창 panel, so
  "선창 보이면 = 선창 사용 가능".
- **Server (rough guard, authority):** `wfleet.RoughPortDistance` over `fleet.PosX/PosY` (4.0-tile
  Euclidean) + stationary check, against port No.1 resolved from CMS. Intentionally looser than the
  client (PosX/Y is the frozen leg-start until the `/fleet/arrive` ACK), so just after a fleet arrives
  home the client may show 선창 while the server briefly rejects — accepted.
- Documented via **shared-function header comments** (server `wfleet` helper, client `StoragePopupVM`
  helper, offline `LocalFacilityBackend` helper) + a **short MD pointer** (no standalone deep doc).

### Scope (4 facility consume sites — do the lock-order step FIRST)

Applies to the four callers of `witem.ConsumeStackItemToDiff` that consume goods materials. **Excludes**
`trade/buy` (consumes gold = vault type, never cargo) and `cheat`.

- `go/lobbyd/route/facility/buy.go:58` (building purchase materials)
- `go/lobbyd/route/facility/add_produced_count.go:130` (production recipe materials)
- `go/lobbyd/route/facility/facility.go:185` (settleAllFacilities — batch settle materials)
- `go/lobbyd/route/facility/level_up_storage.go:92` (storage level-up materials)

**Step 0 — Canonical lock order (BLOCKING, do first).** `GO_RULE.md`'s numbered RDB lock list is
missing `fleets` entirely, yet `SaveTradeBuy`'s header comment self-asserts "fleets is lock rank 11"
(colliding with `facilities`=11). Define **`fleets` after `ships`, before `main_quests`** →
canonical `items(8) → facilities(11) → … → fleets → main_quests`. Update `GO_RULE.md`'s numbered
list, fix the stale `SaveTradeBuy` comment, and mirror the order in the offline
`LocalFacilityDatabase` lock-order comment. Subsequence proof: `SaveTradeBuy` (items→fleets→
main_quests, no facilities) is a strict subsequence of the facility shape (items→facilities→fleets→
main_quests) — same relative order, deadlock-free. Place the cargo `UPDATE fleets` strictly **after**
each save's facility-table write.

**Surface A — Go server (lobbyd):**

- **A1 docking helper:** new `wfleet.IsFirstFleetDockedAtHomestead(store)` (rough PosX/Y guard, port
  No.1 from CMS). **Do NOT refactor `trade/buy`** to call it — `trade/buy` checks the client-sent port,
  not homestead No.1.
- **A2 cargo helpers** (pure, unit-tested) in `go/lobbyd/genv/fleet.go`: `cargoAmountByNo(...)`;
  `decrementCargo(...) ([]FFleetCargo, bool)` — slot Amount reduced, **AverageCost preserved**, slot
  removed at 0, empty marshals to SQL NULL.
- **A3 combined availability + consume helper** (`go/lobbyd/world/witem/cargo_fallback.go`):
  `available = inventory CountByNo + (docked ? cargoAmountByNo : 0)`; insufficient → existing
  `FItemDiff` insufficiency path (`CodeInsufficientItem`, no new code path); `invPart = min(need,
  inv)`, `cargoPart = need - invPart`, **assert `invPart + cargoPart == need`**; call
  `ConsumeStackItemToDiff` with `invPart` (NOT full amount); inventory part still flows through
  `witem.ValidateDiff` exactly as today. Returns `(itemDiff, newCargo, cargoChanged)`.
- **A4 saves:** add ONE shared `appendCargoUpdate(batch, userId, fleetIdx, newCargo)` snippet; extend
  each of the **four bespoke saves** (`SaveFacilityBuy`, `SaveStorageLevelUp`,
  `SaveFacilityAddProducedCount`, `SaveFacilityStatusBatchSettlement`) with a nil-safe `(newCargo,
  cargoChanged)` tail. **Not a single shared save.** `cargoChanged=false`/nil ⇒ byte-identical to today.
- **A5 handlers:** in each of the 4 sites **REPLACE** (do not supplement) the full-amount
  `ConsumeStackItemToDiff` with the A3 helper; pass `(newCargo, cargoChanged)` to the save; mirror
  memory post-commit (`witem.ApplyToInventory` + `fleet.Cargo = newCargo`).
- **A6 settle batch** (`settleAllFacilities`): extend `ownedByNo` to add docked cargo and add a
  cumulative **`consumedCargo` map** (mirroring `consumed`) so facility B sees the cargo facility A
  drew — prevents intra-batch double-spend. One merged cargo delta → one `appendCargoUpdate` → one Fleet.
- **A7 proto:** add an optional `fleet` field (`co.fleet`) to the four l2c responses (`facility_buy`,
  `facility_add_produced_count`, `facility_level_up_storage`, `facility_status`) in
  `go/codegen/protopro/desc/l2c.yml`; populate only when `cargoChanged`; run `go/codegen/codegen.exe`
  (regenerates Go + Unity `*_gen` — never hand-edit generated files).

**Surface B — Unity client display (red-coloring ONLY; 정산/창고증설 UIs unchanged):**

- **B1** extract `StoragePopupViewModel.IsFirstFleetAtHomestead()` into a reusable client docking helper
  (TargetPos ≤16, port No.1); repoint the storage popup to it.
- **B2** client combined-availability helper: `itemStore.GetItemAmount(itemNo) + (docked ?
  FirstFleet cargo amount : 0)`; inject `IFleetStore` where missing.
- **B3** color **red on insufficiency** (display-only, non-blocking — server stays authoritative) in
  exactly two spots: the **BottomTray** facility-build cost text (`BottomTraySection.cs`
  `OnBuyFacilityClicked` path; no client check exists today — add one) and the **ProductionPopup**
  required-material count text (`ProductionPopupView.cs:338-342`).

**Surface C — Steam offline (mirror of A in `LocalFacilityBackend`):**

- **C1** inject `LocalFleetModel` into `LocalFacilityBackend` (ctor + DI in `ProjectLifetimeScope`);
  offline docking helper using the **same TargetPos ≤16 formula as B1** against the `Secure*` model
  (NOT the exact-equality snippet in `explore-offline-cargo-backend.md` §4; NOT the Store).
- **C2** `LocalFleetModel.ApplyCargoSpend(...)` (parse `CargoJson`, decrement, AverageCost preserved,
  slot removed at 0); combined availability via `LocalItemModel.OwnedAmount`/`HasStack` + cargo.
- **C3** atomic offline persist inside each consume's existing `RunInTransactionAsync`: `UPDATE
  fleets SET cargo=?` in canonical order `items → facilities → fleets`; post-commit `SpendStack` +
  `ApplyCargoSpend` + one `BackupVerifiedAsync`. SettleAllFacilities needs the same `consumedCargo`
  extension as A6.
- **C4** publish the updated fleet (reuse existing `FleetStatus`/`Fleet` generated type, **not** the
  A7 per-response field) so `FleetStore` refreshes — **ship-roster guard:** `HandleFleetStatus`
  replaces the fleet list, so do not blank `Ships`; confirm merge-vs-replace and use a narrower upsert
  (`TradeBuy` silent-refresh path `FleetStore.cs:193-208`, or a `FleetCargoChanged { Fleet }` event)
  if it replaces. Store stays a pure cache (STEAM rule).

### Locked decisions (do not re-litigate — consensus-ratified)

- **Cargo fallback, not transfer.** Goods are consumed in place; never auto-loaded into itemstore.
- **Canonical lock order `items → facilities → fleets → main_quests`** (fleets after ships, before
  main_quests). Documented in `GO_RULE.md` + offline; `SaveTradeBuy` comment fixed.
- **Four bespoke saves + one shared `appendCargoUpdate` snippet** — NOT a single god-save.
  `SaveTradeBuy` is only a PARTIAL template (it never touches `facilities`).
- **Helper invariant `invPart + cargoPart == need`; REPLACE (not supplement) the existing
  `ConsumeStackItemToDiff`; inventory part still goes through `ValidateDiff`** (regression safety).
- **settleAllFacilities cargo double-spend guard = cumulative `consumedCargo` map** (server A6 +
  offline C3). Mandatory two-facility / one-cargo-slot test.
- **Server rough (PosX/Y) vs client+offline precise (TargetPos ≤16) docking formulas may differ by
  design** — server is the looser authority.
- **Response carries the updated Fleet only when cargo changed.** No new error code (existing
  `CodeInsufficientItem` covers shortfall).
- **Steam offline is in scope** — full mirror in the LocalBackends; offline Store fed only via L2C
  events (no Steam-specific Store mutation).
- **Client display = red-coloring only in BottomTray build-cost + ProductionPopup required text.** All
  other facility UIs (정산, 창고증설) are left unchanged.

### Prerequisites before implementation

**User — none required.** No new CMS data, no new error codes, no schema change (`fleets.cargo`
already exists on both MySQL and offline SQLite). The only possible touch is a localization string
*if* a new `handle:toast` error code is ever added (none planned) — flag and wait, do not invent.

**Claude — no user action (done during implementation):** the `GO_RULE.md` lock-order edit + the
`SaveTradeBuy` comment fix, the server docking/cargo/availability helpers, the four save extensions +
handler rewrites, the settle `consumedCargo` accounting, the proto edit + codegen, the two client
red-coloring spots + client helpers, and the full offline LocalBackend mirror (incl. seed-cargo test
fixture) — all verified via `go build`/`go test` and `unity-cli`.

### Related

- **Load / Unload Cargo API + UI** section above — the sibling feature that *moves* goods between
  itemstore and `fleets.cargo` with `AverageCost` tracking. This feature only *consumes* from cargo
  (no transfer) and **preserves** `AverageCost` on decrement; if both land, keep the cargo decrement
  semantics (AverageCost preserved, slot removed at 0, empty → NULL) consistent across them and reuse
  the shared docking helpers rather than duplicating the 정박 condition.
- **Trade Sell API + UI** section above — also decrements first-fleet cargo preserving `AverageCost`;
  share the cargo-decrement helper + lock-order convention if implemented around the same time.

---

## Inn UI (HUD → InnPopup conversion)

Replace the existing full-screen **Inn HUD** with **`InnPopup`**, a `PopupViewBase` (`IPopupView`)
popup opened over the Port HUD from the 여관 building button. Unity client only (`FS1/`); no server
work. Visual = the centered gold-bordered 3-card hire panel; internal behavior matches today's Inn
HUD (placeholder data — no real hire/gift economy), plus a quest visibility seam.

- **Status:** design + plan complete, ready for implementation. Zero code applied.
- **Plan & spec:** `.omc/specs/deep-interview-inn-popup.md` — full implementation steps, acceptance
  criteria, technical context, and the two flagged decisions. Read it first.
- **Design reference:** `reference/claude_design/fs1-inn-2/Inn Popup.dc.html` (readable; 3 cards +
  corner ✕ + backdrop dimmed-port + bottom disclaimer). **Do NOT use** the sibling
  `reference/claude_design/inn2.html` — it is a packed 5.5MB bundler export, not a readable source.
- **Framework precedent:** copy the parameterless popup pattern of `ChatPopupView` / `StoragePopupView`
  (`PopupFactory<TView>` + `RegisterInstance(prefab)`); see `UI_RULE.md` "Popups (PopupManager)".

### Scope

- **Delete the old Inn HUD entirely:** `Views/Port/InnHudView.cs`, `ViewModels/Port/InnHudViewModel.cs`,
  `Models/Application/InnHudState.cs`, `Models/Application/InnHudService.cs`,
  `UI/Port/inn-hud-view.uxml`, `UI/Port/inn-hud-view.uss` (+ `.meta`). `InnHudState` is referenced
  only by `InnHudService`, so deletion is safe.
- **New popup:** `Views/Port/InnPopupView.cs : PopupViewBase` + `UI/Port/inn-popup-view.uxml` /
  `inn-popup-view.uss`. UXML root → `__backdrop` (click-to-close) → `__panel` (StopPropagation), with
  the panel carrying its own corner ✕ and the 3-card row + bottom disclaimer.
- **No TopBar overlay.** Drop the `HudOverlayState.PushLocalized` title/✕ and the
  `HudCurrencySet`/`HudChromeSet` push. The Port HUD beneath already shows the Gold/Gem/Storage pills.
- **Entry point:** `PortHudView.OnBuildingInnClicked` calls `PopupFactory<InnPopupView>.Open()`
  (replacing `innHudService.Open()`); inject the factory instead of `IInnHudService`.
- **DI / coordinator:** in `ProjectLifetimeScope`, remove the `innHudViewPrefab` persistent-HUD
  registration + `InnHudState`/`InnHudService`/`InnHudViewModel`; add `innPopupViewPrefab`
  (`RegisterInstance`) + `Register<PopupFactory<InnPopupView>>`. In `PersistentHudCoordinator`, remove
  the eager `resolver.Resolve<InnHudView>()` line (Inn is now a lazy popup).
- **Prefab (unity-cli):** create the `InnPopup` prefab (UIDocument + `InnPopupView`, source =
  `inn-popup-view.uxml`, PanelSettings/sortingOrder copied from an existing popup so it renders above
  the Port HUD), assign to `ProjectLifetimeScope.innPopupViewPrefab`, delete the old Inn HUD prefab.

### Preserved behaviors (port from `InnHudView`)

1. **Random 3-portrait load** — Fisher–Yates pick from the `PortraitAddresses` pool, loaded via
   `IAssetLoader` on each open, assigned to the card portrait slots.
2. **Localized disclaimer** — `CommonUI/Loc_Inn_HireDisclaimer`, refreshed via
   `PopupViewBase.OnLocaleChanged` (fires only while open).
3. **Placeholder card data** — hardcoded names/skills/intimacy/prices (엘레나 RARE / 레오나르도 EPIC /
   이사벨라 LEGENDARY). The prototype's gift/hire JS is demo-only; those buttons stay inert.

### Quest visibility seam

Add `EUiView.Inn` to `Models/Application/EUiView.cs`; set `InnPopupView.ViewKey => EUiView.Inn`.
Opening/closing then reports to `PopupVisibilityState`, and `UiViewVisibilityState.IsOpen(EUiView.Inn)`
returns true while open (it already falls through to the popup source for non-HUD keys — no change
needed there). **Out of scope:** activating `EnterInn` quest *completion* (the `TrackStore` TODO + the
server `wtrack/main_quest.go` + offline `LocalTrackBackend` mirrors) — that is a separate, larger task
gated by an undesigned "입장 트리거". If full completion is wanted, treat it as its own backlog item.

### Open item (non-blocking, user decision)

`Loc_Inn_Title` (the old TopBar overlay title key) becomes orphaned — the new design has no panel
title. Recommend leaving it (harmless); CommonUI localization tables are user-managed.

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
