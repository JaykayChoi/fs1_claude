# Trade 시세 mean reversion — tuning apply guide

How to take a config from the simulator and apply it to the actual game **trial-error-free**. Tune in
the simulator, copy its snapshot, paste it to me, and I edit the exact files in §3 / §4 and run the §5
gates.

Simulator (beside this file): **`trade_price_percent_mean_reversion.html`** — open in a browser.
Step-by-step formula explainer + sliders + a tuning-const panel + a **설정 복사/붙여넣기 (export/import)
snapshot** (the "전체 설정 복사" button at the bottom).

---

## 1. The simulator's default IS the shipped formula

The simulator lets you pick an option at each step. Its **default selection is the shipped design**:

| Step | Default (shipped) | Other options (exploration only — NOT shipped) |
|---|---|---|
| 안정도 (stability) | **선형+시너지 (`syn`)** | 선형 가중합 (`lin`), TradePower=상한 (`ceil`) |
| 동접 (ccuFactor) | **기울기+클램프 (`B`)** | 단순 비례 (`A`), 구간 (`C`), 로그 (`D`) |
| 회귀 (mean reversion) | **확률 편향 (`prob`)** | drift (proportional), 사후 감쇠 (`decay`), AR(1)/OU (`ar1`) |

The shipped go (`go/realmd/schedule/price_percent_mean_reversion.go`) and C#
(`FS1/Assets/Scripts/Backend/TradePricePercentMeanReversion.cs`) implement **exactly the `syn` + `B` +
`prob` design** — byte-identical, integer math. So a snapshot whose 선택 line is `syn / B / prob` is a
pure **tuning** change (§3); any other selection is a **method** change (§4).

---

## 2. Workflow — what you do, what I do

1. You tune in the simulator → click **전체 설정 복사** → paste me the snapshot text.
2. I read the snapshot's `선택:` line:
   - **`안정도=…(syn) / 동접=…(B) / 회귀=…(prob)`** → **Mode A (tuning only)**: I write the constant values
     into the cvar (no formula change).
   - **any other selection** → **Mode B (method change)**: I re-implement the formula in go + C# to match,
     then apply the constants.
3. I run the §5 gates and report (incl. the realmd-restart note if `recomputeCron` changed).

The snapshot's `예시입력:` (C/T/CCU/percent) and `[현재 계산 결과]` blocks are just readouts — I ignore
them when applying.

---

## 3. Mode A — snapshot constants → shipped cvar (the chosen `syn`/`B`/`prob` design)

For the shipped design the snapshot's `[고른 안에 쓰이는 상수]` block looks like this (defaults shown):

```
commerceWeight=60
tradePowerWeight=40
synLinWeight=70
synSynWeight=30
ccuBase=1000
ccuSlopeBp=10000
ccuMinFactorBp=5000
ccuMaxFactorBp=20000
probBase=55
probDistDiv=2
probPortBonus=30
probPCap=92
probStepAsym=4000
S(TimeRatio)=5
band=[50, 150]
```

Mapping — every constant maps 1:1 to a shipped cvar field by the same name, except the three noted:

| Snapshot key | cvar yaml key | C# const | Note |
|---|---|---|---|
| `commerceWeight` | `commerceWeight` | `CommerceWeight` | |
| `tradePowerWeight` | `tradePowerWeight` | `TradePowerWeight` | |
| `synLinWeight` | `synLinWeight` | `SynLinWeight` | |
| `synSynWeight` | `synSynWeight` | `SynSynWeight` | |
| `ccuBase` | `ccuBase` | `CcuBase` | must be ≥1 |
| `ccuSlopeBp` | `ccuSlopeBp` | `CcuSlopeBp` | |
| `ccuMinFactorBp` | `ccuMinFactorBp` | `CcuMinFactorBp` | |
| `ccuMaxFactorBp` | `ccuMaxFactorBp` | `CcuMaxFactorBp` | |
| `probBase` | `probBase` | `ProbBase` | |
| `probDistDiv` | `probDistDiv` | `ProbDistDiv` | ≥1 |
| `probPortBonus` | `probPortBonus` | `ProbPortBonus` | |
| `probPCap` | `probPCap` | `ProbPCap` | |
| `probStepAsym` | `probStepAsym` | `ProbStepAsym` | |
| `S(TimeRatio)` | `timeRatio` | `TimeRatio` | name differs |
| `band=[lo, hi]` | — | — | per-goods CMS `Goods.LowerLimitPricePercent` / `UpperLimitPricePercent`, NOT a cvar (user Excel) — out of scope unless you ask for a CMS change |
| *(not in snapshot)* | `probAsymCapBp` | `ProbAsymCapBp` | the simulator fixes the away-step asym cap at **9000**; it IS a shipped cvar (default 9000). Tell me explicitly if you want it changed. |
| *(not in snapshot)* | `recomputeCron` | `RecomputeCron` | realmd cron cadence (`"0 * * * *"`); not in the simulator. Changing it needs a realmd **restart**. |

Files I edit for a value change (ALL of these — parity is mandatory):
1. `go/lobbyd/config/default_cvar.yml` → `tradePricePercent:` block
2. `go/lobbyd/config/kr_live_cvar.yml` → `tradePricePercent:` block
3. `FS1/Assets/Scripts/Backend/Local/LocalTradePricePercentCvar.cs` → the `const` mirror
4. (only if a field is ADDED/REMOVED, not for a value change) `go/cvar/cvar.go` → `FTradePricePercentCvar`

I change only the keys whose values differ from the current cvar; everything else is left as-is.

---

## 4. Mode B — method/selection change

If the snapshot's `선택:` line is anything other than `syn / B / prob`, the live formula must be
re-coded (the shipped code implements only `syn` + `B` + `prob`). Paste me the full snapshot — it carries
the chosen design + its constants — and I will:

1. Rewrite `AdvanceTick` (+ the relevant `Compute*`) in **both** `price_percent_mean_reversion.go` and
   `TradePricePercentMeanReversion.cs`, byte-identically (integer truncation parity preserved).
2. Add/remove the cvar fields in `go/cvar/cvar.go` + both yml + `LocalTradePricePercentCvar.cs` to match
   the new design's constant set.
3. Update the parity unit tests (`price_percent_mean_reversion_test.go`) and the localbackend twin
   (`LocalTradePricePercentCatchup`).

The simulator's `simulate()` + the STEP formula boxes are the authoritative reference for each option:
- 안정도: `lin` / `syn` / `ceil`  · 동접: `A` 단순비례 / `B` 기울기+클램프 / `C` 구간 / `D` 로그
- 회귀: `drift` (proportional revert) / `decay` (사후 감쇠) / `ar1` (AR(1)/OU) / `prob` (확률 편향)

Note: the `drift`/`decay`/`ar1` designs use `minRevertBp` / `maxRevertBp` / `maxRevertHardBp` /
`minNoiseScaleBp` / `maxNoiseScaleBp` — those exist only in the simulator and are **not** shipped cvars
today; a Mode B switch to one of those designs would add them.

---

## 5. Apply procedure & verification gates (I run all of these)

1. Edit the files for the chosen mode. **Parity is mandatory** — go and C# change in the same pass.
2. go (from `go/`):
   ```
   go build ./... && go vet ./... && go test ./realmd/schedule/ ./lobbyd/genv/ ./cvar/ -count=1
   go run fs1/cmd/serverparity        # must print OK
   ```
3. Unity:
   ```
   unity-cli editor refresh --compile --ignore-version-mismatch     # 0 errors
   unity-cli menu "FS1/Test/Run Local Trade Tests" --ignore-version-mismatch   # poll for "N passed, 0 failed"
   ```
4. Integration (infra up — Docker redis@6379 + fs1_game MySQL@3306):
   ```
   go test -tags integration -count=1 -run TestJ1_TradePricePercentMeanReversion_RealmdToBuySell ./integration/
   ```
5. If `recomputeCron` changed: realmd must be restarted (it is read once at job registration; all other
   fields hot-reload on the go side).

---

## 6. Frozen contracts — never change these for a tuning/formula edit

- Redis key strings `tradePricePercents:{serverId}:{portNo}`, `tradeTaxPermille:{serverId}`,
  `tradeCommerce:{serverId}:{portNo}` and the SQLite `redis(key,value)` table.
- The SQLite migration id `20260626120000-trade_sise_redis_table` (frozen — the one place romanized
  `sise` legitimately survives).
- The integer-truncation parity contract between go and C# (both truncate toward zero).
- `buyPrice` / `sellPrice` naming and the per-port axis.

---

## Related files

- Shipped formula: `go/realmd/schedule/price_percent_mean_reversion.go` ↔
  `FS1/Assets/Scripts/Backend/TradePricePercentMeanReversion.cs`.
- cvar: `go/cvar/cvar.go` (`FTradePricePercentCvar`), `go/lobbyd/config/{default,kr_live}_cvar.yml`,
  `FS1/Assets/Scripts/Backend/Local/LocalTradePricePercentCvar.cs`.
