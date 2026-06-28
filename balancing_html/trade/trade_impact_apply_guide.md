# Trade impact (거래량 즉시 반영) — tuning apply guide

How to take a config from the simulator and apply it to the actual game **trial-error-free**. Tune in
the simulator, copy its saved config, paste it to me, and I edit the exact files below and run the §6
gates. The emphasis of this doc: **when you change a SELECTOR (option), what must change in code** — the
shipped code implements only the four selected options, so switching one is a re-implementation, not a
value tweak.

Simulator (beside this file): **`trade_impact.html`** — open in a browser. Per-step option chips +
sliders + a tuning-const panel; the saved config lives in **`trade_impact_config.js`** (the "설정 저장"
button writes it). Paste me that file's contents (or the relevant keys).

---

## 1. The simulator's selection IS the shipped formula

Each step has an option chip group. The **shipped design is one specific selection per group**:

| Step (selector) | Shipped option | Other options (exploration only — NOT in code) |
|---|---|---|
| 발전도 완화 `dev` | **가중완화 (`weight`)** | 완화없음 (`full`), sqrt 완화 (`sqrt`) |
| 본식 `core` | **거래대금 (`notional`)** | 선형 (`linear`), lot/tick (`lot`), 대량 프리미엄 (`premium`), 포화형 (`saturate`), AMM/유동성 (`amm`) |
| 거래량 곡선 `shape` | **로그 (`log`)** | 1차 (`linear`), 거듭제곱/지수 (`power`), 포화/상한 (`sat`) |
| 위치 감쇠 `edge` | **밴드 가장자리 (`edge`)** | 없음 (`none`), pivot 멀어짐 (`away`) |

The shipped go (`go/lobbyd/genv/trade_impact.go`) and C#
(`FS1/Assets/Scripts/Backend/TradeImpactCalculator.cs`) implement **exactly `weight` + `notional` + `log` +
`edge`** and nothing else. So:

- A saved config whose four selectors are still `weight / notional / log / edge` → a pure **tuning** change
  (§4, cvar values only).
- **Any** other selection on **any** of the four → a **method** change for that stage (§5, re-implement +
  add that option's constants).

The 발전도/동접 math (`ComputeStability` / `ComputeCcuFactor`) is SHARED with the phase-2 mean reversion and
lives in `genv/trade_impact.go`; it is not selectable here (the stability/ccu options live in the mean
reversion guide).

---

## 2. The full pipeline (so you know which constant feeds which stage)

Per trade, magnitude in %p. `S = 10000` (bp pivot). Integer bp stages first (bit-identical go↔C#), then
double stages (ln/pow are transcendental — authority-local, SHAPE-parity only, see §7):

```
stability   = ComputeStability(commerceLevel, Port.TradePower, cw, tw, synLinW, synSynW)   # 0..1000  [shared]
ccuFactor   = ComputeCcuFactor(ccu, ccuBase, ccuSlopeBp, ccuMin, ccuMax)                    # bp       [shared]
devBp       = S + stability*devSpreadBp/1000                                                # int
raw         = devBp*ccuFactor/S                                                             # int
impactDevBp = S + (raw-S)*devImpactWeightBp/S            # dev=weight                       # int
coreMag     = count*basePrice*volBp / (coinDepth*impactDevBp)   # core=notional             # double
shaped      = shapeScale*ln(1 + coreMag/shapeScale)            # shape=log                  # double
room        = side>0 ? upper-p : p-lower
mag         = (room<edgeStartPercent) ? shaped*room/edgeStartPercent : shaped               # edge
mag         = min(mag, room)                                                                 # edge
newPercent  = clamp(p + side*mag, lower, upper)          # side: buy +1 / sell -1, accumulated as DOUBLE
```

`count` = traded quantity; `basePrice` = `Goods.BasePrice` (per-goods CMS); `p` = current 시세 (the
edge-damp `room` input — gate-read, an accuracy-only stale value, see §7); `lower`/`upper` =
`Goods.Lower/UpperLimitPricePercent` (per-goods CMS band); `ccu` = live server CCU (go `server.GetCcu`;
localbackend single-player ⇒ `CcuBase` ⇒ ccuFactor ×1.0).

---

## 3. Workflow — what you do, what I do

1. You tune in the simulator → click **설정 저장** → paste me `trade_impact_config.js` (or the changed keys).
2. I read the four selector keys `dev / core / shape / edge`:
   - all four = `weight / notional / log / edge` → **Mode A (tuning only)**: I write constant values into the
     cvar (§4). No formula change.
   - any differ → **Mode B (option change)**: I re-implement that stage in go + C# and add its constants (§5),
     then apply the rest as Mode A.
3. I run the §6 gates and report.

The config also carries example/preview keys (`CL`, `TP`, `CCU`, `P`, `Q`, `BP`, `simmode`, `chart`,
`sim*`) — those are simulator readouts/UI state, **I ignore them** when applying (except `BP`, see §4's
per-goods note).

---

## 4. Mode A — tuning constants → cvar (the shipped `weight/notional/log/edge` design)

Only the constants the four shipped options actually use map to a cvar. Mapping by config key:

### 4a. trade-impact-OWN constants → `tradeImpact` cvar block

| `trade_impact_config.js` key | cvar yaml (`tradeImpact:`) | C# `LocalTradeImpactCvar` | used by | note |
|---|---|---|---|---|
| `k_devSpreadBp` | `devSpreadBp` | `DevSpreadBp` | devBp | |
| `k_devImpactWeightBp` | `devImpactWeightBp` | `DevImpactWeightBp` | dev=weight | 10000 = no softening |
| `k_volBp` | `volBp` | `VolBp` | core=notional | numerator coefficient |
| `k_coinDepth` | `coinDepth` | `CoinDepth` | core=notional | denominator scale; ≥1 (bigger ⇒ smaller move) |
| `k_edgeStart` | `edgeStartPercent` | `EdgeStartPercent` | edge | %p; ≥1 |
| `k_shapeScale` | `shapeScale` | `ShapeScale` | shape=log | %p; ≥1 |

### 4b. SHARED constants → reuse the `tradePricePercent` block (do NOT duplicate into `tradeImpact`)

The 발전도/동접 inputs are the SAME cvar fields the mean reversion uses. Change them via the phase-2
guide's mapping; they affect BOTH subsystems:

| config key | cvar yaml (`tradePricePercent:`) | C# `LocalTradePricePercentCvar` |
|---|---|---|
| `k_cw` | `commerceWeight` | `CommerceWeight` |
| `k_tw` | `tradePowerWeight` | `TradePowerWeight` |
| `k_synLinW` | `synLinWeight` | `SynLinWeight` |
| `k_synSynW` | `synSynWeight` | `SynSynWeight` |
| `k_ccuBase` | `ccuBase` | `CcuBase` |
| `k_ccuSlopeBp` | `ccuSlopeBp` | `CcuSlopeBp` |
| `k_ccuMinFactorBp` | `ccuMinFactorBp` | `CcuMinFactorBp` |
| `k_ccuMaxFactorBp` | `ccuMaxFactorBp` | `CcuMaxFactorBp` |

> Tell me explicitly if a shared-constant change is meant for impact only — it is NOT separable today
> (one set drives both). Splitting them is itself a Mode B-style change (new cvar fields).

### 4c. per-goods CMS — NOT cvar (your Excel)

| config key | real source |
|---|---|
| `BP` (basePrice) | `Goods.BasePrice` (per-goods CMS column) — the simulator's single `BP` is just an example value |
| `simBandLow` / `simBandHigh` | `Goods.LowerLimitPricePercent` / `Goods.UpperLimitPricePercent` (per-goods CMS band) |

These are out of scope for a cvar edit — changing them is a CMS data change you make in Excel (tell me if
you want a CMS schema change).

### 4d. simulator-only constants (NOT shipped — only appear if you switch a §5 option)

`k_depthUnits`, `k_qRef`, `k_Q0`, `k_maxImpact`, `k_halfQty`, `k_baseLiq`, `k_awayMinDampBp`, `k_shapeExp`,
`k_shapeMax` are used **only by non-shipped options**. With the shipped `weight/notional/log/edge` they are
dead — I ignore them in Mode A. They become real cvar fields only as part of the Mode B switch that needs
them (§5).

### Files I edit for a Mode A value change (ALL — parity mandatory)

1. `go/lobbyd/config/default_cvar.yml` → `tradeImpact:` (and/or `tradePricePercent:` for shared)
2. `go/lobbyd/config/kr_live_cvar.yml` → same block(s)
3. `FS1/Assets/Scripts/Backend/Local/LocalTradeImpactCvar.cs` (and/or `LocalTradePricePercentCvar.cs`) → `const` mirror
4. (only if a field is ADDED/REMOVED, not for a value change) `go/cvar/cvar.go` → `FTradeImpactCvar`

I change only the keys whose values differ from the current cvar.

---

## 5. Mode B — option change (the part to get right)

If a selector differs from the shipped option, the live formula for **that stage** must be re-coded. Each
stage is one pure function in go `genv/trade_impact.go` with a C# twin in `TradeImpactCalculator.cs`; the
orchestration is `genv.TradeStore.ApplyImpact` ↔ `LocalBackendTradeEconomy.ApplyImpact`. The simulator's
JS in `trade_impact.html` (`coreMagOf` / `impactDevBpOf` / `shapeMag` / `dampMag`) is the authoritative
formula reference for each option.

### What I do for any Mode B switch
1. Replace the stage's pure function in **both** `genv/trade_impact.go` and `TradeImpactCalculator.cs`
   (byte-identical for the integer parts; ln/pow stay tolerance-parity per §7).
2. Update the call in `ApplyImpact` (go) **and** `LocalBackendTradeEconomy.ApplyImpact` (C#) if the
   function's inputs change.
3. Add the new option's constants as cvar fields: `go/cvar/cvar.go` `FTradeImpactCvar` + both yml +
   `LocalTradeImpactCvar.cs`. Remove constants the old option used and the new one doesn't.
4. Update the impact tests (`genv/trade_impact_test.go`, `TradeImpactCalculator` tests in
   `RunLocalTradeTests.cs`) for the new formula.

### Per-selector switch map — function to replace + constants it needs

**`dev` (replace `impactDevBp`)** — `raw = devBp*ccuFactor/S`, `devBp = S + stability*devSpreadBp/1000`:
| option | formula | constants |
|---|---|---|
| `weight` (shipped) | `S + (raw-S)*devImpactWeightBp/S` | `devSpreadBp`, `devImpactWeightBp` |
| `full` | `raw` | `devSpreadBp` |
| `sqrt` | `max(1, isqrt(raw*S))` | `devSpreadBp` (needs an integer sqrt helper, parity-checked) |

**`core` (replace `impactCoreMagNotional`)** — output is the pre-shape double magnitude:
| option | formula | constants |
|---|---|---|
| `notional` (shipped) | `count*basePrice*volBp / (coinDepth*impactDevBp)` | `volBp`, `coinDepth`, `Goods.BasePrice` |
| `linear` | `count*volBp / (depthUnits*impactDevBp)` | `volBp`, `depthUnits` |
| `lot` | `lot=max(1, depthUnits*impactDevBp/volBp); count/lot` | `depthUnits`, `volBp` |
| `premium` | `qs=count*(count+Q0)/(qRef+Q0); qs*volBp/(depthUnits*impactDevBp)` | `volBp`, `depthUnits`, `qRef`, `Q0` |
| `saturate` | `eff=halfQty*impactDevBp/S; (maxImpact*count/(count+eff))*volBp/S` | `volBp`, `halfQty`, `maxImpact` |
| `amm` | `V=baseLiq*impactDevBp/S; qEff=count*volBp/S; buy newP=p*V/(V-qEff), sell newP=p*V/(V+qEff); |newP-p|` | `baseLiq`, `volBp` (reads current `p`) |

**`shape` (replace `impactShapeLog`)** — input `m` = core magnitude, `sc = max(1e-6, shapeScale)`:
| option | formula | constants |
|---|---|---|
| `log` (shipped) | `sc*ln(1 + m/sc)` | `shapeScale` |
| `linear` | `m` | (none) |
| `power` | `sc*pow(m/sc, shapeExp/1000)` | `shapeScale`, `shapeExp` (pow — transcendental, §7) |
| `sat` | `shapeMax*m/(m+shapeMax)` | `shapeMax` |

**`edge` (replace `impactDampEdge`)** — `room = side>0 ? upper-p : p-lower`; output clamped to `min(mag, room)`:
| option | formula (before the final `min(mag,room)`) | constants |
|---|---|---|
| `edge` (shipped) | `room<edgeStartPercent ? shaped*room/edgeStartPercent : shaped` | `edgeStartPercent` |
| `none` | `shaped` | (none) |
| `away` | `away=side>0?max(0,p-100):max(0,100-p); halfBand=side>0?upper-100:100-lower; dampBp=awayMinDampBp+(S-awayMinDampBp)*(halfBand-away)/halfBand; shaped*dampBp/S` | `awayMinDampBp` |

When you switch, paste the saved config — its constant block carries the new option's values, which I move
into the cvar per the table.

---

## 6. Apply procedure & verification gates (I run all of these)

1. Edit the files for the chosen mode. **Parity is mandatory** — go and C# in the same pass.
2. go (from `go/`):
   ```
   go build ./... && go vet ./...
   go test ./lobbyd/genv/ ./common/wredis/ ./realmd/schedule/ ./cvar/ -count=1
   go test ./lobbyd/ -run TestTrade -count=1
   go run fs1/cmd/serverparity        # must print OK
   ```
3. Unity:
   ```
   unity-cli editor refresh --compile --ignore-version-mismatch                 # 0 errors
   unity-cli menu "FS1/Test/Run Local Trade Tests" --ignore-version-mismatch    # poll for "N passed, 0 failed"
   ```
4. Integration (infra up — Docker redis@6379 + fs1_game MySQL@3306):
   ```
   go test -tags integration -count=1 -run TestJ1_TradePricePercentMeanReversion_RealmdToBuySell ./integration/
   ```
   (j1 also asserts a buy raises / a sell lowers the 시세 in real Redis — the impact e2e guard.)
5. cvar is hot-reloaded on the go side (no lobbyd restart for a value change); `LocalTradeImpactCvar` is a
   compile-time const, so a localbackend change ships with the build.

---

## 7. Parity rules — read before any code edit

- **Integer bp stages** (`ComputeStability`, `ComputeCcuFactor`, `impactDevBp`) use truncate-toward-zero
  integer division — **bit-identical go↔C#**. Keep them integer; do not float-ify.
- **Double stages** (`coreMag`, `shape`, `damp`) are float64/double. `ln`/`pow` are transcendental and
  **NOT bit-identical** across runtimes — this is fine: impact is applied on the AUTHORITY only (go applies
  its own, localbackend its own; independent worlds, the client never recomputes the delta — it receives
  the rounded percent). Only the formula **SHAPE** is parity-relevant; a parity test on a transcendental
  stage must be tolerance-based, never value-exact.
- `serverparity` must stay green: the impact apply rides the route anchors
  (`route/trade/{buy,sell}.go` ↔ `LocalTradeBackend.cs`). `TradeImpactCalculator.cs` ↔
  `genv/trade_impact.go` is prose-mirrored (ungated calculator convention), not a serverparity anchor.

---

## 8. Frozen contracts — never change these for a tuning/option edit

These are architecture, NOT simulator options — they are not in `trade_impact.html` and must not change:

- **Apply point**: post-commit, best-effort, in `route/trade/{buy,sell}.go` + `LocalTradeBackend.BuyAsync/
  SellAsync` (NOT inside the gold/cargo transaction). A 시세-write failure never rolls back a committed trade.
- **Atomicity**: the 시세 read→add→clamp→write is ONE atomic step — Lua `HAccumulateClampFloat`
  (`common/wredis/hash.go`) on go; in-process under `mutationLock` on localbackend. The delta is computed
  outside and applied additively, so impact composes with the mean-reversion cron's atomic delta batch
  (`HAccumulateClampFloatBatch`) without lost updates. Do not move the formula into Lua.
- **Storage**: the 시세 is a DOUBLE (unrounded) in the SAME hash the mean reversion uses
  (`tradePricePercents:{serverId}:{portNo}`, field=goodsNo); the wire rounds to int (`GetPercent`). Redis on
  go; the SQLite `redis(key,value)` table on localbackend (INTENTIONAL DIVERGENCE).
- **side**: buy +1, sell −1. **ccu source**: go `server.GetCcu`; localbackend `CcuBase` (single-player).

---

## Related files

- Shipped formula: `go/lobbyd/genv/trade_impact.go` ↔ `FS1/Assets/Scripts/Backend/TradeImpactCalculator.cs`
  (+ `ComputeStability`/`ComputeCcuFactor` shared in `trade_impact.go`).
- Apply: `go/lobbyd/route/trade/{buy,sell}.go` + `genv.TradeStore.ApplyImpact` ↔
  `FS1/.../Local/LocalTradeBackend.cs` + `LocalBackendTradeEconomy.ApplyImpact`.
- Atomic writer: `go/common/wredis/hash.go` (`HAccumulateClampFloat` / `HAccumulateClampFloatBatch`).
- cvar: `go/cvar/cvar.go` (`FTradeImpactCvar`), `go/lobbyd/config/{default,kr_live}_cvar.yml`,
  `FS1/Assets/Scripts/Backend/Local/LocalTradeImpactCvar.cs`. Shared stability/ccu: `FTradePricePercentCvar`
  / `LocalTradePricePercentCvar` (see the mean-reversion guide).
