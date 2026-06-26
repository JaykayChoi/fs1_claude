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
    create_time_unix_sec, expiration_time_unix_sec, transaction_time_unix_sec
  )
  ```

- **CMS schema** — add the `auction_item` table and the `auction_category` / `auction_sort_policy`
  enums to the codegen descriptors, then run codegen (the user only fills the Excel data above).
- **Proto / error / id** — `co` / `c2l` / `l2c` message pairs, auction error codes, and the
  `auction_product` id, via descriptors + codegen.

---

## Trade goods price (시세 / port trade price)

Per-**(port, goods)** market price. The stored value is a **price percent anchored at 100**, not a
coin amount; the absolute coin price is computed by the **client** from CMS + percent + the per-port
tax. **phase 1** (the per-port 시세 + the static buy & sell geography), **the per-port 총독 trade tax**,
and **the raw-inputs / client-computes / total-price transport** are built and verified on both
runtimes. The 시세 is **static** this phase — every (port, goods) reads the default percent 100, no
writer moves it yet. Remaining work: **phase 2** 시세 movement — a scheduled mean-reverting time-walk
PLUS an immediate buy/sell-volume reaction applied inline at trade time (NOT a schedule job) — and the
총독 tax WRITER lands with it; **phase 3** buyableCount; **phase 4** market events (폭등/폭락/유행/과잉).
Ported from the UWO reference; in phase 2 the time-walk is recomputed **hourly** by a realmd job (go) +
a login catch-up tick (localbackend), while the volume reaction is applied the moment a buy/sell commits.

### Phase progress

| Phase | Scope | Status |
|---|---|---|
| phase 1 | per-port 시세 (static) + static buy/sell geography + real proto/seam + `Market` membership (`Port.MarketItemNos` retired) | ✅ **done** — both runtimes, verified |
| tax | per-port 총독 tariff: buy add-on + sell customs-on-fraction (read path + formula) | ✅ **done** — the 총독 WRITER is the only remaining piece (lands with phase 2) |
| transport | raw-inputs / client-computes / tax-included total-price / port_status market∪cargo | ✅ **done** — both runtimes |
| phase 2 (2차) | 시세 movement: scheduled mean-reverting time-walk (realmd hourly + localbackend catch-up), its pivot-recovery speed modulated per-port by commerce level × `Port.TradePower`, + **immediate** buy/sell-volume reaction applied inline at trade time (no schedule job) + the 총독 tax writer | ⬜ not started |
| phase 3 (3차) | buyableCount (구매 가능 수량 / 재입고) | ⬜ not started |
| phase 4 (4차) | market events (폭등/폭락/유행/과잉) + per-event recovery-speed modifier | ⬜ not started |
| phase 5 (5차) | port commerce level (상업 레벨): level + exp, exp time-decay → level can drop, via a schedule job; feeds the phase-2 recovery speed | ⬜ not started |

Verified by: `go run fs1/cmd/serverparity` (clean) · the shared go↔localbackend parity fixture · go `genv` + route trade tests · localbackend `RunLocalTradeTests` (parity, persistence round-trip, market∪cargo, `SellPricePercents` positional-width) + `RunSaveMigrationTests` + `RunBootDiSmoke`.

### Implemented (phase 1 + tax + transport)

The live seam, the shared price formula, and both backends. Code is the source of truth — read the
header comments at these sites before touching the domain:

- **go server** — `go/lobbyd/genv/trade.go` (`FTradeStore`: `GetPercent` / `GetTaxPermille` /
  `GetBuyPrice` / `GetSellPrice` pre-tax unit helpers + `GetBuyTotal` / `GetSellTotal` tax-included
  totals); `go/lobbyd/route/trade/{port_status,buy,sell}.go` (handlers + the shared
  `computePortGoods` market∪cargo walk); `wdb.SaveTradeCargo` (single-tx gold↔cargo); the parity
  fixture `go/lobbyd/genv/testdata/trade_price_parity.json` + `genv/trade_parity_test.go`.
- **client** — `FS1/Assets/Scripts/Backend/TradePriceCalculator.cs` (the ONE C# formula used by
  BOTH the market UI and the localbackend authority); `FS1/Assets/Scripts/Backend/Local/`
  `{LocalTradeBackend, LocalBackendTradeEconomy, LocalTradeSiseModel, LocalTradeTaxModel}.cs`.

### Decisions (locked)

- **Axis = per-port** (시세 keyed by `(portNo, goodsNo)`): each port has its own 시세, so the
  buy-low-here / sell-high-there arbitrage that is the point of trade is preserved.
- **Terminology (locked, user-centric):** **`buyPrice` (구매가)** = the user buys from the port;
  **`sellPrice` (판매가)** = the user sells to the port. Used everywhere.
- **Transport (decided + implemented) — RAW INPUTS ONLY, client computes:** the server sends no
  computed buy/sell price. Each l2c trade response (trade_port_status / trade_buy / trade_sell)
  carries `co.FPortGoods{ GoodsNo, Percent, BuyableCount }` (the per-(port,goods) 시세 percent, the
  raw input) plus a per-port `tax_permille int32` on the enclosing response (천분율, 100 == 10%). The
  CLIENT computes the prices from CMS + Percent + tax via the shared pure `TradePriceCalculator` —
  the single C# formula both the UI and `LocalBackendTradeEconomy` call, the byte-mirror of go
  `genv.TradeStore`. The UI displays **PRE-TAX** unit/total prices; the buy/sell REQUEST carries
  `total_price int32` = the **TAX-INCLUDED TOTAL for `count`** (quantity is inside the rounding, tax
  applied once on the total — never per unit, never × count). The server recomputes its own
  authoritative total, rejects a drifted client number (`CodeTradePriceChanged` → re-fetch + re-show),
  and charges/credits its OWN total (never the client's number).
- **port_status goods list = market ∪ cargo:** the deduped UNION of (a) the port's MARKET goods
  (1:N item→goods fan-out via `cms.Market` → `marketRow.ItemNoRow.GoodsNoRows`, one entry per
  tradable goods) and (b) the first fleet's CARGO goods (item→goods fan-out). So a goods the player
  carries but the port does not stock still gets its real 시세 for selling (sell is NOT
  market-restricted). There is no percent=100 assumption anywhere — the client always has the real
  percent for anything it can buy or sell, so a future 시세 walk may move ANY (port, goods) freely.
- **Storage / authority (decided):**
  - **go** = **persistent Redis** (AOF/RDB — durable, NOT volatile). lobbyd seam reads Redis
    **directly per request**; Redis is the authority (no in-memory 시세 model in lobbyd). No MySQL
    시세 tables.
  - **localbackend** = **INTENTIONAL DIVERGENCE from go** (cheat defense): the runtime authority is
    an **in-memory `Secure*` 시세 model** — the seam reads/writes that model during gameplay. A SQLite
    **`redis(key, value)` table** (value = **JSON**, mirroring go's Redis keys 1:1) is the
    persistence backing: **loaded into the model at game-load, write-through on every change, NEVER
    reloaded mid-session.** Why diverge: localbackend is client-side single-player → needs an
    in-memory `Secure*` authority for hacking defense; go is server-authoritative so reading Redis
    per request is safe. (시세 *values* never match across runtimes anyway — independent worlds.)
    **Documentation mandate:** at implementation, mark each site `// SERVER-PARITY (INTENTIONAL
    DIVERGENCE)` AND record it in `STEAM_BUILD_MODE.md` + `LOCALBACKEND_NO_COUNTERPART.md` (의도적 분기).
- **Percent representation (decided):** store `pricePercent` (pivot 100); compute the absolute coin
  price only at read; keep `percent` and absolute `price` separate on the wire (do not collapse).
- **시세 chart (decided):** permanently out of scope — no client chart UI and no server chart history
  / `prePrice`. Only the live price/percent is served.
- **Phasing (locked):**
  - **phase 1 (DONE)** = the per-port 시세 itself + the **static buy & sell geography**: storage + per-port
    read seam + buy/sell using the per-port price + proto. **Static** — every (port, goods) reads the
    default `pricePercent = 100`, no scheduled movement. (buyPrice via `Market.BuyPricePercent`;
    sellPrice via `Port.SellPricePercents` + 본거지 할인 — see the phase 1 section.)
  - **tax (DONE — built with phase 1, NOT a future phase)** = the per-port 총독 trade tariff (천분율):
    BUY tax added on top, SELL tax a customs levy subtracted on a fraction of the sell price. The read
    path + formula ship now; the only remaining piece — the 총독 tax WRITER — lands with phase 2. See
    the tax section.
  - **transport (DONE — built with phase 1)** = raw-inputs / client-computes / total-price (above).
  - **phase 2 (2차)** = 시세 movement: the scheduled time-walk (realmd hourly driver + localbackend
    login catch-up) with its pivot-recovery speed modulated per-port by commerce level ×
    `Port.TradePower`, the **immediate** buy/sell-volume reaction applied inline at trade time (NOT a
    schedule job), AND the 총독 tax writer (with its write-time upper-bound clamp). (volume-reaction
    method / fan-out / cadence / localbackend advance decided at phase-2 start — see the phase 2 section.)
  - **phase 3 (3차)** = buyableCount (구매 가능 수량 / 재입고).
  - **phase 4 (4차)** = the 4 market events (폭등/폭락/유행/과잉) + the FS1 per-event recovery-speed modifier.
  - **phase 5 (5차)** = port commerce level (상업 레벨): level + exp, exp time-decay → level can drop,
    via a schedule job (login catch-up on localbackend); feeds the phase-2 recovery speed. FS1 keeps
    ONLY commerce (drops UWO's industry/armory + the whole investment/nation/mayor system).
  - **Deferred (no phase):** sell-profit EXP; the stat / nego / WPE price multipliers; the sell
    category-margin + transport-risk terms; fleet stubs (FirstFleet-only, `FleetCargoMax`).

> **Naming (UWO → FS1).** UWO "town" → FS1 **port**; UWO "tradeGoods" → FS1 **goods**. Terminology
> only.

- **Storage / authority (INTENTIONAL DIVERGENCE — go ≠ localbackend):** 시세 + tax store their state
  differently per runtime — the one trade domain where go and localbackend do NOT mirror the storage
  path. **go** = persistent Redis, read **directly per request** (Redis is server-side, untouchable
  by the client, so it is the authority as-is — no in-memory model). **localbackend** = an in-memory
  `Secure*` model (the runtime authority) backed by the SQLite `redis(key, value)` JSON table: loaded
  at game-load, write-through on change, **never reloaded mid-session**. Why diverge: localbackend is
  client-side single-player, so the 시세/tax that set prices need an in-memory `Secure*` authority for
  cheat defense; the 시세/tax VALUES never match across runtimes anyway (independent worlds). Each site
  carries `// SERVER-PARITY (INTENTIONAL DIVERGENCE)`; also in `STEAM_BUILD_MODE.md` §Trade 시세 /
  `LOCALBACKEND_NO_COUNTERPART.md` / `SQLITE_SCHEMA.md` §redis.
- **Parity is mandatory** (project rule): the go price/tax MATH and its localbackend twin change
  together. The CI link-checker `go/cmd/serverparity` is clean for the trade routes.

### phase 1 — per-port 시세 (static) — ✅ DONE (both runtimes, verified)

Per-port 시세 is read by buy/sell/port_status through the seam, but does **not** move yet — every
(port, goods) reads the default percent 100 (no writer; phase 2 is the first writer).

- **Seam:** go `genv.TradeStore.GetPercent` reads the frozen Redis hash
  `tradePricePercents:{serverId}:{portNo}` field=goodsNo value=percent (absent / nil-client /
  parse-fail ⇒ 100). localbackend `LocalBackendTradeEconomy.GetPercent` reads the in-memory
  `LocalTradeSiseModel` (same default-100, same key-encoding contract via the SQLite `redis` table).
- **buyPrice (PRE-TAX unit, display):** `ceil(BasePrice × percent × BuyPricePercent / 10000)`.
  `BuyPricePercent` from `cms.Market` (per-item, default 100). Buy is market-restricted: a goods whose
  ItemNo is absent from the port's Market is not buyable (handler gate ⇒ `CodeInvalidParam`).
- **sellPrice (PRE-TAX unit, display):** `floor(BasePrice × percent × SellPricePercent / 10000)`, then
  `× TradeLocalGoodsBuybackPermille/1000` (floor) at the home port. `SellPricePercent` from
  `Port.SellPricePercents` (dense matrix, clamped to 100 if empty / no index / out of range); the
  clamp runs BEFORE the buyback. Distance/taste are **baked into the matrix** (no origin/portdist/
  culture levers). Sell is NOT market-restricted (sell any tradable goods at any docked port); the
  buyback simply does/doesn't apply by home-port membership = `(portNo, goods.ItemNo) ∈ Market`.
- **`Port.MarketItemNos` is gone** — removed from the Port CMS descriptor + both `Port.csv` +
  codegen. Market membership = the `Market` table only (`cms.MarketByPortItem`).
- **CMS:** `Goods.BasePrice`; **`Market(No, PortNo, ItemNo, BuyPricePercent)`** (buy modifier +
  market membership); **`Port.SellPricePercents`** (dense per-(port,goods) sell matrix, len == goods
  count, default 100; settlement port empty by design); `Const.TradeLocalGoodsBuybackPermille = 500`
  (×0.5 본거지 할인); `Const.TradeSellCustomsValueFactorPermille = 500` (sell-tax taxable-base fraction).
  `cms_test.go::testTradeCms` validates `SellPricePercents` positional width (empty or == goods count)
  + that each `Market.ItemNo` resolves to tradable goods. Item→goods is **1:N**
  (`ItemNoRow.GoodsNoRows`), so a market item fans out to all its tradable goods.

### phase 2 (2차) — 시세 movement — ⬜ NOT STARTED

Make 시세 move. **FS1 splits this into two independent mechanisms — a deliberate divergence from UWO,
which ran BOTH as realmd schedule jobs:**

- **Time-walk (scheduled):** a mean-reverting random walk recomputed **hourly** — realmd job on go, a
  login catch-up tick on localbackend. Same shape as UWO's `tradeTimeSchedule`.
- **Recovery-speed modulation (FS1 addition — NOT in UWO):** the time-walk's pivot-recovery speed
  (how fast 시세 returns to pivot 100) is modulated **per port** by the port's **commerce level
  (상업 레벨)** + **`Port.TradePower` (1~100)** — busier / more-developed ports revert faster. UWO had
  NO per-port modulation (all towns ran the identical walk; population fed only the volume job, and
  only as one server-wide total). **Formula TBD — co-design.** Phase 2 READS the commerce level with a
  default (its write/decay lifecycle ships in **phase 5**), so until phase 5 the modulation is driven
  by `Port.TradePower` + the default level.
- **Volume reaction (immediate, NOT scheduled):** the buy/sell-volume effect on 시세 is applied
  **inline the moment a trade commits** in lobbyd `route/trade/{buy,sell}.go` (and the localbackend
  twin), NOT batched into an hourly `tradeTransactionSchedule` job. **Concrete method TBD — discuss
  before building:** how the per-trade net-quantity maps onto the percent delta, exactly where in the
  buy/sell flow it is applied, per-trade atomicity, and how it composes with the hourly time-walk.

Algorithm (math): Price model below.

- **Build:** **go** — the time-walk (port `tradeTimeSchedule`) on the realmd hourly framework; the
  immediate volume reaction inside `route/trade/{buy,sell}.go`. **localbackend** — a login catch-up
  tick advancing the time-walk over elapsed real time + the same immediate volume reaction in the
  trade twin; `Secure*` the 시세 if cheat-relevant (`LOCALBACKEND.md`).
- **Open (decide at phase 2 start):**
  - **Volume-reaction method (TBD — discuss first):** per-trade percent-delta formula + application
    point in the buy/sell flow + per-trade atomicity + composition with the time-walk.
  - **Client notification (펍섭):** whether a 시세 change is pushed to connected clients, and via what
    path — **under discussion.** (UWO used realmd→lobbyd pubsub for lobbyd-cache invalidation + a
    direct event broadcast; FS1 lobbyd holds NO in-memory 시세 cache — it reads Redis per request — so
    the cache-invalidation purpose is moot here, leaving only live client push as a possible reason.)
  - **Time-walk fan-out:** `RegisterPerServer` iterating ports; per-port tz stagger (`StaggeredRun`,
    needs `port.rtc` CMS) vs recompute all at the top of the hour.
  - **Time-walk cadence:** hourly (UWO) vs faster (changes volatility feel).
  - **localbackend advance:** login catch-up only vs also a periodic in-session tick.
- **Review follow-ups (latent until a non-default 시세/tax writer exists; surfaced by the dual code review of the phase-1 + tax + transport work):**
  - **Read the 시세 percent once per request.** buy/sell read `GetPercent` twice — once for the total gate (`GetBuyTotal`/`GetSellTotal`) and once for the cost basis (`GetBuyPrice`). A writer mutating the percent mid-request would make the charged total and the recorded cargo `AverageCost` disagree. Compute the percent once and thread it through (go `route/trade/{buy,sell}.go` + the localbackend twin).
  - **Clamp the 총독 tax at write time.** Reads already clamp a negative tax to 0 (go `GetTaxPermille` + C# `LocalTradeTaxModel`); the writer must also cap the upper bound so the customs/total math cannot overflow (go int64, C# int / `ClampToInt` only guards negatives) at an absurd permille.
  - **Client tax-cache staleness.** `TradeStore` caches per-port `tax_permille` with no TTL; a mid-session tax change is currently absorbed by the price-drift gate + refetch — confirm that is sufficient (or push an update) once tax can actually change.
  - **Price-helper duplication / client↔seam parity.** `BuyPricePercentOf`/`SellPricePercentOf`/`IsHomeMarket` exist in go, the localbackend economy, and the client ViewModels; the shared parity fixture + the `SellPricePercents` positional-width test guard the math, but consider consolidating onto `TradePriceCalculator` so a ViewModel↔seam divergence cannot silently reject every trade.
- **CMS (user):** per-goods `marketPriceVolumeBase`/`marketPriceTopPercent`/`marketPriceBottomPercent`,
  `MarketPriceDateVolume`, the walk Const, `Define.TradeScheduleIntervalMin` (Prerequisites — User).

### phase 3 (3차) — buyableCount (구매 가능 수량 / 재입고) — ⬜ NOT STARTED

Per-user purchase-quantity limit + restock. **UWO** = per-port stock (base `tradeGoodsQuantity`
weighted by 시세 / commerce-development / season / 동맹 / fleet WPE) − a per-user bought cache
(`loadBoughtTradeGoods`) on a timed restock (`TradeGoodsRefillCycle`) + a paid manual reset
(`tradeResetBought`, `TradeGoodsRefillDayLimit`/day).

- **Build:** back `GetBuyableCount` with stock + a per-user bought cache + timed restock; turn buy
  gate 3.3 from a no-op into a real check (both runtimes).
- **Scope TBD at phase 3 start:** much UWO weighting depends on FS1 systems that may not exist yet
  (fleet WPE, town development, season/climate) — minimal vs full port.
- **CMS (user):** per-(port,goods) `tradeGoodsQuantity`, the restock Const (Prerequisites — User).

### phase 4 (4차) — events (폭등/폭락/유행/과잉) — ⬜ NOT STARTED

Built last. Mapping 폭등=SOAR, 폭락=SLUMP, 유행=FAD, 과잉=GLUT. Mechanism + the FS1 recovery-speed
extension: Price model below.

- **Build:** fold raise/expire into the cycle (expire → time-walk → transaction-adjust → raise →
  publish) + event pubsub.
- **Open (at phase 4 start):** are 유행/과잉 per-category & world-capped (`TradeEventPerWorld`) or
  per-goods like 폭등/폭락?
- **CMS (user):** TradeEvent, TradeEventCategoryPrice, the event Const (Prerequisites — User).

### phase 5 (5차) — port commerce level (상업 레벨) — ⬜ NOT STARTED

Each port has a **commerce level (상업 레벨)** with backing **exp**: exp rises (gain source TBD),
**decays over real time**, and the level is recomputed from exp so it can **drop**. A realmd schedule
job runs the decay (login catch-up tick on localbackend). The commerce level + `Port.TradePower` drive
the phase-2 시세 pivot-recovery speed (see phase 2).

**FS1 keeps ONLY commerce** — a deliberate divergence from UWO, which had three development axes
(industry / commerce / armory) folded into a much larger investment / nation-share-point / mayor
system. FS1 drops industry, armory, and the entire investment / nation / mayor apparatus; only the
commerce level + exp + its time-decay survive.

- **Storage (same INTENTIONAL DIVERGENCE as 시세/tax):** go = Redis hash; localbackend = in-memory
  `Secure*` model backed by the SQLite `redis` table (loaded at game-load, write-through, never
  reloaded mid-session).
- **UWO reference — the decay + level-recompute logic to port:** `realmd/schedule/townInvestment.ts`
  → Lua `redis_script/town/applyTownInvestToNationSharePoint.lua`, the "Natural decrease of
  developments" block. Per cycle: `exp -= ceil(exp × InvestDevelopExpMinusPer)` (UWO const = 0.001),
  floored at 0; then `level` = the smallest `i` where `exp < TownDevelopExp[i].accumulateExp`, capped
  at `MaxDevelopLvOfTownSize{size}` (UWO = 10). Level drops as exp decays. (UWO exp **gain** came from
  the investment system FS1 is dropping — so FS1's commerce-exp **gain source is OPEN**.)
- **Open (decide at phase 5 start):**
  - **exp gain source** — UWO's investment is gone (trade volume? mayor action? something else).
  - decay cadence + amount; max-level source (per-port CMS vs a const); level floor (min 1?).
  - the recovery-speed formula that consumes commerce level × `Port.TradePower` (shared with phase 2).
- **CMS (user):** a `TownDevelopExp`-equivalent exp→level table (`accumulateExp` thresholds), the
  decay const (UWO `InvestDevelopExpMinusPer`), the max-level source.

### tax (per-port 총독 tariff) — IMPLEMENTED

A per-port 총독 trade tariff in 천분율 (100 == 10%), applied once on the request TOTAL (the PRE-TAX
unit display helpers carry no tax). This is FS1's variant, deliberately NOT UWO's profit-based
(`price − avgCost`) tax.

- **BUY tax = ADDED on top (UWO-identical):**
  `buyTotal = floor(preTax × (1000 + taxPermille) / 1000)`, where
  `preTax = ceil(BasePrice × percent × BuyPricePercent × count / 10000)`.
- **SELL tax = a customs levy SUBTRACTED on a FRACTION of the sell price:**
  `customs = floor(s × TradeSellCustomsValueFactorPermille × taxPermille / 1_000_000)`,
  `sellTotal = max(0, s − customs)`, where `s` is the post-buyback pre-tax sell total. The factor
  (=500) means 50% of the sell price is the taxable base — not the whole price, and not profit.
- **Read path + default:** absent ⇒ 0 (untaxed). A negative (malformed) value is clamped to 0 on
  read. go `genv.TradeStore.GetTaxPermille` reads the frozen Redis hash
  `tradeTaxPermille:{serverId}` field=portNo; localbackend `LocalTradeTaxModel` reads the in-memory
  `Secure*` map backed by the SQLite `redis` table (same INTENTIONAL DIVERGENCE as 시세).
- **Remaining (phase 2):** there is **no 총독 tax WRITER yet** — no UI/handler sets a per-port tax, so
  tax is effectively 0 in play. The writer (with the write-time upper-bound clamp guarding overflow —
  reads only clamp negatives) lands with phase 2.

### Deferred (no phase yet)

- **Sell-profit EXP:** grant EXP from the profit margin (`sell.go` + the twin) — needs a mate/exp system.
- **stat / nego / WPE price multipliers:** player-progression multipliers on buy & sell price — need
  those systems to exist first.
- **Sell category-margin + transport-risk:** UWO's `sellBase` also had `(1 + categoryMargin +
  transportRisk + …)` (goods columns + Const) — **dropped** from the FS1 sell model for now.
- **Fleet-system stubs:** `FirstFleet`-only trading + the flat `FleetCargoMax = 100` (fleet domain,
  not 시세) — decide whether this feature generalizes them or leaves them to the fleet system.

### Out of scope (permanent)

- **시세 chart — never built.** No client chart UI; the server does **not** maintain chart history
  (`townTradeAllSessionPricePercents`) or the chart `prePrice` (those feed only the chart). Only the
  live price/percent is served. (Any non-chart 시세 list UI is a separate FS1 client task.)

### Price model (port exactly — it is a percent, pivot 100)

- **Time walk** (phase 2) (`tradeTimeSchedule.lua`): per cycle `percent += addition`, where direction
  is biased toward a pivot (100, or active-event band midpoint) with `60 ± (percent−pivot)`
  probability and asymmetric magnitude around 100; clamp to the per-goods band
  `[Goods.LowerLimitPricePercent, Goods.UpperLimitPricePercent]` or the active event band.
  Mean-reverts to 100. **FS1 modulates the recovery speed per port by commerce level × `Port.TradePower`
  (formula TBD — co-design); UWO had no per-port modulation.**
- **Volume reaction** (phase 2) — FS1 applies this **immediately at trade time**, not as UWO's batched
  `tradeTransactionSchedule` cycle: `addition = floor(volumeRatio × netQty / marketPriceVolume)`
  (`marketPriceVolume` scales with population × a 30-day launch ramp). The exact per-trade mapping +
  application point is **TBD** (phase-2 design). UWO accumulated net buy(+)/sell(−) via `HINCRBY` and
  DEL'd each cycle; FS1's immediate model likely folds the delta straight into the percent per trade.
- **Implemented formula (locked — pre-tax one rounding + tax one rounding, quantity INSIDE the
  pre-tax rounding; int64/long throughout, int32/int return; CEIL buy, FLOOR sell). All four are the
  shared `TradePriceCalculator` / `genv.TradeStore`:**
  - **buyUnitPreTax (display):** `ceil(BasePrice × percent × BuyPricePercent / 10000)`.
  - **sellUnitPreTax (display):** `floor(BasePrice × percent × SellPricePercent / 10000)`, then
    `× TradeLocalGoodsBuybackPermille/1000` (floor) at the home port.
  - **buyTotal (request, tax-included for `count`):**
    `floor( ceil(BasePrice × percent × BuyPricePercent × count / 10000) × (1000 + taxPermille) / 1000 )`.
  - **sellTotal (request, tax-included for `count`):** `s − floor(s × TradeSellCustomsValueFactorPermille
    × taxPermille / 1_000_000)`, clamped ≥ 0, where `s = floor(BasePrice × percent × SellPricePercent
    × count / 10000)` then `× buyback/1000` (floor) at the home port.
  - **Inputs:** `BasePrice` = `Goods.BasePrice`; `percent` = the 시세 (port_status, default 100);
    `BuyPricePercent` = `cms.Market` (per-item, default 100; buy market-restricted ⇒ `CodeInvalidParam`
    if absent); `SellPricePercent` = `Port.SellPricePercents[GoodsIndexByNo[goods]]` clamped 100 if
    empty/out-of-range; `buyback` = home = `(port, goods.ItemNo) ∈ Market`; `taxPermille` = the per-port
    총독 tariff (천분율, default 0). The dense `Port` sell matrix (not the sparse `Market` rows) carries
    the whole sell geography because sell is NOT port-restricted — a percent is needed for every
    (port, goods), including goods the port does not buy-offer (UWO's `TradeGoodsTownMatrix`).
  - **Worked example:** Base 1000, percent 100, BPP 100, count 1, tax 100 (10%) ⇒ buyTotal 1100.
    Base 5000, sellPercent 100, away, count 1, factor 500, tax 100 ⇒ s 5000, customs 250, sellTotal 4750.
  - **Deferred (차후):** category margin, transport-risk, stat/nego/WPE.
- The server sends only the per-port `percent` (per goods) + the per-port `tax_permille` (on the
  response); the client computes the pre-tax display prices and the tax-included request total. The
  buy/sell request carries `total_price`; the server recomputes its authoritative total and rejects a
  drift with `CodeTradePriceChanged`.
- **Events (phase 4 — 4차, 4 only):** built last, after phase 1 + phase 2 + phase 3. Mapping: 폭등=SOAR, 폭락=SLUMP,
  유행=FAD, 과잉=GLUT. **UWO mechanism (verified in the Lua):** an active event is per-(port,goods)
  with session-count expiry (`townTradeEvents` + `…EventExpirations`) and does only two things in
  both the time-walk and the volume-adjust — (1) shift the mean-reversion **pivot** to the event
  band midpoint, (2) **clamp** each cycle into that band (`Trade{Soaring,Nosedive,Vogue,Excess}Price
  {Min,Max}`). **FS1 extension (decided):** add a per-event **recovery-speed modifier** — 유행 pulls
  back to pivot faster, 과잉 slower (UWO has no recovery-speed concept; needs a CMS const + a
  multiplier on the time-walk's pivot pull). Excluded: 대유행/craze, UNPOPULAR/폭증, the dead 3-tier
  (10/20-min) schedule. Open when phase 4 starts: whether 유행/과잉 are per-category & world-capped
  (`TradeEventPerWorld`) or per-goods like 폭등/폭락.

- **Reference source (UWO):** scheduler `reference/old_uwo/server/node/src/realmd/schedule/townTrade.ts`
  (registered in `schedule/index.ts`); price formula `formula/index.ts:622-648`; Lua under
  `redis_script/town/` (`tradeTimeSchedule`, `tradeTransactionSchedule`, `updateTradeEvents`,
  `tradeExpireEvent`, `loadTrade…`); CMS `cms/{tradeGoodsDesc,tradeDesc,tradeEventDesc,
  tradeEventCategoryPriceDesc,tradeAreaTileDataDesc,townDesc}.ts`; client read
  `lobbyd/packetHandler/common/getTownTradePricePercents.ts` (the read packet to port); buy/sell
  `…/town/tradeBuy.ts`; pubsub `lobbyd/lobbyPubsub.ts:178-260,322-329`.
  **phase 5 commerce level:** scheduler `realmd/schedule/townInvestment.ts` (registered in
  `schedule/index.ts`) + Lua `redis_script/town/applyTownInvestToNationSharePoint.lua` (the "Natural
  decrease of developments" block = the exp-decay + level-recompute logic to port); CMS
  `cms/townDesc.ts` (`commerceExp`) + `TownDevelopExp` table + `Const.InvestDevelopExpMinusPer` (0.001)
  / `Const.MaxDevelopLvOfTownSize{1,2,3}` (10). FS1 takes ONLY the commerce axis from this.

### Prerequisites — User (CMS data, Excel under `fs1_design_docs/excel/`)

The price job needs these design tables (UWO-faithful — column names from the reference). **How they
map onto FS1 CMS — new tables vs extending the existing `Goods`/`Port` — is a design decision, NOT
assumed from the test scaffold.** Only the 대유행 (region-scheduled major trend) tables are dropped,
per the 4-event decision:

| CMS table (UWO → FS1) | Key columns the price job uses |
|---|---|
| TradeGoods (→ goods) | `basisDucat` = existing **`Goods.BasePrice`** (reuse — phase 1, DONE) · **`Goods.UpperLimitPricePercent` / `Goods.LowerLimitPricePercent`** (per-goods 시세 clamp band — phase 2, **added by user**; FS1 names for UWO `marketPriceTop/BottomPercent`) · `marketPriceVolumeBase` (volume reaction — phase 2) · category · `eventTimeMin/Max` · season (events — phase 4) |
| Town (→ port) | **`Port.TradePower` (1~100)** (per-port 시세-recovery weight — phase 2, **added by user**) · `rtc` (timezone, time-walk stagger — phase 2) · `townSize` / `nationId` / region (events — phase 4). The per-port **commerce level (상업 레벨)** is runtime Redis state (phase 5), NOT a CMS column. |
| **`Market` table** (PortNo × ItemNo) — phase 1, **DECIDED: make** | `No, PortNo, ItemNo, BuyPricePercent`. `BuyPricePercent` = per-port static **buyPrice** modifier (**구매가 전용**, not in sellPrice; **100 = ×1.0**). Item→goods is **1:N** (one item → multiple goods via `ItemNoRow.GoodsNoRows`): buy + port_status fan a market item out to all its tradable goods, and the goods-keyed seam resolves goods→item unambiguously. **Rows = market membership → `Port.MarketItemNos` is retired** (single source). `cms_test.go::testTradeCms` validates each `Market.ItemNo` resolves to tradable goods. (phase 3: add a `Quantity` column here for buyableCount — same key.) |
| TradeEvent (4 events) **— phase 4** | `tradeEventType`, per-event band (high/low hold %), the FS1 recovery-speed modifier (유행/과잉), 폭등/폭락 fire threshold, `eventTimeMin/Max` |
| TradeEventCategoryPrice **— phase 4** | per-category event price bands (유행 / 과잉 slightly-high / slightly-low min-max) — if 유행/과잉 are per-category |
| Trade quantity / restock **— phase 3** | per-(port, goods) `tradeGoodsQuantity` (base stock), `TradeGoodsRefillCycle`, `TradeGoodsRefillDayLimit`, refill-reset point cost consts |
| MarketPriceDateVolume **— phase 2** | day 1..30 → volume rate (launch ramp) |
| Commerce level **— phase 5** | a `TownDevelopExp`-equivalent exp→level table (`accumulateExp` thresholds) + the decay const (UWO `InvestDevelopExpMinusPer` = 0.001) + the max-level source (UWO `MaxDevelopLvOfTownSize{size}` = 10). FS1 keeps **only commerce** (no industry/armory). |
| `Port.SellPricePercents` (sell matrix) **— phase 1** | per-(port, goods) static **sellPrice** modifier (default **100 = ×1.0**; like `Market.BuyPricePercent`). **Dense** (all goods, default 100) because sell is NOT port-restricted. Carries the whole sell geography (distance/taste baked in). = UWO's `TradeGoodsTownMatrix`, row-wise on `Port`. |
| Tax — **DONE** (built with phase 1) | The CMS piece is `Const.TradeSellCustomsValueFactorPermille` (=500, the sell-tax taxable-base fraction). The per-port 총독 tax **rate** is runtime state (go Redis hash `tradeTaxPermille:{server}` / localbackend Secure* `LocalTradeTaxModel`), NOT a CMS table — it is set by the future 총독 tax writer (phase 2). |
| Const | **phase 1 (sell + tax) — DONE:** `trade_local_goods_buyback_permille` (본거지 할인, /1000) + `trade_sell_customs_value_factor_permille` (sell-tax taxable-base fraction, /1000). **phase 2 (walk):** `MarketPriceTimeRatio`, `MarketPriceVolumeRatio`, `MarketPriceMin/Max`, `MarketVolumePeopleBase/Default`. **phase 4 (events):** `Trade{Soaring=폭등, Nosedive=폭락, Vogue=유행, Excess=과잉}Price{Min,Max}` + the 유행/과잉 recovery consts, `TradeEventPerWorld`, `TradeEventRate` |
| Define | `TradeScheduleIntervalMin` (=60) |

Dropped vs UWO (4-event decision, no 대유행): `TradeAreaTileData` (`majorTrandStartDate` /
`majorTrandId`), `majorTrendHour`, `MajorTrendLimit`, and the 대유행 budget consts.

(`Const` / `Define` are CMS-exported key-value data in UWO, not source constants — port the actual
numbers from the CMS export.)

### Prerequisites — Claude (during implementation)

- **DB schema (go):** UWO keeps **all live price state in Redis** (per-server) — no MySQL price/
  volume/event tables. MySQL is touched only for the buy/sell side-effects (gold / cargo) + a
  per-user restock cache (`user_*_bought` for buyableCount). → only a restock-cache migration is
  needed (and even that is Redis-backed at runtime in UWO; see undecided).
- **Redis keys (go):** `tradePricePercents:{server}:{port}` hash field=goodsNo (current 시세, **done**)
  + `tradeTaxPermille:{server}` hash field=portNo (총독 tax, **done**); **phase 2** time-walk needs no
  new key (mutates `tradePricePercents` in place), and the immediate volume reaction likely needs no
  UWO `tradeTransactionCounts` accumulation hash (applied per trade) — **TBD**; **phase 5** adds a
  per-port commerce level/exp hash (e.g. `tradeCommerce:{server}` field=portNo → level/exp); **phase 4**
  adds `tradeEvents` + `…EventExpirations`. **No chart-history / prePrice keys** (chart permanently out). Namespaced by
  `serverId` (single realmd owns all servers; `wredis` keys use `server_id`). The integration
  `cleanupRedis` already drains `tradePricePercents:*` + `tradeTaxPermille:*`.
- **localbackend store (INTENTIONAL DIVERGENCE from go):** the runtime authority is an in-memory
  `Secure*` 시세 model (read/written during gameplay); a SQLite **`redis(key, value)` table** (value =
  JSON, mirroring go's Redis keys 1:1) is the persistence backing — loaded into the model at
  game-load, write-through on change, never reloaded mid-session. (phase 2's catch-up tick advances
  the model + writes through.) Mark `// SERVER-PARITY (INTENTIONAL DIVERGENCE)` + record in
  `STEAM_BUILD_MODE.md` / `LOCALBACKEND_NO_COUNTERPART.md`.
- **Proto / CMS schema / codegen:** the real read packet + the pubsub event packets + the new CMS
  descriptors are all part of this feature (the scaffold's `co.FPortGoods` is a placeholder shape,
  not a commitment); design them per the per-port model, then run codegen.

### Notes

- **Resolved open-questions:** state-location (no go cache; seam reads Redis per request) and
  storage-go (Redis only, re-seed on loss) are in Decisions. The phase-2 schedule internals
  (fan-out / cadence / atomicity / localbackend advance) live under the phase 2 section, decided at
  phase-2 start.
- **Percent representation (decided — keep pivot 100):** store `pricePercent`, compute the coin price
  at read; keep `percent` and absolute `price` separate — do not collapse to a single coin field.
- **Hardest parts** (budget time here): the time-walk bias math (exact integer truncation), Lua→Go
  atomicity, the fan-out decision, and keeping the go Redis walk and the localbackend catch-up walk
  producing the same numbers (parity).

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

## Global server-request input blocker (client-side)

A common client system that blocks ALL player input from the moment a blocking server request is
sent until every in-flight blocking request has responded: a translucent dim + centered
`loading-compass` spinner overlay, a managed opt-out exemption list, per-request id tracking with a
15s orphan watchdog plus a Stage-2 manual escape, and total input coverage (UI pointer/scroll +
mouse-wheel/camera/world/keyboard). It generalizes and replaces the scattered per-call-site 연타
guards.

- **Status:** consensus-refined plan complete (Planner → Architect → Critic, APPROVED); zero changes
  applied; ready for any session.
- **Plan & spec:** [`.omc/plans/server-request-input-blocker.md`](../../.omc/plans/server-request-input-blocker.md)
  — full components, RALPLAN-DR, ADR, testable acceptance, risks, implementation order. **Trust the
  plan, not this summary.** Requirements record:
  [`.omc/specs/deep-interview-server-request-input-blocker.md`](../../.omc/specs/deep-interview-server-request-input-blocker.md).
  Verified codebase exploration the plan rests on:
  [`.omc/state/ib-explore-network.md`](../../.omc/state/ib-explore-network.md) (request/response path),
  [`.omc/state/ib-explore-ui.md`](../../.omc/state/ib-explore-ui.md) (overlay + input infra).
- **Scope:** client-only (`FS1/`). **No `go/` or `Local*Backend` change** — it wraps the per-domain
  backend port at the composition root, so there is nothing to mirror and the "서버 = go + localbackend"
  parity rule does not apply. localbackend stays uniformly ON (no per-mode disable).

### Design (the load-bearing decisions)

- **Enrollment seam = per-domain `IXBackend` port decorator (default-on, opt-out).** The only seam
  common to BOTH go-server and localbackend is the per-domain port (`HttpTransport` is online-only;
  no correlation id exists; localbackend bypasses HTTP). One `InputBlocking{Domain}Backend` per domain
  wraps every method through `IServerRequestBlockService.Track(inner.X(...), routeLabel)`. Rejected:
  an opt-in `ServerCommandRunner` at call sites (silent under-block, no global coverage of the wheel /
  a second popup's button); hooking `NetworkClientBase.SendAsync` (online-only, Steam build uncovered).
- **Tracking = id registry, not a bare counter.** `ServerRequestBlockState` holds
  `Dictionary<long, InFlightEntry>` + a monotonic `nextId`; `IsBlocked = count > 0`. Idempotent
  remove-by-id ⇒ no underflow, and a late response after timeout no-ops.
- **Overlay = thin sibling, not reuse.** `InputBlockOverlay` clones `LoadingOverlay`'s structure
  (`loading-compass`, picking-mode cover, persistent DI prefab) but is translucent and request-driven
  (sortingOrder 190, below Toast 200). Do NOT generalize `LoadingOverlay` — it is opaque (`--panel-bg`)
  and scene-transition-bound, and would fight a concurrent transition.
- **Mouse-wheel/camera/world/ESC = `GameplayInputBlockState` keys.** A UI cover only eats UI-layer
  events; the mouse-wheel camera zoom reads `Mouse.current` directly. The service raises the single
  `"ServerRequest"` key on movement / cameraZoom / cameraPan / worldInteraction / shortcut.

### Components (target files)

1. `FS1/Assets/Scripts/Models/Application/ServerRequestBlockState.cs` (+ `IReadOnlyServerRequestBlockState`
   / `IServerRequestBlockState`) — the id registry; `Register(label, nowSec)` takes the start timestamp
   as a param (service passes `Time.unscaledTime`; tests pass synthetic) so the registry is pure and
   `RemoveExpired(cutoffSec, …)` is param-testable.
2. `FS1/Assets/Scripts/Models/Application/ServerRequestBlockService.cs` (+ `IServerRequestBlockService`)
   — `Track<T>` (exempt-check → `Register` → `try/finally Unregister`), the single side-effect writer,
   the unscaled-time watchdog + Stage-2.
3. `FS1/Assets/Scripts/Core/UI/InputBlockOverlay.cs` (+ `IInputBlockOverlay`),
   `UI/Common/input-block-overlay.{uxml,uss}`, `Assets/Prefabs/UI/InputBlockOverlay.prefab`.
4. `FS1/Assets/Scripts/Backend/Blocking/InputBlocking{Domain}Backend.cs` (+ `I{Domain}BackendInner`)
   per decorated domain.
5. `FS1/Assets/Scripts/Backend/Blocking/ServerRequestExemptions.cs` — the central opt-out label set.
6. DI wiring in `FS1/Assets/Scripts/Core/DI/ProjectLifetimeScope.cs`.
7. Patch `FS1/Assets/Scripts/Game/World/Homestead/PlacementInputBinder.cs` (leak fix).

### How to execute (essentials for a fresh session) — the consensus gotchas

Each of these passes the registry unit test but breaks in play mode if wrong; they are the precision
points the Architect + Critic surfaced.

1. **Single-instance DI.** Register the service EXACTLY ONCE:
   `builder.RegisterEntryPoint<ServerRequestBlockService>(Lifetime.Singleton).As<IServerRequestBlockService>().AsSelf();`.
   A `Register<>()` + `RegisterEntryPoint<>()` pair creates TWO instances — the `Track`-facing one and
   the watchdog/overlay one diverge (the codebase warns about this at `ProjectLifetimeScope.cs:983/991/1035`).
   Add a single-instance `ReferenceEquals` check.
2. **Unscaled wall-clock.** The watchdog now-source MUST be `Time.unscaledTime` / `Time.realtimeSinceStartup`,
   never `IGameClock` or `Time.time` — a `timeScale==0` state (pause, cutscene, MQ1 cinematic) would
   freeze the 15s cutoff → permanent lock. The overlay spinner MUST use `Time.unscaledDeltaTime` (a
   verbatim clone of `LoadingOverlay`'s `Time.deltaTime` freezes the compass at pause).
3. **Single side-effect writer.** All side-effects (cover, keys, spinner) flow from one place computing
   `shouldBlock = IsBlocked && !manuallyReleased`. The input-eating picking cover drops the INSTANT
   `shouldBlock==false`; only the visual dim fades over `FadeOutMs` (`picking-mode=Ignore` during the
   fade) — else a request that showed the dim leaves a ~300ms post-request input micro-lock.
4. **Two-stage release.** At ~5s (before the 15s hard cap) the overlay surfaces an ESC/취소 force-release
   → sets `manuallyReleased=true` (cleared only at `InFlightCount→0`). The Stage-2 ESC key MUST be read
   by the overlay directly: the block raises `SetShortcutBlocker`, which makes the `HudInputDriver`
   ESC/back chain inert, so the 취소 button on the 190 overlay is always safe but ESC routed through the
   blocked chain would be dead. Disarm-until-drain is accepted; documented residual: the await is
   uncancellable (no CT), so a manually-released request may still apply and a re-tap can double-submit
   — strictly better than today (no guard on many buttons) and far better than a frozen 15s screen.
5. **Per-domain rebind invariant (hold every domain):** the marker + decorator move onto the PORT
   binding ONLY; `.As<ILocalStatusLoader>().AsSelf()` STAYS on each `LocalXBackend` concrete exactly as
   today. `RunBootDiSmoke` must stay green after every rebind. **Track is the highest-risk rebind** — it
   has a second `RunBootDiSmoke` reference-equality assertion AND the cross-domain GetItem accumulation
   injection that must keep injecting the `LocalTrackBackend` concrete (NOT the decorator). Confirmed
   against code: the marker rebind does NOT break the reference-equality assertion — it keys off the
   `LocalXBackend` `.AsSelf()` concrete + the `ILocalStatusLoader` collection (`RunBootDiSmoke.cs:320-412`),
   neither touched by the decorator.
6. **Decorated-surface set.** Decorate (block): Facility (9 methods), Trade (Buy/Sell), Cargo
   (Load/Unload/UnloadAll), Mail (Read/Receive/ReceiveAll/Delete), Port (ReqCrewHire), Fleet (Target),
   Track (accept/reward/goto), User/Prologue (one-shot acks), Cheat (dev-only/optional). Do NOT decorate
   `IAuthBackend` (login keeps its own `login__loading-compass` spinner). The `ServerRequestExemptions`
   list (unique, stable route labels) needs ONLY the exempt methods that SHARE a decorated port:
   `Trade.GetPortStatus`, `Mail.RefreshStatus`, `Port.ReqPortStatus` + `ReqCrewPortStatus`, `Fleet.Path`
   + `Arrive` (auto follow-ups of the `Target` gesture). The post-login sweep (`IPostLoginGameStateLoader`,
   calls `ILobbyClient.ReqXStatus` directly) and transport infra (ping/pushd/gateway-status/registerChat)
   never pass a domain port → auto-exempt by construction (a list entry for them is inert).
7. **Guard removal (clean, per-domain, same unit as the decorator)** so a stale guard never masks
   verification: `ProductionPopupView.collecting` + `FacilityEditController.isProcessingButton` (Facility),
   `StoragePopupView.moveInFlight` (Cargo), `MailHudViewModel.isLoading` (Mail). Remove ONLY the
   request-re-entry role — `moveInFlight`/`isProcessingButton`/`isLoading` are read by adjacent grid/
   button/UI-binding logic; `isLoading` may also drive a visual loading affordance. Verify each popup
   after removal.
8. **Placement leak fix.** `PlacementInputBinder` reads raw `Mouse/Touch/Keyboard` and checks only UGUI
   for "over UI", bypassing both the UI cover and the gameplay keys. Inject `IReadOnlyGameplayInputBlockState`
   into `Construct` (`PlacementInputBinder.cs:40-47`); early-return in `Update()` right after the existing
   `if (!isPlacing) return;` (line 62) when `IsWorldInteractionBlocked.Value`. Verified safe:
   `BuildPlacementService` raises only `SetMovementBlocker`, never `SetWorldInteractionBlocker`, so the
   early-return cannot self-deadlock placement (`FacilityClickHandler.cs:177` is the existing precedent).

### Implementation order

1. Framework: State + Service + `ServerRequestExemptions` + DI + entry point. New
   `Editor/Diagnostics/RunServerRequestBlockTests` MenuItem runner covering the PURE REGISTRY only
   (param-driven `RemoveExpired` cutoff, idempotent `Unregister`, concurrent count→0). It CANNOT prove
   the time source, the `IsBlocked→overlay/keys` wiring, show-delay, or Stage-2 — those are play-mode.
2. `InputBlockOverlay` (prefab/UXML/USS at sortingOrder 190, translucent `--scrim-bg` token, unscaled
   spinner, show-delay ≈300ms / fade-out ≈300ms, Stage-2 affordance) + DI prefab registration +
   eager-resolve hidden; wire the `[SerializeField]` prefab in `BootstrapScene.unity`.
3. Pilot = Facility, as ONE unit: decorator + marker + DI rebind + remove its two guards + verify
   end-to-end (online + localbackend, mouse-wheel block) with no old guard masking the result.
4. Roll out the rest, each the same unit: Trade, Cargo, Mail, Port/Inn, Fleet, Track, User/Prologue.
5. PlacementInputBinder leak fix.

### Verification

- `unity-cli editor refresh --compile` clean; `unity-cli menu "FS1/Test/Run ServerRequestBlockTests"`
  green; `RunBootDiSmoke` green after each domain rebind (+ the single-instance `ReferenceEquals` check).
- Manual play-mode: dim+spinner after ~300ms on a slow request; mouse wheel cannot zoom while blocked;
  5 concurrent requests hold the block until all return; ESC/취소 escape at ~5s; "응답 지연" toast at 15s;
  a `timeScale==0` cutscene mid-block does not extend the cutoff and the compass keeps spinning; no dim
  flash on fast localbackend mutations but a double-tap is still absorbed; a tracked request during a
  guided tutorial step (`Mq2GuidedProducePresentationStep`) does not deadlock.
- Force a hung request via a debug route override (unrouted/black-hole endpoint, or a test `Track` inner
  `UniTask` that never completes) to exercise the Stage-2 + 15s + toast path.

### Key files (read header comments before touching)

- `Models/Application/GameplayInputBlockState.cs` — the existing multi-key gameplay blocker; raise the
  new `"ServerRequest"` key on it.
- `Core/UI/LoadingOverlay.cs` + `UI/Common/loading-overlay.{uxml,uss}` — the structural template for the
  sibling (asset, 120°/s rotation, picking cover, persistent DI prefab pattern, sortingOrder convention).
- `Backend/I*Backend.cs` + `Backend/Dev/*BackendResolverForDev.cs` + `Core/DI/ProjectLifetimeScope.cs`
  — the ports + the build-gated registrations the per-domain rebind edits.
- `Editor/Diagnostics/RunBootDiSmoke.cs` — the reference-equality assertions + where to add the
  single-instance check.
- `Game/World/Homestead/PlacementInputBinder.cs` — the leak fix.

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
