# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. Entries are removed from this queue once their implementation is complete.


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
tax. **phase 1** (per-port 시세 + static buy & sell geography), **the per-port 총독 trade tax** (read +
formula + WRITER), **the raw-inputs / client-computes / total-price transport**, and **phase 2** (시세
mean reversion — a scheduled mean-reverting recovery to 100, recomputed **hourly** by a realmd cron (go)
+ a login wall-clock catch-up (localbackend); plus the per-port commerce-level READ seam, default
lv1/exp0), and **phase 3** (buyableCount: per-(port,item) stock = `Market.BaseBuyableAmount` × commerce
weight, minus a per-user bought tally that restocks every `TradeGoodsRefillCycleSec`) are all **built
and verified on both runtimes**. The 시세 now MOVES — the realmd cron / localbackend catch-up is the
writer; a (port, goods) with no stored percent still reads the default 100.
**phase 4** (거래량 즉시 반영 / trade impact — the **immediate** buy/sell-volume 시세 reaction applied inline at
trade commit, not a schedule job) is also **built and verified on both runtimes**: a buy raises the
(port, goods) 시세, a sell lowers it, proportional to quantity.
**phase 5** (market events 폭등/폭락/품귀/과잉) is also **built on both runtimes**: per-(port,goods) random
events folded into the 10-min schedule (event pass → mean reversion), forcing the 시세 into the event's
band while active, plus the 품귀/과잉 trade-impact modifier on a not-in-market sell and the 품귀/과잉 in-market
buyableCount STOCK modifier (Shortage↓ / Glut↑, a live overlay leaving the bought window event-agnostic).
Remaining work: **phase 6** the commerce-level lifecycle (exp gain + time-decay → level drop). Ported
from the UWO reference (events simplified to a uniform per-(port,goods) dice — see phase 5).

### Phase progress

| Phase | Scope | Status |
|---|---|---|
| phase 1 | per-port 시세 (static) + static buy/sell geography + real proto/seam + `Market` membership (`Port.MarketItemNos` retired) | ✅ **done** — both runtimes, verified |
| tax | per-port 총독 tariff: buy add-on + sell customs-on-fraction (read + formula + WRITER) | ✅ **done** — both runtimes (`SetTaxPermille` with write-time clamp; no in-game caller yet) |
| transport | raw-inputs / client-computes / tax-included total-price / port_status market∪cargo | ✅ **done** — both runtimes |
| phase 2 (2차) | 시세 **mean reversion**: scheduled mean-reverting recovery to 100 (realmd hourly + localbackend catch-up), pivot-recovery speed per-port by commerce level × `Port.TradePower` × server CCU + the 총독 tax writer + the commerce-level **read** seam (Redis, default lv1/exp0) | ✅ **done** — both runtimes, verified |
| phase 3 (3차) | buyableCount (구매 가능 수량 / 재입고): per-(port,item) stock (`Market.BaseBuyableAmount` × commerce-level weight) − per-user bought tally, timed restock per `TradeGoodsRefillCycleSec`; buy gate + `BuyableCount` on port_status | ✅ **done** — both runtimes, verified (weighted by commerce level only; 시세-weighting + paid manual reset dropped from scope) |
| phase 4 (4차) | **거래량 즉시 반영 (trade impact)**: immediate buy/sell-volume 시세 reaction applied inline POST-COMMIT in lobbyd buy/sell + the localbackend twin (not a schedule job). Chosen design (tuned in `balancing_html/trade/trade_impact.html`): 가중완화 dev / 거래대금(notional) core / 로그 shape / 밴드-가장자리 edge damp; 발전도·동접은 phase-2 cvar 재사용. 시세 stored as unrounded double (wire rounds); atomic Lua read-add-clamp makes lobbyd a race-safe 2nd writer alongside the realmd cron (both additive-delta, no lost update) | ✅ **done** — both runtimes, verified |
| phase 5 (5차) | market events (폭등 Soar/폭락 Slump/품귀 Shortage/과잉 Glut): per-(port,goods) random occurrence/retention dice in the schedule's `tradeEvent` task (before mean reversion, no catch-up); an active event forces the 시세 into its cvar band each mean-reversion tick; 품귀/과잉 also modify a not-in-market sell's trade impact (skip / ×mult) AND scale an in-market goods' buyableCount stock (Shortage ×0.3 / Glut ×2.0, live overlay) | ✅ **done** — both runtimes |
| phase 6 (6차) | port commerce-level **lifecycle** (상업 레벨): exp gain + exp time-decay → level can drop, via a schedule job; feeds the phase-2 recovery speed | ⬜ not started |
| phase 6 (6차) | port commerce-level **lifecycle** (상업 레벨): exp gain + exp time-decay → level can drop, via a schedule job; feeds the phase-2 recovery speed | ⬜ not started |

Verified by: `go run fs1/cmd/serverparity` (clean) · the shared go↔localbackend parity fixture · go `genv` (incl. `trade_bought_test`: stock formula + window/reset) + route trade (incl. the buy stock-gate + `TestTradeBuyCargoFull` two-goods isolation) + `realmd/schedule` + `cvar` tests · localbackend `RunLocalTradeTests` (parity, mean-reversion SHAPE + catch-up + persistence round-trip, market∪cargo, `SellPricePercents` positional-width, + the phase-3 buyableCount cases: stock formula, stock−bought, window reset, over-stock reject, records-bought round-trip) + `RunSaveMigrationTests` + `RunBootDiSmoke` · integration `TestJ1_TradePricePercentMeanReversion_RealmdToBuySell` (also asserts a buy raises / a sell lowers the 시세 in real Redis). **phase-4 trade impact:** go `genv/trade_impact_test` (pipeline + ApplyImpact: stability/CCU/commerce/count effects + band clamp), `common/wredis` (`hash_test` in-memory + `hash_lua_test` REAL-Lua via miniredis: single + batch + corrupt-fallback + cron↔impact lost-update composition), the in-process handler-wiring `TestTradeImpactMovesSise` (buy raises/sell lowers via the real handlers), `realmd/schedule` cron delta-batch, + localbackend `RunLocalTradeTests` (30b economy buy/sell, 30c `TradeImpactCalculator` units + go↔C# parity constant, 30d band clamp). **phase-5 events:** go `realmd/schedule/trade_event_cycle_test` (scripted-rng occurrence/retention/type dice; evented key skips occurrence; retain-keep / retain-fail-delete; mean-reversion override forces 시세 into the event band), `genv/trade_impact_test` (`EventModifiers`: Shortage+not-in-market skip / Glut+not-in-market ×mult / in-market unchanged), `cvar/trade_event_cvar_test` (Schedule.TradeEvent parses from both yml), `route/trade/port_status_test` (`computePortGoods` carries `EventType`), + localbackend `RunLocalTradeTests` event cases (occurrence/retention pass, band override, impact mod, model load/persist round-trip, `ComputePortGoods` EventType).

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
  `{LocalTradeBackend, LocalBackendTradeEconomy, LocalTradePricePercentModel, LocalTradeTaxModel}.cs`.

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
  percent for anything it can buy or sell, so a future 시세 mean reversion may move ANY (port, goods) freely.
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
  - **tax (DONE)** = the per-port 총독 trade tariff (천분율): BUY tax added on top, SELL tax a customs
    levy subtracted on a fraction of the sell price. The read path + formula shipped with phase 1; the
    총독 tax WRITER (with its write-time clamp) landed with phase 2 — no in-game caller yet. See the tax
    section.
  - **transport (DONE — built with phase 1)** = raw-inputs / client-computes / total-price (above).
  - **phase 2 (2차) (DONE)** = 시세 **mean reversion**: the scheduled mean-reverting recovery to 100 (realmd
    hourly cron + localbackend login wall-clock catch-up), pivot-recovery speed modulated per-port by
    commerce level × `Port.TradePower` × server CCU, AND the 총독 tax writer (with its write-time
    upper-bound clamp), AND the commerce-level **read** seam (Redis `tradeCommerce:{serverId}:{portNo}` →
    default lv1/exp0; the writer/decay is phase 6). See the phase 2 section.
  - **phase 3 (3차)** = buyableCount (구매 가능 수량 / 재입고).
  - **phase 4 (4차)** = 거래량 즉시 반영 (trade impact): the **immediate** buy/sell-volume 시세 reaction applied
    post-commit in lobbyd `route/trade/{buy,sell}.go` + the localbackend twin (NOT a schedule job).
  - **phase 5 (5차) (DONE)** = the 4 market events (폭등 Soar/폭락 Slump/품귀 Shortage/과잉 Glut) as a uniform
    per-(port,goods) random dice in the schedule's `tradeEvent` task (no emergent trigger / world-cap /
    category / recovery-speed modifier — all dropped vs UWO). See the phase 5 section.
  - **phase 6 (6차)** = port commerce-level lifecycle (상업 레벨): exp gain + exp time-decay → level can
    drop, via a schedule job (login catch-up on localbackend); feeds the phase-2 recovery speed. FS1 keeps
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
  `LocalTradePricePercentModel` (same default-100, same key-encoding contract via the SQLite `redis` table).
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

### phase 2 (2차) — 시세 mean reversion (mean-reverting recovery to 100) — ✅ DONE (both runtimes, verified)

시세 drifts and recovers toward 100 — a mean-reverting process recomputed **hourly**: a realmd cron job
on go, a login wall-clock catch-up on localbackend. (The immediate buy/sell-volume reaction is NOT
here — phase 4.)

- **Formula (probability-bias, integer, go↔C# bit-parity).** Off the pivot: pick a direction by
  probability `pToward = clamp(probBase + |delta|/probDistDiv + pBonus, 50, probPCap)`; the toward-100
  step is scaled up by `asym` and the away step down, so the percent mean-reverts. At the pivot: a
  symmetric ±`random(0, timeRatio)` noise nudge. `pBonus`/`asym` scale with `stability × ccuFactor`; the
  result is clamped to the per-goods band (`Goods.Lower/UpperLimitPricePercent`). Full pseudocode is the
  "Mean-reversion formula (phase 2, LOCKED)" block below; the knob→file map + how to retune is
  `reference/trade_price_percent_mean_reversion_apply_guide.md`.
- **Recovery-speed modulation.** `stability` (0~1000) = 선형+시너지 of commerce level + `Port.TradePower`;
  `ccuFactor` = slope+clamp of server CCU. Busier / more-developed / more-populated ports revert faster.
- **Tuning = cvar** (`tradePricePercent` block, hot-reload on the go side) + the localbackend
  `LocalTradePricePercentCvar.cs` const mirror. Fields + defaults: the apply guide §3.
- **Files (source of truth — read the header comments before touching):**
  - **go formula + cycle** — `go/realmd/schedule/price_percent_mean_reversion.go`
    (`ComputeStability/ComputeCcuFactor/ComputePBonus/ComputeAsym/AdvanceTick` + `IRng`),
    `price_percent_mean_reversion_cycle.go` (`RunMeanReversionCycle` — ascending portNo from 2,
    settlement excluded, one HMSET per port), `price_percent_rng.go` (`NewRng`). The core lives in
    **`realmd/schedule`** with its sole caller — NOT in `lobbyd/genv`; the per-request 시세 store seam stays
    `genv.TradeStore`.
  - **go cron** — `go/realmd/schedule/trade_price_percent_job.go` (`RegisterTradePricePercentJob`, hourly
    per-server; CCU = `servers.population`), registered in `go/realmd/realmd.go`.
  - **C# twin** — `FS1/Assets/Scripts/Backend/TradePricePercentMeanReversion.cs` (byte-mirror) +
    `LocalTradePricePercentCatchup.cs` (catch-up at login + lazily before each
    trade/port_status/buy/sell: `steps = floor((now − lastAdvanced) / 3600)`, capped, stamp advanced by
    the applied whole-hours). Persistence stamp = the scalar redis-table key
    `tradePricePercentLastAdvanced:{serverId}` (localbackend-only; go's writer is the cron clock).
  - **cvar** — shared `fs1/cvar` package (`go/cvar/cvar.go` `FTradePricePercentCvar`), loaded by both
    lobbyd and realmd; `go/lobbyd/config/{default,kr_live}_cvar.yml` `tradePricePercent:` block; C# const
    mirror `LocalTradePricePercentCvar.cs`.
- **총독 tax WRITER (built with phase 2).** `genv.TradeStore.SetTaxPermille` writes
  `tradeTaxPermille:{serverId}` with a write-time clamp to `[0, MaxTaxPermille = 1_000_000]`; C# mirror
  `LocalTradeTaxModel`. No in-game caller yet — the writer + clamp ship so a future 총독 setter cannot
  store a negative or overflow-inducing tax.
- **Commerce-level READ seam (built with phase 2).** `genv.TradeStore.GetCommerce` reads
  `tradeCommerce:{serverId}:{portNo}` fields `level` + `exp`, each defaulting independently to lv1/exp0;
  C# mirror `LocalTradeCommerceModel` + `LocalTradeCommerceLoader` (SQLite `redis` table). The exp-gain +
  time-decay WRITER is phase 6 — until then every port reads the floor level 1.
- **CCU source.** lobbyd has live per-server CCU (`social/server.GetCcu`); realmd is a separate process so
  the cron reads the persisted `servers.population`. localbackend single-player ⇒ CCU = `ccuBase` ⇒
  ccuFactor ×1.0.
- **INTENTIONAL DIVERGENCE (storage/clock).** go reads/writes Redis per request and advances on the
  realmd cron; localbackend keeps an in-memory `Secure*` model + SQLite `redis` table and advances by
  wall-clock catch-up. Same formula, different storage + clock — only the SHAPE is parity-tested (produced
  values differ: independent worlds + RNG). See `STEAM_BUILD_MODE.md` §Trade 시세 +
  `LOCALBACKEND_NO_COUNTERPART.md`.
- **Verified.** `go test ./realmd/schedule/ ./lobbyd/genv/ ./cvar/` + `go run fs1/cmd/serverparity`
  clean; `RunLocalTradeTests` (incl. the §meanreversion SHAPE-parity, catch-up, and persistence
  round-trip cases); integration `TestJ1_TradePricePercentMeanReversion_RealmdToBuySell` (realmd moves a
  real-Redis percent → a docked bot buys & sells at the moved 시세).
- **Known follow-ups (open).**
  - **Read the 시세 percent once per request — done.** `buy.go` reads `GetPercent` once at the price gate and
    threads that same value through both the total (`BuyTotalWithPercent`) and the AverageCost basis
    (`BuyPriceWithPercent`), so the charged total and recorded cargo cost cannot disagree. phase-4's
    `ApplyImpact` is a SEPARATE post-commit writer (its own atomic Lua), not a within-gate read.
  - **Client tax-cache staleness.** `TradeStore` caches per-port `tax_permille` with no TTL; a mid-session
    change is absorbed by the price-drift gate + refetch — revisit once an in-game 총독 tax setter exists.
  - **Price-helper duplication.** `BuyPricePercentOf`/`SellPricePercentOf`/`IsHomeMarket` exist in go, the
    localbackend economy, and the client ViewModels; the parity fixture + positional-width test guard the
    math, but consider consolidating onto `TradePriceCalculator`.
- **CMS (user):** none new — the per-goods band (`Goods.Upper/LowerLimitPricePercent`) + `Port.TradePower`
  are authored & codegen'd; tuning is cvar.

### phase 3 (3차) — buyableCount (구매 가능 수량 / 재입고) — ✅ DONE (both runtimes, verified)

Per-user purchase-quantity limit + timed restock. The buy gate enforces it; port_status/buy/sell carry
the per-user remaining on each `co.FPortGoods.BuyableCount`. The client already uses `BuyableCount` to
cap the buy quantity (`MarketBuyPopupViewModel`) — no client change needed.

- **Stock formula (shared go↔localbackend, integer):**
  `stock = floor( Market.BaseBuyableAmount × (1000 + (commerceLevel−1) × TradeBuyableAmountCommerceLevelWeight) / 1000 )`.
  `commerceLevel` from the phase-2 commerce read seam (default 1 ⇒ ×1.0; lv2 ⇒ +10% at weight 100). FS1
  kept **only the commerce-level weight** — UWO's 시세/season/동맹/fleet-WPE weights were dropped (시세
  must not move the stock; season/nation systems don't exist).
- **Sold out at base 0:** `BaseBuyableAmount == 0` ⇒ stock 0 ⇒ `GetBuyableCount` returns 0, so the
  goods is **not buyable** (the buy gate rejects any count). There is no "unlimited" sentinel — a port
  that should stock plenty sets a high `BaseBuyableAmount`.
- **Per-user bought tally + restock window:** `remaining = max(0, stock − boughtThisWindow)`. A window
  starts at the first buy and restocks (tally → 0) every `TradeGoodsRefillCycleSec`; expiry is computed
  lazily on read (no write on the read path) and persisted lazily on the next buy. Buy over `remaining`
  ⇒ `CodeTradeNotEnoughStock` (handle:toast). **No paid manual reset** (UWO `tradeResetBought` — dropped
  from scope).
- **Storage (INTENTIONAL DIVERGENCE, same as 시세/tax/commerce):** go = Redis hash
  `tradeBought:{serverId}:{userId}:{portNo}` (one `state` field, JSON `{"reset":N,"items":{itemNo:count}}`),
  read per request, written best-effort post-commit (mirrors UWO's post-commit `updateBoughtTradeGoods`).
  localbackend = an in-memory `Secure*` model (`LocalTradeBoughtModel`, bought counts `SecureInt`) backed
  by the SQLite `redis` table under the SAME key string + JSON shape; wall-clock window check. The bought
  VALUES never match across runtimes — only the formula + window logic + key encoding are mirrored.
- **Files (source of truth — read the header comments):** go `genv/trade_bought.go` (the seam),
  `route/trade/{buy,port_status}.go` (gate 3.3 + post-commit `AddBought`); localbackend
  `LocalTradeBought{Model,Database,Loader}.cs` + `LocalBackendTradeEconomy.GetBuyableCount` +
  `LocalTradeBackend` (gate 7 + post-commit). No new migration (reuses the `redis` table).
- **CMS (user — DONE):** `Market.BaseBuyableAmount` column + `Const.TradeGoodsRefillCycleSec` (1800) +
  `Const.TradeBuyableAmountCommerceLevelWeight` (100).

### phase 4 (4차) — 거래량 즉시 반영 (immediate buy/sell-volume reaction / trade impact) — ✅ DONE (both runtimes)

A buy raises the (port, goods) 시세, a sell lowers it, proportional to quantity — applied **inline the
moment a trade commits** (POST-COMMIT, best-effort, mirroring the phase-3 `AddBought`) in lobbyd
`route/trade/{buy,sell}.go` and the localbackend `LocalTradeBackend.Buy/SellAsync`, **NOT** batched into a
schedule job (a deliberate divergence from UWO's `tradeTransactionSchedule`, which only accumulated
counts per trade and moved the price in the cron).

- **Pipeline (chosen design, tuned in `balancing_html/trade/trade_impact.html`):** `stability →
  impactDevBp → 거래대금(notional) core → 로그(log) shape → 밴드-가장자리(edge) damp → clamp`. 발전도(stability)
  + 동접(ccuFactor) reuse the phase-2 `tradePricePercent` cvar (`ComputeStability`/`ComputeCcuFactor`, now
  hosted in `genv/trade_impact.go`, shared by the mean reversion + impact). Impact-only constants live in
  a new `tradeImpact` cvar block (`devSpreadBp`, `devImpactWeightBp`, `volBp`, `coinDepth`,
  `edgeStartPercent`, `shapeScale`). `basePrice` = `Goods.BasePrice`; band = `Goods.Lower/UpperLimitPricePercent`.
  Integer bp coefficients are bit-parity go↔C#; the `coreMag/shape/damp` magnitude is double (`ln` is
  transcendental → SHAPE-parity only, authority-local).
- **Storage + atomicity:** the 시세 accumulates as an **unrounded double** in the SAME hash the mean
  reversion uses (wire rounds via `GetPercent`). lobbyd is the **2nd concurrent writer** of
  `tradePricePercents` (the realmd cron is the 1st), so the read→add→clamp→write is ONE atomic Lua step
  (`wredis.HAccumulateClampFloat`); the cron's writeback was switched to an **additive-delta batch**
  (`HAccumulateClampFloatBatch`) so the two writers compose instead of clobbering (no lost update). The
  delta is computed in Go/C# and only accumulated in Lua (formula not duplicated into Lua).
- **Apply seam:** go `genv.TradeStore.ApplyImpact` (reads commerce, computes the delta, atomic write) ↔
  C# `LocalBackendTradeEconomy.ApplyImpact` (mutates the in-memory `Secure*` model; `LocalTradeBackend`
  write-throughs). The pure pipeline mirror is `TradeImpactCalculator.cs`. localbackend is single-threaded
  under `mutationLock` (single-player) so it needs no Lua — the GO-server-only race.
- **CMS:** uses the global cvar `tradeImpact` (`volBp`/`coinDepth`), NOT per-goods CMS columns. The UWO
  per-goods `marketPriceVolumeBase` + `MarketPriceDateVolume` (30-day launch ramp) are NOT implemented — a
  possible future per-goods refinement (would layer over the cvar as per-goods overrides).

### phase 5 (5차) — events (폭등/폭락/품귀/과잉) — ✅ DONE (both runtimes)

4 events, all per-(port,goods): 폭등=Soar, 폭락=Slump, 품귀=Shortage, 과잉=Glut. FS1 deliberately did NOT
adopt UWO's emergent threshold trigger / world-cap (`TradeEventPerWorld`) / per-category events /
대유행 / per-event recovery-speed modifier — the design was simplified to a uniform per-(port,goods)
random dice driven by the existing schedule. The event store decides ONLY occurrence/deletion; the 시세
is set by the mean reversion (an active event forces it into the event band). Code is the source of
truth — read the header comments before touching:

- **cvar (no CMS):** all event constants are the cvar `tradePricePercent.schedule.tradeEvent` block
  (sibling of + ABOVE `meanReversion`): `occurProbBp` (0.1% = 10bp, per-(port,goods) occurrence),
  `retainProbBp` (80% = 8000bp, per-fire retention), and the 4 bands `soar 130-200 / slump 50-80 /
  shortage 110-180 / glut 60-90` with `glut.impactMultBp` (20000 = ×2.0). Event-type pick is 1/4 uniform.
  go `go/cvar/cvar.go` `FTradeEventCvar`; C# mirror `LocalTradePricePercentCvar.Schedule.TradeEvent`.
- **Occurrence/retention (the `tradeEvent` task):** runs ONCE per schedule fire BEFORE the N
  mean-reversion cycles, and — unlike mean reversion — does **NOT** catch up (a missed fire is not
  replayed). Per port (ascending, settlement excluded), per tradable+valid-band goods: if already
  evented → roll retention (keep/delete) and continue REGARDLESS; else roll occurrence → on a hit pick a
  type 1/4 and store it. go `go/realmd/schedule/trade_event_cycle.go` `RunTradeEventCycle` (wired in
  `trade_price_percent_job.go`); localbackend `LocalTradePricePercentCatchup.RunTradeEventPass` (×1 per
  catch-up pass). Store: go Redis hash `tradeEvents:{serverId}:{portNo}` field=goodsNo value=int(1..4),
  no expiration key; localbackend Secure* `LocalTradeEventModel` + the SQLite `redis` table (same key/JSON).
- **시세 band override (in mean reversion):** an active-event (port,goods) gets its 시세 re-rolled into
  the event band `[lower, upper]` every mean-reversion tick (replacing the normal recovery), clamped to
  the EVENT band. go writes it as an additive delta into the existing atomic batch (Option A — composes
  with the concurrent impact writer); localbackend (single writer) sets the absolute value. go
  `genv.EventBand` + `RunMeanReversionCycle` (per-fire event snapshot threaded in); localbackend
  `LocalTradePricePercentCatchup.RunOneCycle`.
- **Impact modifier (품귀/과잉, 시세):** applies ONLY to a NOT-in-market goods (reachable via sell).
  Shortage → the sell skips the 시세 impact entirely; Glut → the impact is over-applied ×`glut.impactMultBp`.
  in-market goods get no 시세 impact modifier (their 품귀/과잉 effect is the buyableCount one below). go
  `genv.TradeStore.ApplyImpact`; localbackend `LocalBackendTradeEconomy.ApplyImpact`.
- **buyableCount modifier (품귀/과잉, in-market 구매 가능 수량):** for an IN-market goods the active event scales
  the per-window STOCK ceiling by a cvar bp multiplier — Shortage ×`shortage.buyableMultBp` (3000=×0.3),
  Glut ×`glut.buyableMultBp` (20000=×2.0) — as a LIVE OVERLAY read on every buyableCount request. The
  modifier touches ONLY the stock ceiling; the per-user bought tally + its `TradeGoodsRefillCycleSec` window
  stay event-agnostic, so the 10-min event cadence is decoupled from the 30-min restock window (when the
  event clears, the next request prices the unmodified stock again). `stock <= 0` (SOLD OUT) is immune; a
  `multBp <= 0` (unset) is ignored (×1.0 fail-safe — never zero a port out). Soar/Slump leave stock
  unchanged. Covers BOTH the buy gate and the port_status/buy/sell display through the one shared seam. go
  `genv.applyEventBuyableMod` (in `BuyableCountAt`/`GetBuyableCount`, trade_bought.go); localbackend
  `LocalBackendTradeEconomy.ApplyEventBuyableMod` (in `GetBuyableCount`).
- **Client:** `co.FPortGoods.EventType` (enum `trade_event_type`, codegen) carries the active event per
  goods on port_status/buy/sell (populated by `computePortGoods` / `ComputePortGoods`) so the client shows
  a per-goods indicator; the client does NOT recompute price from it (the moved percent already reflects
  the band). `BuyableCount` on the same `FPortGoods` already carries the event-modified remaining, so the
  client's buy-quantity cap follows automatically (no client change).

### phase 6 (6차) — port commerce-level lifecycle (상업 레벨) — ⬜ NOT STARTED

Each port has a **commerce level (상업 레벨)** with backing **exp**: exp rises (gain source TBD),
**decays over real time**, and the level is recomputed from exp so it can **drop**. A realmd schedule
job runs the decay (login catch-up tick on localbackend). The commerce level + `Port.TradePower` drive
the phase-2 시세 pivot-recovery speed (see phase 2).

**The READ-with-default seam is built in phase 2** (Redis `tradeCommerce:{serverId}:{portNo}` →
default `level=1, exp=0`); phase 6 adds the **writer**: exp gain + the time-decay job that recomputes
(and can drop) the level.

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
- **Open (decide at phase 6 start):**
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
- **WRITER (DONE — built with phase 2):** `genv.TradeStore.SetTaxPermille` writes the frozen hash with a
  write-time clamp to `[0, MaxTaxPermille = 1_000_000]` (guards the customs/total overflow — reads only
  clamp negatives); C# mirror `LocalTradeTaxModel`. There is **no in-game caller yet** (no 총독 UI/handler
  sets a per-port tax), so tax is effectively 0 in play — the writer + clamp ship so a future setter
  cannot store a negative or overflow-inducing tax.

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

- **Mean reversion** (phase 2) (`tradeTimeSchedule.lua`): per cycle `percent += addition`, where direction
  is biased toward a pivot (100, or active-event band midpoint) with `60 ± (percent−pivot)`
  probability and asymmetric magnitude around 100; clamp to the per-goods band
  `[Goods.LowerLimitPricePercent, Goods.UpperLimitPricePercent]` or the active event band.
  Mean-reverts to 100. **FS1 modulates the recovery speed per port by commerce level × `Port.TradePower`
  × server CCU (formula DECIDED — 확률편향; see phase 2); UWO had no per-port modulation.**
- **Volume reaction** (phase 4 — DONE) — FS1 applies this **immediately at trade commit** (post-commit
  per trade), not as UWO's batched `tradeTransactionSchedule` cycle. UWO accumulated net buy(+)/sell(−)
  via `HINCRBY townTradeTransactionCounts` per trade and moved the price in the cron (`addition =
  floor(volumeRatio × netQty / marketPriceVolume)`); FS1 folds the per-trade delta straight into the
  percent (pipeline: stability → impactDevBp → 거래대금(notional) → 로그(log) → 밴드-가장자리 damp, an additive
  delta atomically accumulated — see the phase-4 section). So FS1 needs no `tradeTransactionCounts` hash.
- **Mean-reversion formula (phase 2, LOCKED — integer, server↔client parity).** This block + the shipped
  code (`price_percent_mean_reversion.go` ↔ `TradePricePercentMeanReversion.cs`) are the AUTHORITATIVE
  spec. (The interactive simulator `reference/trade_price_percent_mean_reversion.html` is **gitignored /
  non-durable** — trust THIS block / the code. Its DEFAULT selection (선형+시너지 · 기울기+클램프 ·
  확률 편향) IS this shipped design; it also offers UNCHOSEN alternatives (drift/decay/AR(1), other
  stability/ccu methods) for exploration. See `reference/trade_price_percent_mean_reversion_apply_guide.md`
  for the snapshot↔cvar mapping.) Chosen design: stability = 선형+시너지; 동접 배수 = 기울기+클램프(method
  B); mean reversion = 확률 편향(prob). All `/` are integer truncation. Tuning = cvar `tradePricePercent.*` (go) / `LocalTradePricePercentCvar`
  (localbackend). Per-port inputs: `C` = commerce level (1..10, default 1), `T` = `Port.TradePower`
  (1..100), `CCU` = server 동접 (realmd: `servers.population`; localbackend: `ccuBase` ⇒ ×1.0). Per-goods
  band `[Goods.LowerLimitPricePercent, Goods.UpperLimitPricePercent]`.
  ```
  # per-port scalars (once)
  cNorm     = clamp((C-1)*1000/9 , 0,1000)
  tNorm     = clamp((T-1)*1000/99, 0,1000)
  linear    = (commerceWeight*cNorm + tradePowerWeight*tNorm) / (commerceWeight+tradePowerWeight)
  synergy   = cNorm*tNorm / 1000
  stability = (synLinWeight*linear + synSynWeight*synergy) / (synLinWeight+synSynWeight)   # 0~1000
  ccuFactor = clamp(10000 + (CCU-ccuBase)*ccuSlopeBp/ccuBase , ccuMinFactorBp, ccuMaxFactorBp)
  pBonus    = (stability*probPortBonus/1000) * ccuFactor/10000                              # %p
  asym      = clamp((stability*probStepAsym/1000) * ccuFactor/10000 , 0, probAsymCapBp)     # bp
  # per (port,goods), each hourly tick:
  delta = percent - 100
  if delta == 0:
      percent += randSign() * random(0, timeRatio)
  else:
      pToward = clamp(probBase + abs(delta)/probDistDiv + pBonus , 50, probPCap)            # %
      toward  = rand(0..99) < pToward
      mult    = toward ? (10000 + asym) : (10000 - asym)
      step    = random(0, timeRatio) * mult / 10000
      percent += (toward ? -sign(delta) : +sign(delta)) * step
  percent = clamp(percent, LowerLimitPricePercent, UpperLimitPricePercent)
  ```
  Notes: (1) the prob mean reversion's per-tick movement IS `step` — there is no separate noise term, so the
  `minNoiseScaleBp/maxNoiseScaleBp` AND `minRevertBp/maxRevertBp/maxRevertHardBp` knobs (the UNCHOSEN
  proportional-revert design, present only in the simulator HTML) are **NOT shipped cvars** — the live
  `tradePricePercent` block has only the `prob*` / `ccu*` / weight / `timeRatio` fields.
  (2) localbackend runs the SAME formula but advances it by **real wall-clock catch-up** (see phase 2
  Decided); single-player ⇒ `CCU=ccuBase` ⇒ `ccuFactor=10000` (×1.0). (3) the mean reversion only RECOVERS
  toward 100 — the buy/sell-volume push is phase 4.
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
- **Events (phase 5 — DONE, 4 events):** 폭등=Soar, 폭락=Slump, 품귀=Shortage, 과잉=Glut — all
  per-(port,goods). FS1 deliberately diverged from UWO: NO emergent threshold trigger, NO session-count
  expiry, NO world-cap / per-category events, NO 대유행, NO per-event recovery-speed modifier — instead a
  uniform per-(port,goods) random occurrence dice (`occurProbBp`) + a per-fire retention dice
  (`retainProbBp`), run once per schedule fire in the `tradeEvent` task (no catch-up). The event store
  decides only occurrence/deletion; while active, the mean reversion re-rolls the 시세 into the event's
  cvar band each tick (replacing the recovery), clamped to that band. 품귀/과잉 additionally modify a
  NOT-in-market sell's trade impact (Shortage skips, Glut over-applies ×`glut.impactMultBp`) AND scale an
  IN-market goods' buyableCount STOCK ceiling (Shortage ×`shortage.buyableMultBp`, Glut ×`glut.buyableMultBp`)
  as a live overlay leaving the bought window event-agnostic. Full description: the phase 5 section above.

- **Reference source (UWO):** scheduler `reference/old_uwo/server/node/src/realmd/schedule/townTrade.ts`
  (registered in `schedule/index.ts`); price formula `formula/index.ts:622-648`; Lua under
  `redis_script/town/` (`tradeTimeSchedule`, `tradeTransactionSchedule`, `updateTradeEvents`,
  `tradeExpireEvent`, `loadTrade…`); CMS `cms/{tradeGoodsDesc,tradeDesc,tradeEventDesc,
  tradeEventCategoryPriceDesc,tradeAreaTileDataDesc,townDesc}.ts`; client read
  `lobbyd/packetHandler/common/getTownTradePricePercents.ts` (the read packet to port); buy/sell
  `…/town/tradeBuy.ts`; pubsub `lobbyd/lobbyPubsub.ts:178-260,322-329`.
  **phase 6 commerce level:** scheduler `realmd/schedule/townInvestment.ts` (registered in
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
| TradeGoods (→ goods) | `basisDucat` = existing **`Goods.BasePrice`** (reuse — phase 1, DONE) · **`Goods.UpperLimitPricePercent` / `Goods.LowerLimitPricePercent`** (per-goods 시세 clamp band — phase 2, **DONE: added + codegen'd**; FS1 names for UWO `marketPriceTop/BottomPercent`) · `marketPriceVolumeBase` (volume reaction — NOT adopted; phase 4 uses the global cvar `tradeImpact` `volBp`/`coinDepth` instead) · category · `eventTimeMin/Max` · season (events — phase 5) |
| Town (→ port) | **`Port.TradePower` (1~100)** (per-port 시세-recovery weight — phase 2, **DONE: added + codegen'd**) · `rtc` (timezone, mean reversion stagger — phase 2) · `townSize` / `nationId` / region (events — phase 5). The per-port **commerce level (상업 레벨)** is runtime Redis state (read-with-default in phase 2; lifecycle in phase 6), NOT a CMS column. |
| **`Market` table** (PortNo × ItemNo) — phase 1, **DECIDED: make** | `No, PortNo, ItemNo, BuyPricePercent`. `BuyPricePercent` = per-port static **buyPrice** modifier (**구매가 전용**, not in sellPrice; **100 = ×1.0**). Item→goods is **1:N** (one item → multiple goods via `ItemNoRow.GoodsNoRows`): buy + port_status fan a market item out to all its tradable goods, and the goods-keyed seam resolves goods→item unambiguously. **Rows = market membership → `Port.MarketItemNos` is retired** (single source). `cms_test.go::testTradeCms` validates each `Market.ItemNo` resolves to tradable goods. (phase 3 **DONE**: the `BaseBuyableAmount` column here is the per-(port,item) base stock for buyableCount — `0` = sold out / not buyable.) |
| TradeEvent **— phase 5: NOT a CMS table** | The 4 events' constants (occurrence/retention probabilities + the 4 시세 bands + the Glut over-apply multiplier) are the cvar `tradePricePercent.schedule.tradeEvent` block, NOT CMS — no user data. |
| TradeEventCategoryPrice **— NOT adopted** | per-category event bands — dropped (FS1 events are per-(port,goods), not per-category). |
| Trade quantity / restock **— phase 3, DONE** | `Market.BaseBuyableAmount` (per-(port,item) base stock; `0` = sold out / not buyable) + `Const.TradeGoodsRefillCycleSec` (restock period) + `Const.TradeBuyableAmountCommerceLevelWeight` (commerce-level stock weight). Dropped vs UWO: the 시세/season/동맹/WPE stock weights and the paid manual reset (`TradeGoodsRefillDayLimit` + refill-reset point cost). |
| MarketPriceDateVolume **— NOT adopted** | day 1..30 → volume rate (launch ramp): phase 4 ships without a launch ramp (uses the flat global cvar `tradeImpact`); a possible future per-goods/time refinement |
| Commerce level **— phase 6** | a `TownDevelopExp`-equivalent exp→level table (`accumulateExp` thresholds) + the decay const (UWO `InvestDevelopExpMinusPer` = 0.001) + the max-level source (UWO `MaxDevelopLvOfTownSize{size}` = 10). FS1 keeps **only commerce** (no industry/armory). |
| `Port.SellPricePercents` (sell matrix) **— phase 1** | per-(port, goods) static **sellPrice** modifier (default **100 = ×1.0**; like `Market.BuyPricePercent`). **Dense** (all goods, default 100) because sell is NOT port-restricted. Carries the whole sell geography (distance/taste baked in). = UWO's `TradeGoodsTownMatrix`, row-wise on `Port`. |
| Tax — **DONE** (built with phase 1) | The CMS piece is `Const.TradeSellCustomsValueFactorPermille` (=500, the sell-tax taxable-base fraction). The per-port 총독 tax **rate** is runtime state (go Redis hash `tradeTaxPermille:{server}` / localbackend Secure* `LocalTradeTaxModel`), NOT a CMS table — it is set by the future 총독 tax writer (phase 2). |
| Const | **phase 1 (sell + tax) — DONE:** `trade_local_goods_buyback_permille` + `trade_sell_customs_value_factor_permille` (/1000). **phase 2 mean reversion recovery tuning = cvar `tradePricePercent` (NOT CMS Const).** **phase 4 (volume reaction):** `MarketPriceVolumeRatio`, `MarketPriceMin/Max`, `MarketVolumePeopleBase/Default`. **phase 5 (events) — DONE, NOT CMS Const:** the event bands + occurrence/retention probabilities + Glut over-apply multiplier are the cvar `tradePricePercent.schedule.tradeEvent` block (no `TradeEventPerWorld`/`TradeEventRate`/category consts — those UWO concepts were dropped). |
| Define | `TradeScheduleIntervalMin` (=60) |

Dropped vs UWO (4-event decision, no 대유행): `TradeAreaTileData` (`majorTrandStartDate` /
`majorTrandId`), `majorTrendHour`, `MajorTrendLimit`, and the 대유행 budget consts.

(`Const` / `Define` are CMS-exported key-value data in UWO, not source constants — port the actual
numbers from the CMS export.)

### Prerequisites — Claude (during implementation)

- **DB schema (go):** all live price state lives in Redis (per-server) — no MySQL price/volume/event
  tables. MySQL is touched only for the buy/sell side-effects (gold / cargo). **phase 3 buyableCount
  added NO MySQL table** (done): the per-user restock cache is the Redis hash
  `tradeBought:{server}:{user}:{port}` on go / the SQLite `redis` table on localbackend (Redis keys +
  localbackend store below).
- **Redis keys (go):** `tradePricePercents:{server}:{port}` hash field=goodsNo (current 시세, **done**)
  + `tradeTaxPermille:{server}` hash field=portNo (총독 tax, **done**); **phase 2** mean reversion mutates
  `tradePricePercents` in place (no new key) AND adds the per-port commerce **read** key
  `tradeCommerce:{serverId}:{portNo}` hash fields `exp`+`level` (absent ⇒ default lv1/exp0; mirror of
  UWO `townDevelopments:{town}` `commerce`/`commerceLevel`) — the read seam in phase 2, the writer/decay
  in **phase 6**. **phase 3** adds the per-USER buyableCount key `tradeBought:{serverId}:{userId}:{portNo}`
  (the ONLY per-user trade key — the rest are per-world): a hash with a single field `state` = JSON
  `{"reset":<windowStartUnixSec>,"items":{"<itemNo>":<count>}}`, read per request, written best-effort
  post-commit (**done**). **phase 4** (immediate volume reaction, **done**) mutates `tradePricePercents`
  in place per trade (atomic Lua accumulate-clamp) — no new key, and no UWO `tradeTransactionCounts`
  accumulation hash (the impact is applied straight per trade, not batched); **phase 5** (events, **done**)
  adds the per-(port) hash `tradeEvents:{serverId}:{portNo}` field=goodsNo value=int(1..4) — NO
  `…EventExpirations` key (retention is a per-fire dice, not session-count expiry). **No chart-history /
  prePrice keys** (chart permanently out). Namespaced by `serverId` (single realmd owns all servers;
  `wredis` keys use `server_id`). The integration `cleanupRedis` drains `tradePricePercents:*` +
  `tradeTaxPermille:*` + `tradeCommerce:*` + `tradeBought:*` + `tradeEvents:*`.
- **localbackend store (INTENTIONAL DIVERGENCE from go):** the runtime authority is a set of in-memory
  `Secure*` models — `LocalTradePricePercentModel` (시세) + `LocalTradeTaxModel` (tax) +
  `LocalTradeCommerceModel` (commerce) + (**phase 3**) `LocalTradeBoughtModel` (per-user buyableCount
  tally + restock window; counts `SecureInt`, window anchor `SecureLong`) + (**phase 5**)
  `LocalTradeEventModel` (per-(port,goods) active market event) — read/written during
  gameplay; a SQLite **`redis(key, value)` table** (value = JSON, mirroring go's Redis key strings 1:1)
  is the persistence backing — loaded into the models at game-load, write-through on change, never
  reloaded mid-session. (phase 2's catch-up tick advances the 시세 model; phase 3's bought write-through
  persists on buy; phase 5's event pass runs once per catch-up.) Each site carries `// SERVER-PARITY (INTENTIONAL DIVERGENCE)`; recorded in
  `STEAM_BUILD_MODE.md` § Trade 시세, `LOCALBACKEND_NO_COUNTERPART.md`, and `SQLITE_SCHEMA.md` § redis.
- **Proto / CMS schema / codegen:** the read packets (port_status/buy/sell) + the CMS descriptors are
  **done**; `co.FPortGoods` is now the committed shape `{GoodsNo, Percent, BuyableCount, EventType}` —
  phase 5 added the `event_type` field (enum `trade_event_type`) for the client's per-goods event
  indicator. No pubsub event packets: events surface on the existing port_status/buy/sell responses
  (the client polls), not a push.

### Notes

- **Resolved open-questions:** state-location (no go cache; seam reads Redis per request) and
  storage-go (Redis only, re-seed on loss) are in Decisions. The phase-2 schedule internals
  (fan-out / cadence / atomicity / localbackend advance) live under the phase 2 section, decided at
  phase-2 start.
- **Percent representation (decided — keep pivot 100):** store `pricePercent`, compute the coin price
  at read; keep `percent` and absolute `price` separate — do not collapse to a single coin field.
- **Hardest parts** (budget time here): the mean reversion bias math (exact integer truncation), Lua→Go
  atomicity, the fan-out decision, and keeping the go Redis mean reversion and the localbackend catch-up mean reversion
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

## Related deferred / open items (not features — pointers)

- **Distributed-session architecture review** — kick / pushd per-user / ownership design is
  implemented and integration-tested; open design questions (sweep removal, accountId-keying,
  ack-on-no-session, two ownership records) are written up for external review in
  `go/docs/dist_session_review.md` (§7). Pending external answers.
- **changeServer cross-server kick** — dormant. When server-switch is enabled, FS1's
  per-(account,server)-row ownership will not kick the account's session on a different server; an
  explicit account-level prior-session kick must be added. Tripwire documented at
  `go/lobbyd/session/kick_subscriber.go` (`pendingKicks`). Cross-cutting — also belongs in `TODO.md`.
- **realmd schedule framework** — realmd runs the phase-2 trade 시세 mean-reversion cron
  (`schedule.RegisterTradePricePercentJob`, hourly per-server) over its server-list provider — its first
  and currently only registered job.
