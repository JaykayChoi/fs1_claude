# UWO GoverInvest (공관 투자) — Full Reference Map

Reference for porting UWO's town-investment / governor / nation-occupancy system into FS1.
Everything below is reverse-engineered from `reference/old_uwo` (Node.js/TypeScript server +
Lua Redis scripts + CMS json). Use it when building the **nation-occupancy** side later; the
per-user-score side (axis A) is the part FS1 is porting first.

All state is in **Redis**. The MySQL invest txn (`src/mysqllib/txn/tuInvest.ts`) persists only
the currency/item/reputation/fame/`isInvested` side effects — scores, accum, nation share,
developments, mayors and taxes are **Redis-only**.

## 1. Where the code lives

| Concern | File(s) |
|---|---|
| Invest request handler | `server/node/src/lobbyd/packetHandler/town/goverInvest.ts` (`Cph_Town_GoverInvest.exec`) |
| Invest Redis mutation | `server/node/redis_script/town/goverInvest.lua` |
| Per-action min/max, weekly session, timeScore | `goverInvest.ts:222` (session), `:421` (`formula.GetInvestableMinMaxPoint`), `:509-546` (score) |
| Settlement scheduler (orchestrator) | `server/node/src/realmd/schedule/townInvestment.ts` — `start()`, `_closeSessionIfNeeded`, `_applyInvestToNationSharePoint`, `_closeInvestmentSession`, `_reward`, `_calcMayorReward`, `_calcRegionReward`, `_calcTownReward`, `_buildDefault` |
| Nation-share daily job | `redis_script/town/applyTownInvestToNationSharePoint.lua` |
| Weekly session close (occupiable) | `redis_script/town/closeInvestmentSession.lua` |
| Weekly session close (UNOCCUPIABLE) | `redis_script/town/closeInvestmentSessionForUnoccupiedTown.lua` |
| Mayor trade-tax set | `packetHandler/town/goverChangeMayorTax.ts` + `redis_script/town/setMayorTax.lua` |
| Mayor shipyard-tax set | `packetHandler/town/goverChangeMayorShipyardTax.ts` + `redis_script/town/setMayorShipyardTax.lua` |
| Read/sync | `packetHandler/town/goverGetSyncData.ts`, `goverGetLastWeekRank.ts`; `redis_script/town/loadInvestmentScoreRank.lua`, `loadInvestmentMyAccumPoint.lua`, `loadTownDevLvAndSharePoints.lua`, `loadAllTownMayors.lua`, `amIMayorAnyTown.lua`; `packetHandler/town/queryMyMayorTowns.ts` |
| Town own-type helpers | `src/cms/townDesc.ts` (`IsUnInvestableTownByForeigner`), `src/cms/ex.ts:309` (`TOWN_OWN_TYPE`, `getSelectableNations`, `DEVELOPMENT_TYPE`) |
| DB txn (currency/item/rep) | `src/mysqllib/txn/tuInvest.ts` |
| CMS | `cms/server/Const.json`, `cms/common/define.json5`, `cms/server/Town.json`, `cms/server/TownDevelopExp.json` |
| Client UI (Lua) | `client/lua/script/Town/Widget/GoverHUD/LUGoverInvestWidget.lua` |

## 2. Three independent value axes

One invest call (`goverInvest.lua`) updates all three:

- **(A) Per-user weekly SCORE** → elects the town **mayor (governor / 총독)**, a person.
- **(B) Per-NATION SHARE POINT (점유율)** → which **nation owns** the town; native NPC nation auto-defends.
- **(C) DEVELOPMENT** (industry/commerce/armory exp+level) → the trade economy (prices/production).

Mayor (A) and owning-nation (B) are separate winners. FS1 today has only a narrowed (C) (commerce only).

## 3. Redis data model

| Key | Type | Meaning |
|---|---|---|
| `townUserWeeklyInvestmentScore:{town}:{session}` | ZSET member=userId | (A) ranking + mayor election. score is PACKED (see §4) |
| `townUserWeeklyInvestment:{town}:{session}` | ZSET member=userId | raw weekly invested points (loyalty lookup at carryover) |
| `townUserInvestmentAccumPoints:{town}` | ZSET member=userId | monotonic cumulative invest, capped `hardCap`; feeds per-action min/max |
| `townMayor:{session}` | HASH field=town | elected mayor userId for that session |
| `townInvestmentStates:{town}` | HASH | `lastClosedSessionId` |
| `townMayorTax:{town}` | HASH field=nationCmsId | (A/B) per-nation trade tax rate set by mayor |
| `townLastMayorTaxUpdateTimeUtc:{town}` | HASH field=nationCmsId | tax-change cooldown stamp; DELeted at settlement / native reclaim |
| `townNationSharePoints:{town}` | ZSET member=nationCmsId | (B) 점유율; rank-1 nation owns the town |
| `townNationalInvestments:{town}` | HASH field=nationCmsId | (B) this cycle's national invest totals (temporary; consumed daily) |
| `townPreNationalInvestments:{town}` | HASH | previous cycle's national invests (glog) |
| `townDevelopments:{town}` | HASH | (C) `industry`/`commerce`/`armory` exp + `<type>Level` |
| `townLastRemoteInvestmentWeeklySessionId` | HASH field=town | remote-invest gating |

## 4. Axis A — per-user weekly score → mayor

### Invest → score (`goverInvest.ts:509-546` + `goverInvest.lua:39-51`)
```
timeScore  = SECONDS_PER_WEEK − floor(GetElapssedMillisecFromThisWeek(pivotDay)/1000)   // earlier in week = larger
scoreToAdd = floor(pointToInvestWithItem / Const.InvestCompanyPointPer)                  // (+ optional passive %)
# in goverInvest.lua:
score = floor(oldStored / mult) + scoreToAdd
score = min(score, Define.MaxInvestmentScore)     // weekly score cap
score = score * mult + timeScore                  // PACK: score in high digits, timeScore in low digits
ZADD townUserWeeklyInvestmentScore:{town}:{session} score userId
```
- `mult = Define.InvestmentSocreMultiplier` (10^6) reserves the low 6 digits for `timeScore`
  (max = SECONDS_PER_WEEK = 604800 < 10^6). So ranking is by capped score first, then by
  who reached it earlier (tie-break). Displayed score = `floor(stored / mult)`; rank = `ZREVRANK`.
- Same call also `ZINCRBY`s the accum (capped `Point.hardCap` — Ducat) and the raw weekly invest.

### Per-action min/max (`goverInvest.ts:421`, `formula.GetInvestableMinMaxPoint`)
Inputs `InvestVal1/2/3`, `InvestMaxVal`, `InvestMinLimit`, current accum → `[min, max]` on the
invested amount. The min grows step-wise with the user's accum at that town; max = min × factor.
(FS1 already ports this as `investBounds` in `go/lobbyd/route/town/invest.go`.)

### Weekly session id + settlement lockout (`goverInvest.ts:222-263`)
```
weeklySessionId = formula.GetFullWeeksUsingLocalTime(nowUtc, Define.InvestmentWeeklySessionPivotDay)  // weeks since epoch pivoted on the day
```
Investing is BLOCKED within ±`Define.WeeklyInvestmentCleaningSec` of the pivot boundary AND unless
`lastInvestClosedSessionId == weeklySessionId − 1` (prev session properly closed) → error
`IT_IS_WEEKLY_INVESTMENT_CLEANING_TIME`.

### Weekly settlement + carryover (`closeInvestmentSession.lua`, driven by `townInvestment.ts:_closeSessionIfNeeded`)
Runs when a new week boundary has passed (`lastClosedSessionId < lastWeekSessionId`):
1. **Elect mayor** = `ZREVRANGE`-top of the closing session's score ZSET → `HSET townMayor:{session+1}[town]`.
2. `DEL townLastMayorTaxUpdateTimeUtc:{town}` (tax cooldown reset).
3. **Carryover** each user's score into `session+1`: `decreaseRatio` chosen from
   `Const.InvestCompanyPointMinusPer[1..6]` by loyalty (how many of the recent weeks they invested —
   first hit scanning `townUserWeeklyInvestment` for sessionId, sessionId−1, …). `newScore =
   floor(oldScore × (100 − decreaseRatio)/100) × mult`. **Mayor gets +1** to hold rank 1.
4. `DEL` the `session−2` score key; `HSET lastClosedSessionId`.
- **No investor → empty ZSET → no mayor** elected (row simply absent).
- UNOCCUPIABLE towns use `closeInvestmentSessionForUnoccupiedTown.lua`: scores carried forward RAW
  (no decay, no mayor).

## 5. Axis B — nation share point (점유율) → town ownership

### Native (고유) nation
Each town CMS has `nationId` (native nation) + `sharePoint` (base occupancy). At first touch the
share ZSET is seeded `ZADD townNationSharePoints defaultSharePoint defaultNationId`
(`applyTownInvestToNationSharePoint.lua:41-43`).

### Daily job (`applyTownInvestToNationSharePoint.lua`, fires at `Define.TownNationSharePointApplyingHours`; natural decrease only at hour 0)
Runs the nation block only when `!IsUnInvestableTownByForeigner(ownType)` (i.e. FREE_TOWN):
1. **Natural decrease + native rise** (when `bNaturalDecreaseSp`):
   `decreaseRatio = DefaultInvestMinusSharePoint + min(rank1Share / InvestMinusPer, InvestMinusPerLimit)`.
   - a nation that is the **native nation but NOT rank 1** → `ZINCRBY +incV` (rises), capped
     `maxIncSp = ceil(base × InvestNpcIncreaseSharePointMaxPer/1000)`. **← "고유 국가 점유율은 항상 오른다".**
   - every other nation (and native while it IS rank 1) → `ZINCRBY −decV`, capped
     `maxDecSp = ceil(base × InvestMinusSharePointMaxPer/1000)`.
   - native floored at its `sharePoint`; other nations at ≤0 are `ZREM`'d.
   - if after this the rank-1 nation == native → `DEL townMayorTax:{town}` (tax resets) and mark `nativeTown`.
2. **Reflect invests**: for each nation in `townNationalInvestments`,
   `ZINCRBY townNationSharePoints ceil(value / InvestNationSharePointPer) nationCmsId`; then clear the temp key.
So occupancy is a tug-of-war: players push their nation up; the daily job decays everyone and
auto-restores the native NPC nation. Town ownership flips when a foreign nation overtakes the native.

Also decays development (C) each run: `value −= ceil(value × InvestDevelopExpMinusPer)`, floored 0, level recomputed.

## 6. Axis C — development (industry/commerce/armory)
`goverInvest.lua:65-115`: `addedDevelopment = floor(pointToInvestWithItem / division)`, where
`division = clamp(ceil(InvestDevelopExpPer/1000 × population), InvestDevelopMinExpPer, InvestDevelopMaxExpPer)`
(or `InvestDevelopDefalutExpPer` if population unknown). exp clamped to the town-size max level; level
recomputed from `TownDevelopExp.accumulateExp` cuts. FS1 ports this as the single commerce axis
(`genv.TownWorldStore.Invest` / `investDivision`).

## 7. Mayor trade tax (`goverChangeMayorTax.ts` + `setMayorTax.lua`)
Mayor sets tax **per nation** (`townMayorTax:{town}` field=nationCmsId). Three permille bands by relationship:
- town's own nation: `[OurNationMinTaxRate, OurNationMaxTaxRate]` = **[-50, 50]** (negative = subsidy)
- mayor's nation: `[MayorNationMinTaxRate, MayorNationMaxTaxRate]` = **[0, 100]**
- other/foreign nation: `[AnotherNationMinTaxRate, AnotherNationMaxTaxRate]` = **[50, 150]**
- **Cooldown**: `HasContentsResetTimePassed(now, lastUpdate, ContentsResetHour.MayorTax.hour)` — one
  change per daily reset boundary. Only the current mayor may set. Remote change allowed if mayor.
- Shipyard tax is a parallel system (`goverChangeMayorShipyardTax.ts` / `setMayorShipyardTax.lua`).

## 8. Settlement rewards (all via direct mail; currency = Ducat)

`townInvestment.ts` `_reward` fans out to:
- **`_calcMayorReward` (mayor salary)**:
  `ducat = floor(collectedTax × TaxConversionRate/1000)`  (tax-revenue cut)
  `+ floor((floor(rawScore/mult)×InvestCompanyPointPer) × PersonalInvestConversionRate/1000)` (personal reward)
  capped by `× PersonalInvestMaxConversionRate/1000`, floored at `MayorMinSalary`.
- **investor dividends** (`townInvestment.ts:737-808`): ranks 1..`InvestDividendRankingLimit`-1
  (mayor = rank 0 excluded). `totalRankerTax = floor(collectedTax × InvestDividendTaxRate/1000)`,
  split ∝ each ranker's score; each `clamp(share, InvestDividendMinSalary, scorePoints × InvestDividendMaxConversionRate/1000)`.
- **`_calcTownReward`**: fixed rank/percent-tier reward mails (`getSortedInvestmentRanking`).
- **`_calcRegionReward`**: per-region top investor(s) get `Region.occupyReward` / `nonPKOccupyReward` (co-1st all rewarded).

## 9. Read / sync
`goverGetSyncData.ts` returns per current town: `invests` (all users' accum), `nationInvests`,
`developments`, `nationSharePoints`, `myInvestmentAccumPoint`, `myInvestmentScore`, `myInvestmentRank`
(+ mayor-only `lastRemoteInvestmentWeeklySessionId`, `lastMayorTaxUpdateTimeUtc`).
`loadInvestmentScoreRank.lua` → (myScore, myRank) for one (town, session, user).
`goverGetLastWeekRank.ts` → previous week rank. `loadAllTownMayors.lua` / `amIMayorAnyTown.lua` /
`queryMyMayorTowns.ts` → mayor lookups.

## 10. TOWN_OWN_TYPE (`cms/ex.ts:309`)
`FREE_TOWN=0` (foreign-investable; the nation tug-of-war runs here), `CAPITAL_TOWN=1`,
`NATIONAL_TOWN=2` (both `IsUnInvestableTownByForeigner==true` → no foreign nation flip),
`UNOCCUPIABLE=3` (excluded from the invest/governor set entirely; only carries scores forward).

## 11. CMS constants (real UWO values)

### `Const.json`
| Key | Value | Use |
|---|---|---|
| InvestVal1 / InvestVal2 / InvestVal3 | 50000 / 1000 / 100000 | per-action min/max curve |
| InvestMaxVal / InvestMinLimit | 20 / 5000000 | max = min×factor; min ceiling |
| InvestCompanyPointPer | 50000 | invest→score divisor; also score→ducat in rewards |
| InvestCompanyPointMinusPer1..6 | 5, … | weekly carryover decay % by loyalty tier |
| InvestDevelopExpPer / Defalut / Min / Max | 200 / 2000 / 400 / 20000 | development exp divisor (pop-scaled) |
| InvestNationSharePointPer | 2000 | national invest → share point divisor |
| DefaultInvestMinusSharePoint / InvestMinusPer / InvestMinusPerLimit | 0.005 / 2000000 / 0.02 | daily share decreaseRatio |
| InvestMinusSharePointMaxPer / InvestNpcIncreaseSharePointMaxPer | 600 / 300 | per-cycle dec/inc caps (permille of base) |
| OurNation/MayorNation/AnotherNation Min/MaxTaxRate | -50/50, 0/100, 50/150 | tax bands (permille) |
| TaxConversionRate / PersonalInvestConversionRate / PersonalInvestMaxConversionRate | 170 / 50 / 3000 | mayor salary |
| MayorMinSalary | 2000000 | mayor salary floor |
| InvestDividendRankingLimit / InvestDividendTaxRate / InvestDividendMinSalary / InvestDividendMaxConversionRate | 50 / 130 / 100000 / 3000 | investor dividends |

### `define.json5`
| Key | Value | Use |
|---|---|---|
| InvestmentSocreMultiplier | 1000000 | score packing multiplier (low 6 digits = timeScore) |
| MaxInvestmentScore | 9000000000 | weekly score cap (int64) |
| InvestmentWeeklySessionPivotDay | 1 (Mon; 0=Sun) | weekly session boundary |
| WeeklyInvestmentCleaningSec | 60 | invest lockout window around the boundary |
| TownNationSharePointApplyingHours | [0, 8, 16] | nation-share/decay fire hours (0 required for weekly close) |
| TownNationSharePointApplyingEveryXMin | 60 | sub-hour cadence |
| BlockingRemoteInvestDay | 0 (Sun) | no remote invest that day |

## 12. FS1 mapping notes
- FS1 = single shared MySQL (server scoping is a `server_id` column) + Redis; **no nation system**;
  `cms.FPortRow` has no `nationId`/`ownType`/`sharePoint`. So axis B has no home yet — a port would
  either introduce a "nation" concept or reinterpret nation→(user + NPC native owner) per port.
- FS1 already has: invest gold-charge + investValue + accum + per-action bounds
  (`go/lobbyd/route/town/invest.go`, `investBounds`), the commerce axis (C) via
  `genv.TownWorldStore` (`townCommerce`), a realmd cron pattern with catch-up + Redis lease
  (`go/realmd/schedule/port_level_exp_decay_job.go`), a single per-port tax key `tradeTaxPermille`
  (defined, unused), and the mail system.
- Axis A port (FS1 first pass): plan lives in `.omc/specs/deep-interview-goverinvest.md`.
