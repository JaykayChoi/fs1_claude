# Go Server Refactoring — Review Findings & Remediation Plan

Single consolidated output of a full review of the `go/` backend (gatewayd, lobbyd, realmd,
pushd, shared infrastructure), performed in three passes: an architecture review, a
per-server code review, and an **adversarial re-verification of every Critical/High finding
against the source**. Read-only — no fixes are applied yet. Existing `.md` documentation was
deliberately ignored as authority during the review; the code was judged on its merits.

Finding IDs (`ARCH-x`, `GW-x`, `RM-x`, `PD-x`, `LC-x`, `LR-x`, `LD-x`, `CM-x`) are internal
labels from the review passes, kept for traceability inside this document only — every task
below restates its problem inline, so no other document is needed.

## How to execute (read this first)

- Each task lists the files, the exact change, the tests to add, and acceptance criteria.
- Work in phases. **P0 tasks are independent small diffs** — any order, one commit each or
  batched. P1/P2 tasks may depend on each other; dependencies are noted.
- Line numbers are anchors from the review pass, not exact positions — locate by symbol name.
- Follow repo conventions when writing fixes (`.claude/rules/GO_RULE.md` auto-attaches:
  naming `F`/`E`/`I` prefixes, `this` receiver, zapper logging with CamelCase keys,
  lowercase error strings, RDB table lock order). Where this plan deliberately changes a
  documented rule (e.g. new serr Handle type), the plan wins.
- Build: `go build ./...` from `go/`. Unit tests: `go test ./...` (wdb/session tests need
  the local dev MySQL+Redis). Integration suite (`go/integration`) requires local
  MySQL+Redis and runs serially.
- Do not commit/push unless the user asks. Generated files (`serr/error_gen.go`,
  `cms/*_gen.go`, `proto/*_gen.go`) must be changed via codegen (`go/codegen`), never
  edited directly.

## As-built architecture (context for a fresh session)

```
                        ┌──────────────────────────────────────────────┐
                        │                 Redis (1)                     │
                        │  live:lobbyd:{id} live:pushd:{id}             │
                        │  live:pushd-notify:{id}                       │
                        │  pubsub: lobbyd:kick:{id}, system:server:{s}, │
                        │          chat:global:server:{s}               │
                        └───▲────────▲───────────▲──────────────▲──────┘
             ListLive/P2C   │        │ Register/ │  Publish/Sub │
                            │        │ heartbeat │              │
  client ──/endpoint/status─┤        │           │              │
           ┌────────────┐   │   ┌────┴─────┐ ┌───┴────┐    ┌────┴────┐
           │ gatewayd   │───┘   │ lobbyd   │ │ lobbyd │... │ pushd   │...
           │ + GM svc   │       │ X-Secret │ │        │    │ hub     │
           └─────┬──────┘       │ -Session │ └───┬────┘    └────┬────┘
                 │ S3 (version/ └────┬─────┘     │  l2p RPC      │
                 ▼  maintenance)     ▼           │ (/register,   │
             AWS S3            ┌──────────────┐  │  /personalMsg)│
                               │  MySQL (1)   │◄─┘ ◄─────────────┘
                               │ users.last_lobbyd_id / last_pushd_id
                               └──────▲────────┘
                                      │ imports lobbyd/wdb
                               ┌──────┴────────┐
                               │ realmd        │ cron scheduler (0 jobs),
                               │ (gin admin)   │ /healthz /readyz /admin/allKick(501)
                               └───────────────┘
```

- **gatewayd**: client bootstrap. `/endpoint/status` applies a version gate + a fleet-wide
  maintenance gate (both from S3 JSON snapshots refreshed only at boot and per GM-tool call),
  then picks a lobbyd/pushd URL via P2C over the Redis registry, falling back to static
  config URLs. A second unauthenticated GM HTTP service triggers S3 refreshes. Two
  `websvc` (gin) services.
- **lobbyd**: the game server. JSON-over-HTTP packets; authenticated routes under `/secure`
  resolve an in-memory session via the `X-Secret-Session` header; a **per-session mutex is
  held for the entire handler** (the unit of consistency). Handler flow: validate → build
  diff vs in-memory Store (`genv.FStore`, the user's full cached state) → save to MySQL
  (`wdb`, via `dbe` batches that are real transactions) → mirror into the Store → respond.
  Registers in the Redis registry (heartbeat 10s, key TTL 30s, `BindToAdvertise`); on N
  consecutive heartbeat failures it self-SIGINTs. Duplicate login: MySQL CAS on
  `users.last_lobbyd_id` claims ownership, then a kick is published to
  `lobbyd:kick:{prevNodeId}` with an in-memory ack waiter (3s timeout; login proceeds
  regardless). Only the login CAS reads `last_lobbyd_id`. Domains: auth (only dev login +
  logout wired; guest/apple/google/email are stubs), items, facilities, fleets
  (server-authoritative movement over an ocean tilemap + A*), crews, mail, main-quest
  tracks; `subsys/` wraps IAP stores (apple/google/onestore/galaxystore — **no callers
  yet**), admob, selfjwt (no callers), and the notifier (lobbyd→pushd RPC routed by
  `users.last_pushd_id` via the `pushd-notify` registry).
- **pushd**: chat/notification. Clients use **HTTP long-poll** (`/fetch`, 5s) — not
  websockets. Three gin services on separate ports: Chat (client), Noti (lobbyd internal
  RPC: `/register`, `/personalMsg`, `/systemMsg`, …), Pref (client key-value storage,
  10KB cap, S3 or local backing). The hub holds sessions + channels; Redis pub/sub
  dispatcher fans in `system:server:{id}` / `chat:global:server:{id}` / guild channels;
  per-user delivery resolves the session from the in-memory set. Text filter =
  aho-corasick over a banned-word list. Registers twice in the registry (`pushd`,
  `pushd-notify`).
- **realmd**: ops daemon — a cron scheduler + server-list provider (polls the `servers`
  table via `fs1/lobbyd/wdb`) with **zero registered jobs**, plus an admin HTTP service
  (`/healthz`, `/readyz` deep-ping, `/admin/allKick` = 501 stub). Single-instance by
  design, nothing enforces it.
- **Storage**: one MySQL (DSN `loc=Local`, Asia/Seoul, all `_dt` columns server-local; the
  documented table lock order governs multi-table txs), one Redis (registry + pub/sub).
  IDs: `aid` random account ids; `sqflake` (41-bit ms timestamp / 8-bit node / 14-bit seq,
  epoch 2024-04-17) for instance PKs — node id comes from static config.
- **Trust boundaries**: client↔lobbyd via session header; gatewayd public endpoint
  unauthenticated by design; **GM svc, realmd `/admin`, pushd Noti RPC have no auth at all**
  (fixed by T-31); lobbyd↔pushd RPC is plain HTTP; TLS is assumed to terminate at an edge
  LB and is not enforced anywhere in code.
- **Integration harness** (`go/integration`): multi-process E2E (spawns real daemons against
  local MySQL+Redis; distinct `LD_SQFLAKE_NODEID` per instance) — the de-facto spec for the
  distributed behaviors; some of its tests are vacuous/skipped (fixed by T-48/T-51).

## Re-verification triage (deltas vs the raw review pass)

These verdicts were re-derived from source during the adversarial pass; all other findings
were confirmed as originally assessed. **Trust this table over intuition** — several
"obvious" claims turned out wrong.

| Finding | Initial verdict | Final verdict | Basis |
|---|---|---|---|
| ARCH-4 (Redis stall hangs everything) | Critical | **Medium — premise refuted** | go-redis v9.6.1 applies socket-level defaults (Dial 5s / Read 3s / Write 3s / Pool 4s, MaxRetries 3) even with `context.Background()`; a blackhole stall errors in ~3–13s and the last-known-good cache then fires. Residual work: make timeouts explicit, `ContextTimeoutEnabled=true`, un-skip F-tests (T-48). The F-test "blocks indefinitely" comments were speculative and never run against this client version. |
| ARCH-1 / RM-1 (eviction unwired = stale registry) | Critical | **Medium** | Readers (`scanLive`/`IsLive`/`fetchNodeInfo`) already filter by `lastHeartbeat` age < `RegistryTTL` (30s); a SIGKILLed node vanishes from all read paths in ≤30s regardless of the unwired eviction job. Eviction = hygiene/observability (T-51). RM-2 (vacuous H1 test) remains a real defect. |
| ARCH-8 (self-SIGINT on Redis loss) | High; rec: degrade-in-place | **High; recommendation reversed** | Degrade-in-place is the *more dangerous* option: with Redis down the dup-login kick is dead, MySQL CAS still lets a user log into another node, and nothing re-checks ownership per request → dual-node writes to the same rows. Keep self-SIGINT; add per-node jitter + readiness flip + alert (T-52). |
| CM-1 (registry clock skew) | Critical | **High** | Needs sustained >20s inter-host skew (NTP'd DC makes this rare); a wrongly-evicted live node re-heartbeats within 10s (self-healing). Still worth fixing via a single Redis clock (T-49). |
| LC-2 (logout/expire/kick interleave) | Critical | **High** | `prepareRemove`'s `isPreparing` CAS prevents double-logout in all orderings; `lockedOnLogout`'s `IsAuthorized` guard makes accounting idempotent. Residual: opposite lock-acquisition order (latent deadlock if anyone holds the manager lock across `onLogout`) and race-determined logout reason. Fix = unification (T-44). |
| LC-6 / LC-12 (stale `last_lobbyd_id` after crash) | High / Medium | **Low — named impact refuted** | The only production reader of `users.last_lobbyd_id` is the login-path CAS (self-healing). The notifier routes by `last_pushd_id`; GM allKick is a 501 stub. A realmd reclaim job is optional future hardening, required only if a live reader of the column is ever added. |
| LD-5 (selfjwt no issuer/aud/alg pinning) | High | **Medium — gated** | `GenerateAccessToken*`/`ValidateAccessToken` have zero callers (email login stubbed). Must be fixed before email login ships (T-35), not launch-blocking before that. |
| PD-4 (concurrent /fetch loses messages) | High | **Low — refuted** | Buffer drain is mutex-guarded; overlapping fetches are self-inflicted client misbehavior with no data race and no loss for a conformant single-flight client. Optional single-flight guard only. |
| CM-19 (webreq no timeout/limit) | High | **Low — dead code** | `webreq.Req` has zero callers. Fix cheaply anyway (T-22) so the utility is safe-by-default. |
| RM-4 (no realmd leader election) | High | **Conditional** | Zero jobs today → zero blast radius. Becomes a hard blocker in the same PR that registers the first job (T-51 includes the leader lock). |
| LR-5 (infra errors → 400 + force logout) | Medium | **High** | Confirmed end-to-end (`CodeGeneral→HandleClose→400→ShouldClose→LockedLogout`); a DB blip mass-evicts sessions and 5xx is invisible to monitoring. Note: `serr/error_gen.go` is codegen output — fix via the codegen descriptor (T-47). |

---

## P0 — Hotfix batch (small, independent, no design decisions)

Each task is a small diff with a named test. Suggested as one PR ("review hotfix batch") or
individual commits. None of these change behavior contracts except where stated.

### T-01 Guest login guard fall-through (LC-1/LR-1) — S
- **File**: `go/lobbyd/route/auth/guest.go` `handleGuestLogin` (~lines 59–65).
- **Change**: add `return` after each of the two `rtutil.JsonSerrWithError(c,
  serr.CodeInvalidState, gErrGuestLoginHas{Apple,Google}Id)` calls so a linked account is
  actually rejected (today execution falls through to `getOrCreateUser` + `s.Login`,
  issuing an authenticated session and writing a second response body).
- **Note**: the route is currently not registered (`auth.Route` comments guest out) —
  latent, but MUST land before guest login is enabled.
- **Test**: `auth/guest_test.go::TestGuestLogin_RejectsLinkedAccount` — guest account row
  with non-empty `AppleId` (and a `GoogleId` variant) → response `CodeInvalidState`,
  `s.IsAuthorized()==false`, no session online, no `users` write.
- **Accept**: one error body, no session, no DB mutation on a linked-account guest login.

### T-02 gatewayd platform nil-deref + NA reject (GW-2) — S
- **File**: `go/gatewayd/selector/selector.go` `IsUpdateNeededVersion` (~73–77),
  `go/gatewayd/route/endpoint/status.go` `handleStatus`.
- **Change**: (1) guard the `needUpdate` read: only evaluate
  `version.LessThan(redirect.RecVersion)` inside `if ok { ... }`; unmapped platform →
  `needUpdate=false, forceUpdate=false`. (2) In `handleStatus`, explicitly reject
  `cms.ClientPlatformNA` with `serr.CodeInvalidParam` (the Redirect map is populated only
  for `NA+1..Max`, so `Platform:"NA"` panics today on the public endpoint).
- **Tests**: `selector_test.go` table case "unmapped/NA platform → no panic, sane default";
  handler test "Platform NA → 400, not 500".
- **Accept**: no input to `/endpoint/status` can panic the handler.

### T-03 witem Opt-unique wrong type check (LD-2) — S
- **File**: `go/lobbyd/world/witem/item.go` `OptUniqueItemToDiff` (~line 420).
- **Change**: the dedup loop checks `action.Type() != genv.ItemActionTypeLvUnique` then
  asserts `action.(*genv.FItemActionOptUnique)` — change the check to
  `!= genv.ItemActionTypeOptUnique`. (Today: panics when an Lv action precedes an Opt
  action for the same item No; dedup never fires otherwise.)
- **Test**: `witem/item_diff_test.go::TestOptUnique_DedupsSameIdNoPanic` — Opt-then-Opt on
  the same unique id → second routed to `BadUniqueItems`, no panic; Lv-then-Opt same-No →
  no panic.
- **Accept**: opt mutation diffs dedup correctly and never panic. Also resolves the LD-14
  wrong-error-code symptom for the Opt path.

### T-04 witem discarded `AddUniqueToSlice` (LD-3) — S
- **File**: `go/lobbyd/world/witem/item.go` `prepareItemActionIncSingle` (~line 549).
- **Change**: `diff.BadUniqueItems = container.AddUniqueToSlice(diff.BadUniqueItems,
  src.Row.No)` (the return value is currently discarded, so a unique item granted with
  `Opt==nil` silently passes validation while the action is dropped — an invisible
  partial reward). Keep the `return fItemActionInc{nil,false}`.
- **Test**: `witem/item_diff_test.go::TestIncUniqueWithoutOpt_Rejected` — grant unique with
  `Opt==nil` → `ValidateDiff` fails with the bad-unique error, `len(BadUniqueItems)==1`.
- **Accept**: a malformed unique grant fails the request instead of silently succeeding.

### T-05 `cheat/setBoolVar` missing dev gate (LR-2) — S
- **File**: `go/lobbyd/route/cheat/var.go` `handleSetBoolVar`.
- **Change**: call `validateCheatInProgress(c)` at the top (exactly like every sibling
  cheat handler) so a non-dev account on a cheat-enabled build cannot flip process-global
  flags (`BypassConsumeCash` etc.).
- **Test**: cheat test asserting a non-dev session gets rejected on `/cheat/setBoolVar`.
- **Accept**: all cheat endpoints uniformly require a dev account.

### T-06 websvc shutdown nil-deref (CM-11) — S
- **File**: `go/common/websvc/svc.go` `shutdown` (~195–205).
- **Change**: `return` after the nil-`srv` warn; guard `if this.listener != nil` before
  `this.listener.shutdown()`. (Today a service whose `goRun` never ran panics the shutdown
  loop in multi-service `RunUntilSignal`.)
- **Test**: `svc_test.go::TestShutdown_NilSrv_NoPanic` (zero-value `FWebSvc`).
- **Accept**: shutting down a never-started service logs and returns.

### T-07 csvdec uint empty-cell panic (CM-25) — S
- **File**: `go/cms/csvdec/decode.go` `decodeUintN` (~line 73).
- **Change**: empty-cell branch calls `v.SetInt(0)` on a Uint reflect.Value → change to
  `v.SetUint(0)`.
- **Test**: create `cms/csvdec/decode_test.go` (package currently has ZERO tests). Cases:
  empty cell → uint8/16/32/64 zero (the regression); empty cell → intN zero; "255"→uint8 ok;
  "256"→uint8 → `FUnmarshalTypeError` (no truncation); "-1"→uint error; empty → float/bool
  defaults; `[]uint16` with empty element; non-numeric → error.
- **Accept**: `cms.Init()` cannot panic on a blank uint cell; csvdec has table coverage.

### T-08 pushd text filter dead bounds check (PD-15) — S
- **File**: `go/pushd/hub/text_filter.go` `GetForbiddenWords` (~line 141).
- **Change**: `if slot < 0 && slot >= len(...)` → `||`.
- **Accept**: out-of-range slot returns empty, never panics.

### T-09 Apple verifier returns identity on failure (CM-4) + unchecked `kid` (CM-14 part) — S
- **Files**: `go/common/oauth_jc/apple/verifier.go`, `go/common/oauth_jc/google/verifier.go`.
- **Change**: in `VerifyAppleToken`, immediately after `jwt.ParseWithClaims` add
  `if err != nil { return nil, err }` and `if idToken == nil || !idToken.Valid { return nil,
  errors.New("apple token invalid") }` BEFORE building `oauthId` (today a forged token
  returns a populated identity alongside the error — any caller that checks `oauthId != nil`
  authenticates the attacker). Guard the claims assertion with comma-ok. In BOTH verifiers,
  replace `kid := t.Header["kid"].(string)` with comma-ok (missing/non-string kid → error,
  not panic).
- **Tests**: `apple/verifier_test.go::TestVerifyApple_ForgedToken_ReturnsNilIdentity`;
  missing-kid token → error not panic (both verifiers).
- **Accept**: any verification failure returns `(nil, err)`; no token shape can panic.
- **Note**: full aud/issuer/alg hardening is T-32; this hotfix removes the live foot-gun.

### T-10 App Store `ParseSignedTransactions` swallows errors (CM-16) — S
- **File**: `go/common/iap/appstore/store.go` (~455–465).
- **Change**: fail fast — return the first per-item verification error
  (`return nil, fmt.Errorf("appstore: transaction verify failed: %w", err)`) instead of
  silently dropping failed items and returning `(possiblyEmpty, nil)` (callers indexing
  `[0]` panic; verification failure masked as "absent").
- **Tests**: one-bad-among-valid → error; all-bad → error (not empty slice + nil).
- **Accept**: a verification failure on a money path is never silent.

### T-11 serr unknown-code fallback (CM-22) — S
- **File**: `go/serr/serr.go` `Get` (~32–39) + new `init()`.
- **Change**: out-of-range code currently returns `gErrorList[1]` (CodeGeneral →
  HandleClose → 400 + connection close) and rewrites `.Code()` to 1. Replace with an inline
  `FError` that PRESERVES the original numeric code, uses `HandleToast` (non-closing), and
  wraps `fmt.Errorf("unknown error code %d", code)`; keep the Warn log. Add an init-time
  assertion `int(CodeMax) == len(gErrorList) && int(CodeMax) == len(gStrsCode)` → panic on
  codegen drift.
- **Tests**: `serr/serr_test.go::TestGet_UnknownCode_PreservesCodeAndDoesNotClose`.
- **Accept**: a stale/forward code cannot close a player's connection or masquerade as
  CodeGeneral.

### T-12 cache manager timer identity + leaks + zero-cap panic (CM-20) — M
- **File**: `go/common/cache/cache.go`.
- **Change**: (1) expiry `time.AfterFunc` closure currently captures only the KEY; a stale
  timer firing after a Get(checkout)+re-Put deletes the FRESH entry. Capture the specific
  `*FCacheEntry` pointer and in `expireByTimer(key, expected)` delete only if the stored
  entry IS that pointer. (2) `Stop()` the timer on every removal path: capacity-evict
  (currently leaks the timer) and overwrite-in-`PutStore`. (3) `NewManager` must reject
  `cacheMaxEntries <= 0` (today `0 >= 0` on an empty map → `Front()` nil → panic on first
  put) — fail fast at construction.
- **Tests**: `cache_test.go::TestExpireDoesNotEvictReputEntry`,
  `::TestCapacityEvictStopsTimer`, `::TestZeroMaxEntries_FailsFast`.
- **Accept**: a re-put entry is never evicted by a stale timer; no timer leaks; misconfig
  fails at boot. (This protects the lobbyd store cache — silent player-state eviction.)

### T-13 mail receiveAll non-deterministic selection (LR-13 part) — S
- **File**: `go/lobbyd/route/mail/mail_receive_all.go` (~line 93).
- **Change**: `eligible[:MailboxSize]` truncates over Go map-iteration order — sort
  `eligible` by mail id (or `created_dt`) before truncation so WHICH 50 mails are processed
  is deterministic.
- **Test**: receiveAll with >MailboxSize eligible mails → the lowest-id 50 are processed.
- **Accept**: deterministic, client-predictable batch selection.

### T-14 wtrack empty MainQuestArr boot guard (LD-8) — S
- **File**: `go/lobbyd/world/wtrack/track.go` `Init`.
- **Change**: `cms.MainQuestArr[0]` is dereferenced in four places at request time; an
  empty main_quest sheet 500s every user. Add a fail-fast at `Init` (cms.Init runs before
  wtrack.Init in `lobbyd.go`, verified): `if len(cms.MainQuestArr) == 0 { zapper.Fatal(...) }`.
  Ensure the test CMS fixture always carries ≥1 main quest (preferred over gating the fatal).
- **Accept**: an empty/filtered main_quest sheet fails boot loudly.

### T-15 time-contract unchecked type assertions (LD-7) — S
- **File**: `go/lobbyd/world/witem/unique.go` (~153, 164).
- **Change**: `item.OptObj.(*co.FUniqueItemOptTc)` (no comma-ok) in
  `findTimeContractNextStartUs` and `hasEffectiveTimeContract` → comma-ok; on mismatch
  `warnInvalidUniqueItem` + skip (mirror `HasContract`'s defensive default branch).
- **Accept**: ItemType drift in CMS data cannot panic a request.

### T-16 utility panic guards (CM-36) — S
- **Files**: `go/common/random/random.go` (`indexWithTotalWith` weighted roll),
  `go/common/container/circular_buffer.go`, `go/common/xlsx/xlsx.go`.
- **Change**: weighted roll: guard `totalWeight <= 0` / empty weights → return -1/error
  instead of `panic("impossible")` (a bad gacha CMS table currently crashes the handler);
  `NewCircularBuffer` rejects size ≤ 0; `GetSheetCSV` guards the empty-sheet `rows[0]`.
- **Accept**: bad CMS data degrades to an error, not a panic, on live roll paths.

### T-17 mig DSN db-name strip corruption (CM-24 part) — S
- **File**: `go/mig/command_common.go` `getConnectionWithoutSelectingDb` (~122–142).
- **Change**: replace `strings.ReplaceAll(ds, dbName, "")` (corrupts the DSN if the db name
  substring appears in the password/host) with a span-strip using the already-computed
  `start`/`end` indices: `dsNew := ds[:start+1] + ds[end:]`.
- **Test**: DSN where the db name also occurs in the password → password untouched.

### T-18 IAP token leak in logs (CM-32) — S
- **File**: `go/common/iap/galaxystore/store.go` (~line 130); audit onestore + appstore for
  the same pattern.
- **Change**: never log `reqRaw.String()` (full HTTP request incl. `Authorization: Bearer`
  + purchase body). Log method+URL+status only.
- **Accept**: no log statement serializes a request/response containing an auth header or
  purchase token.

### T-19 galaxy/onestore accept error responses as valid purchases (CM-33/LD-17) — S
- **Files**: `go/common/iap/galaxystore/store.go`, `go/common/iap/onestore/store.go`.
- **Change**: in `GetTransactionInfo`, check `resp.StatusCode == 200` before unmarshal
  (today an error JSON/empty body yields a zero-value struct that reads as "valid, not
  cancelled"). After unmarshal, require the documented EXPLICIT success state AND a
  matching product/package id — not merely "not cancelled". Enumerate each store's full
  non-valid state set (refunded/canceled/chargeback/revoked) and treat all as canceled.
- **Tests**: non-200 → error; empty body → error; mismatched productId → error.
- **Accept**: a transient upstream error can never read as a successful purchase.

### T-20 S3 presign clamp + SES validation (CM-21) — S
- **Files**: `go/common/aws/s3/presigner.go`, `go/common/aws/ses/sesclient_ex.go`.
- **Change**: clamp presign lifetime (`lifetimeSecs <= 0 || > 900` → error) in
  Get/Put/DeleteObject (also kills the int64 overflow); SES `SendEmail`/`SendTemplatedEmail`
  must call the existing-but-unused `IsValidEmailAddress` on sender+recipients and
  HTML-escape user-derived body/subject; replace `context.TODO()` with timeout contexts.
- **Accept**: presigned URLs ≤15min; SES rejects invalid addresses.

### T-21 random: unseedable globals + unlocked state mutators (CM-26) — S
- **File**: `go/common/random/random.go`.
- **Change**: (1) package-level funcs route through the unseedable Go global source —
  replace the `fGlobalGen` shim with a package singleton `gGen = NewLocked()` so bare-func
  rolls participate in the seed/snapshot machinery. (2) `SetSeed`/`SetState`/`ResetSeed`/
  `RestoreSeed`/`Seed`/`State` mutate PCG state WITHOUT the lock while draws lock — wrap
  them in `this.locker.Lock()`. (3) doc-comment: PCG is not crypto-grade; tokens/nonces must
  use `crypto/rand` (grep-audit included in this task).
- **Tests**: `TestGlobalFuncsAreSeedable` (fails today); `-race` concurrent draw+reseed.

### T-22 webreq hardening (CM-19, downgraded but cheap) — S
- **File**: `go/common/webreq/req.go`.
- **Change**: package-level `http.Client{Timeout: 30s}`; `io.LimitReader(resp.Body, 10<<20)`;
  accept any 2xx. (`Req` is currently dead code — this makes it safe-by-default.)

### T-23 small gatewayd cleanups (GW-13/GW-14) — S
- **Files**: `go/gatewayd/selector/selector.go` (~173–177), `route/endpoint/endpoint.go:14`,
  `route/gm/gm.go:15`.
- **Change**: log (Warn) a malformed `Review` version string instead of silently zeroing it
  (a `0.0.0` client would otherwise be routed to the Review build); delete the unused
  `gErrUnversioned` vars. Optional: import gatewayd's own gconf for service names instead
  of `fs1/lobbyd/gconf` (GW-15).

---

## P1 — Security hardening (launch blockers)

### T-30 Secrets: rotate, move to env, assert at boot (CM-9, ARCH-7, CM-10) — M, operator+code
The Viper env-override path is verified working: prefix = app ShortName, `.`→`_`, e.g.
lobbyd `wdb.datasource` → `LD_WDB_DATASOURCE` (already used by the integration harness).
1. **Rotate first** (operator): all DB passwords (live/review/stage/deploy/dev-root),
   AppSealing key/iv/credential, Gemini API key, OneStore client secret, ES api key,
   Sentry DSNs. All are recoverable from git history regardless of edits.
2. **Code/config**: replace each committed secret value with an empty placeholder; the
   runtime value comes from env: `LD_WDB_DATASOURCE`, `LD_APPSEALING_KEY/IV/CREDENTIAL`,
   `LD_GEMINI_APIKEY`, `LD_IAP_ONESTORE_CLIENTSECRET`, `LD_PANIC_SENTRY_DSN`,
   `MG_DATASOURCE`, `MV_ES_APIKEY` (+ realmd/gatewayd DSNs analogously). Keep non-secret
   identifiers (apple keyId/issuerId, onestore clientId, key-file paths) inline.
3. **Boot assertion** (each daemon, after config load): if `IsProduction()` (see T-56) and
   the resolved DSN matches `user:password@` with a non-empty inline password → `Fatal`.
   Never log the matched value.
4. **Redis AUTH + TLS** (CM-10): enable AUTH on all non-local envs; password via
   `LD_WREDIS_PASSWORD` etc.; add `wredis.tls` toggle → `redis.Options.TLSConfig`.
5. **History scrub** (operator): BFG/filter-repo after rotation.
- **Accept**: no committed yml contains a real credential; production boots only with
  env-supplied secrets; Redis requires AUTH outside local dev.

### T-31 Shared-secret middleware for internal control planes (ARCH-2, GW-1, RM-3, PD-2, ARCH-10) — M
One middleware, four apply sites.
- **New**: `common/websvc` (or `common/authmw`):
  `func RequireSharedSecret(headerKey, expected string) gin.HandlerFunc` using
  `crypto/subtle.ConstantTimeCompare`; missing/wrong header → 401 abort. Header:
  `X-Internal-Secret`. Config key `internalSecret` per daemon (env `GW_INTERNALSECRET`,
  `RM_INTERNALSECRET`, `PD_INTERNALSECRET`, `LD_INTERNALSECRET`). Policy: REQUIRED
  (non-empty) in production — fail boot if empty; dev may run without.
- **Apply**:
  - gatewayd: the `/gm` group (GM service currently has zero auth and leaks
    S3 bucket/key/maintenance config to any caller).
  - realmd: split `/healthz`+`/readyz` (public, for probes) from `/admin/*` (gated) into
    separate gin groups; apply the middleware to `/admin`. Also redact dependency error
    strings from `/readyz` in production (return "unavailable", not `err.Error()`).
  - pushd: the entire Noti engine except `/health` (today anyone reaching the noti port can
    `/systemMsg`-broadcast, `/personalMsg` to any user, `/unregister` sessions).
  - lobbyd (client side): inject the header once in `subsys/notifier` `gCommonHeader` —
    every `doRequest` then carries it.
- **Tests**: `gm_auth_test.go`, `noti_auth_test.go`, realmd admin reject test, notifier
  header-injection test.
- **Accept**: unauthenticated internal RPC/GM/admin call → 401; lobbyd→pushd RPC works
  with the shared secret; production refuses to boot with an empty secret.

### T-32 OAuth verification hardening (CM-3, CM-5, CM-14, CM-15) — M; required before social login ships
- **Files**: `go/common/oauth_jc/{oauth,apple,google}/*`, lobbyd `subsys/apple`,
  `subsys/google`, lobbyd gconf/config.
- **Audience (CM-3)**: add expected-audience parameters —
  `VerifyAppleToken(token, expectedAud string)` / `VerifyGoogleToken(token, expectedAud
  string)`. Validate via `jwt.WithAudience` (single value) or a manual
  `slices.Contains(tokenAuds, expected)` if a set is needed. Config: `oauth.apple.bundleId`,
  `oauth.google.clientId` in lobbyd config (env `LD_OAUTH_APPLE_BUNDLEID`,
  `LD_OAUTH_GOOGLE_CLIENTID`), threaded from the lobbyd subsys (keep the common packages
  stateless). Empty configured audience → fail closed.
- **Issuer (CM-5)**: Google currently validates NOTHING (`jwt.NewValidator()`, the
  `googleIssuer` const is unused). Accept both `https://accounts.google.com` and
  `accounts.google.com` via a manual two-value check after parse.
- **Alg pinning (CM-14)**: `jwt.WithValidMethods([]string{"RS256"})` on both verifiers;
  pin ES256 where the App Store JWS parse is constructed.
- **JWK cache (CM-15)**: replace the never-evicted `gKeyCache` map with jwx's auto-refresh
  cache (`jwk.NewCache` + per-endpoint Register, bounded refresh), and give every fetch a
  deadline (5s ctx + `http.Client{Timeout}` via `jwk.WithHTTPClient`). Today a hung JWKS
  endpoint blocks login forever and a rotated-out key is trusted up to 6h.
- **Tests** (none exist today — adversarial set): wrong-aud rejected, missing-aud rejected,
  multi-aud containing expected accepted; wrong-issuer rejected (both canonical forms
  accepted); `alg:none`/HS256 rejected; JWK fetch timeout honored; cache bounded under kid
  rotation.
- **Accept**: a validly-signed token for another app (wrong aud) can no longer log in as
  the victim. Edges: token with no aud → reject.
- **Deps**: T-09 (hotfix half) first; this completes the surface. Gate: MUST land before
  apple/google login routes are registered.

### T-33 AppSealing input safety (CM-7, CM-18; CM-6 documented) — S/M
- **File**: `go/common/appsealing/appsealing.go`; lobbyd subsys init for config validation.
- **Change**: (1) length-validate before slicing: `len(credential) >= 288` (32 hex UTC block
  + 256 credential block) else error — today a short `Credential` from the unauthenticated
  login path panics the handler. Validate config lengths once at Init
  (`ORG_CREDENTIAL >= 68`, key/iv = 32 hex). (2) check every `hex.DecodeString` error
  (currently all discarded). (3) replace the final string compare with
  `crypto/subtle.ConstantTimeCompare` on raw bytes. (4) CM-6 (fixed key+IV CTR keystream
  reuse) cannot be fixed server-side while the AppSealing SDK defines the wire format:
  document in-code that this gate is LOW-ASSURANCE (security == key secrecy, key ships
  on-device), never let it be the sole factor for a privileged grant, never reuse the
  (key, IV) pair elsewhere; key rotation handled in T-30.
- **Tests**: short/empty/non-hex credential → error not panic (3 cases).
- **Accept**: no remote input can panic the verifier; comparison constant-time.

### T-34 mig destructive-command guards (CM-8, CM-24) — M
- **Files**: `go/mig/command_reset.go`, `command_down.go`, `command_redo.go`, new shared
  helper in `command_common.go`; `runner` build pipeline yml.
- **Change**: shared `guardDestructive() error`: parse the datasource host; REFUSE if it
  matches `*live*`, `*rds.amazonaws.com*`, `*.jc.corp`, or any non-`localhost`/`127.0.0.1`
  host — unless `-dangerous` is passed AND a typed confirmation (stdin line == database
  name) is provided; non-TTY requires an explicit `-i-understand-this-wipes-<dbname>` flag.
  Apply to `reset` (unconditional DROP DATABASE + Redis FLUSH today), `down`, `redo`.
  Key the guard on the HOST DENYLIST, not `IsProduction()` (which is false for live configs
  until T-56 lands).
- **Pipeline**: `runner/cmd/build.yml` runs `mig.exe reset` + `mig.exe up` with no env —
  make the reset step explicitly dev-targeted (`MG_DATASOURCE` pinned to local) and rely on
  the host denylist as the backstop.
- **Tests**: `TestGuardDestructive_RefusesLiveHost` (live-mysql.jc.corp, an RDS endpoint),
  `_AllowsLocalhost`.
- **Migration hygiene** (process rule, document in `go/mig` header): one logical DDL change
  per migration file; `CREATE TABLE IF NOT EXISTS`; Down sections for destructive ops must
  be deliberate.
- **Accept**: the build pipeline cannot wipe a non-local DB under any misconfiguration.

### T-35 selfjwt hardening (LD-5) — S; gate: before email login ships
- **File**: `go/lobbyd/subsys/selfjwt/self_jwt.go`, lobbyd gconf (`selfJwt.audience` new).
- **Change**: mint with `Audience` in RegisteredClaims; verify with
  `jwt.WithValidMethods(["RS256"])`, `jwt.WithIssuer`, `jwt.WithAudience`.
- **Tests**: round-trip ok; wrong issuer/audience rejected; HS256 rejected; expired rejected.
- **Note**: zero callers today (email login stubbed) — bundle with the email-login feature.

---

## P2 — Concurrency, availability, protocol (pre-launch)

### T-40 pushd `FStore.Channels` data race (PD-1 + PD-17) — M — **do first in pushd**
- **Files**: `go/pushd/hub/store.go`, `hub/hub.go`, `route/chat/msg.go`,
  `route/chat/channels.go`, `route/status.go`.
- **Problem**: `FStore.Channels` is a plain map written by the Noti service goroutines
  (`AddUserIntoChannel`/`AddUserIntoGlobalChannel`/`RemoveUserFromDynamicBidirectionalChannel`)
  and read by the Chat service (`handleMsg`, `handleChannels`, `handleStatus`) for the same
  session concurrently → Go runtime `throw("concurrent map ...")` — unrecoverable, kills
  the whole process and every connected session.
- **Change**: add a `sync.RWMutex` to `FStore` and route ALL Channels access through locked
  accessors: `GetChannel(id) (*FChatChannelEx, bool)`, `SetChannel`, `DeleteChannel`,
  `ChannelsToProto()` (keep the systemChannel prepend inside), `Reset()` locked. Convert the
  three hub writers and three readers. PD-17: add the missing `s.Store != nil` guard in
  `route/status.go` inside the same PR.
- **Test**: `hub/store_race_test.go` under `-race`: register a user, then concurrently
  `/joinGuildChannel` (Noti) + `/chat/msg` + `/status` (Chat) on one session.
- **Accept**: `-race` clean; no concurrent-map fatal under mixed Noti/Chat load.

### T-41 pushd store/antispam recycle vs in-flight requests (PD-3, PD-7) — M
- **Files**: `go/pushd/hub/hub.go` (`unregisterUser`, `registerUser`), `hub/session.go`,
  `route/rtutil/antispam_log.go`, a small pushd middleware.
- **Problem**: `unregisterUser` returns `s.Store` to the cache (`PutStore`) and the
  antiSpamLog to a `sync.Pool` while an in-flight `/fetch` long-poll or `/preference/read`
  still holds them; the store can be `Reset()` under a live reader (compounds PD-1) and the
  pooled log aliases across sessions.
- **Change**: per-session `atomic.Int32` in-flight counter, incremented/decremented by a
  middleware on every route that resolves a session. In `unregisterUser` (both RPC and
  idle-reaper paths): if `inflight > 0`, set `store.SetShouldNotCache(true)` and SKIP
  `PutStore` (GC instead of pooling). For the antispam log: drop the `sync.Pool` entirely
  and allocate per-session (allocation is trivially cheap; removes the aliasing class).
- **Test**: `hub/store_recycle_test.go` (`-race`) racing `/unregister` against an in-flight
  `/preference/read` and an in-flight `/fetch`.
- **Accept**: a store with in-flight readers is never handed to a new session; `-race` clean.

### T-42 pushd channels cache atomicity (PD-5) — S
- **File**: `go/pushd/hub/hub.go` (`GetAllChannels`, `AddNewChannel`, `RemoveChannel`).
- **Change**: the `protoChannelsCache` invalidate-with-empty-map + racy rebuild lets a
  concurrent reader observe an EMPTY channel list right after a channel was created.
  Recommended: drop the cache and serve from `gHub.channels` under its RWMutex (map is
  small); alternative: single-flight rebuild under a dedicated mutex.
- **Test**: `-race` concurrent `AddNewChannel` + `GetAllChannels` — a created channel is
  never absent from a subsequent read.

### T-43 pushd O(n) per-user routing (PD-6) — M
- **File**: `go/pushd/hub/hub.go`.
- **Change**: `getSessionByUserId` linear-scans all sessions under RLock on the
  `/personalMsg`/`/gameEvent` hot path. Add `userIndex map[cms.FUserId]*FPushSession`
  maintained in `registerUser`/`unregisterUser` under the sessions lock. Dup-login policy:
  register OVERWRITES (latest session wins); unregister deletes the index entry only if it
  still points at THIS session (reconnect-overlap safe).
- **Test**: `hub/user_index_test.go` incl. reconnect overlap (register new before
  unregister old → index points at the new session).
- **Accept**: O(1) lookup; a personalMsg burst no longer blocks registers.

### T-44 lobbyd logout-path unification (LC-2 revised + LC-19 + LC-22) — M
- **File**: `go/lobbyd/session/session.go`, `session/kick_subscriber.go`.
- **Problem (verified)**: no double-logout exists (`prepareRemove`'s `isPreparing` CAS
  guards it), but the handler path acquires `session.mutex → gManager.mutex` while
  kick/expire acquire `gManager.mutex → session.mutex` — a latent deadlock if anyone ever
  holds the manager lock across `onLogout` — and the logout reason is race-determined.
- **Change**:
  1. Introduce one non-handler entry `requestRemove(accountId, reason)`:
     `prepareRemove → session.onLogout (takes session.mutex) → doRemove`. Route `Kickout`,
     `expireByTimer`, `handleLogout` through it. `LockedLogout` stays the documented
     exception (already holds `session.mutex`, calls `lockedOnLogout` directly) — add the
     lock-order comment at both sites.
  2. LC-19: have `Kickout` return a sentinel `errRemovePreparing` for the
     already-being-removed case; `handleKickReq` treats it as ACK-able (the node WILL drop
     the session) instead of suppressing the ack and costing the requester the full 3s
     timeout.
  3. LC-22: the login (non-secure) path panics through `plog.Recovery` without marking the
     store non-cacheable — set `store.SetShouldNotCache(true)` in the recovery path for
     login handlers (or only cache stores that completed a clean handler).
- **Tests**: `session/logout_interleave_test.go::TestExpireVsHandlerLogout_SingleWinner`
  (counter-instrumented, `-race`); `::TestKickWhileRemoving_AcksNotTimeout`.
- **Accept**: documented single lock order; kick-during-removal acks immediately; `-race`
  clean interleave test.

### T-45 login/logout atomicity (LC-3, LC-4, LC-5) — L
- **Files**: `go/lobbyd/route/auth/auth.go` (`getOrCreateUser`), `go/lobbyd/wdb/user.go`,
  `wdb/account.go` (`Logout`), `go/lobbyd/social/server/server.go`,
  `go/lobbyd/session/session.go` (`lockedOnLogout`), `genv/track.go`.
- **LC-3 (new-user creation)**: today `IncPopulation` (UPDATE servers + in-memory++),
  `CreateUser`, `GetUser`, `createNicknameAuto`, `UpdateAccountLastLoginServerId` run as
  separate statements; a mid-sequence failure inflates population permanently or bricks the
  account (next login re-enters CreateUser → PK collision).
  - Regroup into ONE `dbe.NewBatch` tx (batches are real txs with
    `batchInTransaction:true`): servers-population UPDATE → users INSERT (use the batch's
    `LastInsertId` for the new user_id — FBatch supports it; FTrans does not) → nicknames
    INSERT → accounts `last_login_server_id` UPDATE as the commit-marker (last).
  - Split `IncPopulation`: the DB UPDATE goes inside the batch; the in-memory
    `population++ / expose()` becomes `server.ApplyPopulationDelta(serverId, +1)` called
    ONLY after `batch.End() == nil`.
  - aid generation stays outside (an unused aid on failure is fine; ids are never reused).
  - Nickname exhaustion must NOT roll back the user (commit without nickname; the
    `/user/registerNickname` flow recovers) — keep the existing retry-and-swallow inside
    the tx as a soft statement.
  - Self-heal the existing brick mode: on re-login, if a users row exists but
    `accounts.last_login_server_id` is unset, adopt the row and fix the column
    idempotently instead of re-entering CreateUser.
- **LC-4 (logout)**: wrap the two `ModifySingle` UPDATEs (accounts → users) in one batch;
  keep the `GoTestingStarted` suppression at the call site.
- **LC-5 (play-track loss at logout)**: fold the play_tracks UPSERT into the same logout
  batch when `store.Track` is dirty (lock order accounts → users → play_tracks holds). On
  DB failure the loss is logged at Error, never silent; treat cache-eviction of a dirty
  store as a flush trigger.
- **Tests**: `wdb/create_user_tx_test.go::TestCreateUserTx_AtomicOnFailure` (inject failure
  on the accounts UPDATE → no users/nickname rows, population unchanged in DB AND memory);
  `::TestCreateUserTx_NicknameExhaustionStillCreatesUser`;
  `auth_test.go::TestReLogin_HalfCreatedSelfHeals`;
  `wdb_test.go::TestLogout_AtomicBothTables`;
  `session/logout_flush_test.go::TestLogoutFlushesTrackInTx`.
- **Accept**: forced mid-sequence failure leaves zero orphan rows and zero population
  drift; previously half-created accounts recover on next login; dirty play-track at
  logout commits atomically with the logout write.

### T-46 request body limits, all daemons (LR-4, LR-9, LC-20, GW-11, LR-10) — M
- **Files**: `go/common/websvc/svc.go` (`FDesc`), each daemon's `websvc.Init` call sites,
  `go/lobbyd/route/log.go` (`ginLogger`), `go/lobbyd/route/mail/mail_read.go`,
  `mail_delete.go`.
- **Change**: add `MaxBodyBytes int64` to `websvc.FDesc`; when set, `websvc` installs a
  FIRST-in-chain middleware wrapping `c.Request.Body = http.MaxBytesReader(c.Writer, body,
  max)` — this bounds every subsequent reader (logger, `getSessionIdByJson`, bind). Values
  via config keys (`*.maxBodyKb`): lobbyd 16KB, gatewayd 4KB, realmd 4KB, pushd noti/chat
  a few KB, pushd pref ~16KB (10KB payload + overhead). Map the body-too-large read error
  to a structured serr (new `CodeRequestTooLarge`, Toast-class — via codegen) in the bind
  failure path. LR-9: `ginLogger` must read at most `sizeThreshold+1` bytes via
  `io.LimitReader` instead of `io.ReadAll` of the whole body. LR-10: cap `len(MailIds)` to
  `cms.MailboxSize` in mail read/delete with `CodeInvalidParam`.
- **Tests**: `route/body_limit_test.go::TestOversizedBodyRejected` per daemon;
  `::TestLoggerDoesNotReadBeyondThreshold` (counting reader); pref accepts 10KB / rejects
  50KB.
- **Accept**: an unauthenticated multi-MB POST is rejected before full buffering on all
  four daemons; the body is materialized at most once, capped.

### T-47 infra-error semantics: stop force-logout on DB errors (LR-5, revised High) — M + client dependency
- **Files**: codegen descriptor for serr (source of `go/serr/error_gen.go` — do NOT edit
  the generated file), `go/serr/serr.go` (`gHttpCodes`), `go/lobbyd/session/session.go`.
- **Change**: add Handle `HandleServerError` → HTTP **500**; remap `CodeGeneral` and
  `CodePanic` from `HandleClose` to it via the codegen descriptor + re-run codegen.
  `ShouldClose` keeps meaning "close-status" — 500 is NOT close, so `safeAuthRequired` no
  longer force-logs-out on a transient DB error. Decisions (settled): 500 does NOT evict
  the session; do NOT auto-mark `shouldNotCache` on non-panic 500 (the API flow mirrors
  memory only after DB commit, so a failed handler left memory untouched); the panic path
  keeps its existing `shouldNotCache`.
- **Client dependency (tracked, must ship together)**: the Unity client treats 400/Close as
  "quit" — it must treat 500/HandleServerError as a retryable transient (keep session, show
  retry). Do not deploy the server half alone.
- **Tests**: `serr_test.go::TestCodeGeneralIs500NotClose`;
  `session_test.go::TestServerError500DoesNotLogout`.
- **Accept**: a DB hiccup no longer evicts sessions en masse; 5xx is distinguishable from
  4xx in logs/monitoring.

### T-48 wredis explicit timeouts + Sentinel readiness + stale signal (ARCH-4 revised, ARCH-3, CM-27) — M
- **File**: `go/common/wredis/conn.go` (`FConfig`, `Init`), `registry.go` (`ListLive`),
  `go/integration/f_redis_outage_test.go`.
- **Change**:
  1. Add `DialTimeout/ReadTimeout/WriteTimeout/PoolTimeout` to `FConfig`, defaulting to the
     current effective library values (5s/3s/3s/4s) so behavior is explicit and tunable; set
     `ContextTimeoutEnabled: true` (REQUIRED — without it go-redis ignores caller ctx
     deadlines). Optionally bound the whole `scanLive` SCAN+HGETALL loop with one
     `context.WithTimeout` total budget (it is K×3s worst-case today).
  2. ARCH-3 (Redis HA): add `MasterName/SentinelAddrs/SentinelPassword` to `FConfig`;
     `Init` branches to `redis.NewFailoverClient` when `MasterName != ""` (return type is
     already `UniversalClient`). MySQL HA is an infra/runbook item — track outside code.
  3. CM-27: change `ListLive` to also return `stale bool` (true when served from the
     last-known-good cache) so routing/monitoring can see a Redis outage instead of a
     silent `nil` error.
  4. Un-skip and rewrite F1/F2/F3: with a warm cache and Redis paused, `/endpoint/status`
     must respond < ~5s from cache (the old "hangs forever" comments are wrong for
     go-redis v9.6.1).
- **Accept**: explicit timeouts in config; Sentinel-ready client; stale-serving visible;
  F-series green and meaningful.

### T-49 wredis single-clock freshness + KEYS removal (CM-1 revised, CM-28, ARCH-18) — M
- **Files**: `go/common/wredis/registry.go`, `eviction.go`.
- **Change**:
  1. All freshness math moves to the **Redis clock**: heartbeat writes stamp
     `lastHeartbeat` from `redis.call('TIME')` inside a small Lua (atomic with the HSET);
     readers (`scanLive`/`IsLive`/`fetchNodeInfo`) fetch `now` once per call via
     `client.Time(ctx)` and compare against that; `ProcessTimeout` stops passing Go time —
     the eviction Lua reads `redis.call('TIME')` itself. If `client.Time` errors in a
     reader, treat it as a Redis error (existing last-known-good path).
  2. CM-28/ARCH-18: replace the `KEYS`-based eviction scan with a maintained index —
     `SADD registry:{type}:set {nodeId}` on `writeEntry`, `SREM` on unregister; eviction
     and `scanLive` iterate `SMEMBERS` (O(live nodes), Cluster-safe). Precondition for any
     future Redis Cluster move.
  3. Document pub/sub at-most-once semantics on `Subscribe` (kick already tolerates loss
     via PublishCount short-circuit + ack timeout; system broadcasts have no fallback —
     durable delivery is a separate decision, see P4).
- **Tests**: eviction decision invariant under a skewed writer clock (write an entry with a
  deliberately offset `lastHeartbeat`); registry/eviction suites updated for the SADD index.
- **Accept**: per-node wall clocks no longer participate in liveness; no `KEYS` in any hot
  or periodic path.

### T-50 node-id uniqueness + sqflake restart safety (CM-2, ARCH-6, CM-13, CM-29) — M
- **Files**: `go/common/sqflake/sqflake.go`, `go/common/wredis` (new helper), lobbyd/pushd/
  realmd boot paths + gconf.
- **CM-2/ARCH-6 (primary fix — boot fail-fast)**: keep `sqflake.nodeId` config/env
  (`LD_SQFLAKE_NODEID` — the integration harness already injects distinct ids; do not break
  it). Add a boot-time guard after `wredis.Init`, before serving: if a FRESH registry entry
  for `(serviceType, myNodeId)` already exists AND its advertised addr differs from mine →
  `Fatal` ("nodeId already live — set a distinct LD_SQFLAKE_NODEID"). Accept own pre-restart
  entry (same addr) with the TTL grace. Gate the check behind
  `sqflake.requireDistinctNodeId` (default true in production, false in dev single-instance).
  Documented fallback (only if orchestrator ordinals are unavailable): Redis slot lease
  `SET registry:nodeid:{type}:{n} <bootId> NX PX`, renewed with the heartbeat, released on
  Stop, n∈1..255.
- **CM-13/CM-29 (sqflake)**: persist a high-water mark of the last issued millisecond
  (local file or Redis `sqflake:hwm:{node}` updated on a cadence); at `NewGen`, if
  `now <= hwm`, wait until the clock passes it (bounded wait + loud log) — prevents
  re-issuing PK ids after a same-millisecond crash-restart. Log/metric when the clock
  rolls backward (today the generator silently busy-spins).
- **Tests**: `TestBootRefusesDuplicateNodeId` (pre-write a fresh entry for node=1, second
  boot with node=1/different addr fails); `TestNewGen_SameMsRestart_NoDuplicate`.
- **Accept**: two same-id instances cannot both serve in production; restart cannot
  re-issue ids; harness and dev single-instance unaffected.

### T-51 realmd: eviction job + leader lock + honest tests (ARCH-1/RM-1 revised, RM-2, RM-4, RM-5) — M
- **Files**: `go/realmd/realmd.go`, `realmd/gconf/gconf.go`, `realmd/config/default.yml`,
  `go/integration/h1_realmd_atomic_eviction_test.go`.
- **Change** (one PR — the leader lock is a hard prerequisite of the first job):
  1. gconf: read `cleanup.periodSec` (default 30; the H1 test's `RM_CLEANUP_PERIODSEC` env
     then actually works). Add to default.yml.
  2. Register the first Global job: every `cleanup.periodSec`, call
     `wredis.ProcessTimeout` for `lobbyd`, `pushd`, `pushd-notify`; log evicted ids and
     corrupted entries (that triage signal is the real value — liveness itself is already
     bounded by the 30s freshness cutoff).
  3. RM-4: Redis leader lock gating `gScheduler.Start()` — `SET realmd:leader <instanceId>
     NX PX 15000` + renewal goroutine (5s); non-leaders serve admin HTTP only.
  4. RM-2: replace the vacuous H1 assertion with a positive one — `KillNow` a lobbyd,
     assert its registry entry is evicted within `2×cleanup.periodSec` (and that it WAS
     present immediately after the kill). Keep the live-node-not-evicted assertion as a
     second case.
- **Tests**: two-instance leader test (exactly one fires jobs); the rewritten H1; a unit
  test exercising the corrupted-heartbeat log path.
- **Accept**: realmd actually performs scheduled work, exactly once across replicas, and
  the test would fail if eviction regressed.

### T-52 heartbeat-fail self-shutdown: jitter + visibility (ARCH-8, recommendation reversed) — S
- **Files**: `go/lobbyd/lobbyd.go` (fail-watch goroutine), `lobbyd/gconf`.
- **Change**: KEEP the self-SIGINT (it is the correct guard: with Redis down the dup-login
  kick is dead while MySQL CAS still admits logins elsewhere — serving on would allow
  dual-node writes). Add: per-node random jitter before the SIGINT
  (`heartbeatFailJitterMaxMs`, e.g. 0–30s) so the fleet does not die simultaneously; emit a
  high-severity log/metric; flip readiness (stop accepting new logins) before the kill.
  Do NOT implement degrade-in-place.
- **Test**: fail-watch unit test — SIGINT fires after threshold within jitter bounds.

### T-53 DB layer deadlines + pool sizing (CM-12, LC-7, LC-15) — S config + M optional code
- **Now (config-only)**: append `timeout=5s&readTimeout=15s&writeTimeout=15s` to every
  `wdb.datasource` DSN (lobbyd default + live/stage envs + realmd + mig). go-sql-driver
  enforces these per-I/O-op — a stuck MySQL unblocks the goroutine (which is holding the
  per-session lock) in ~15s instead of forever. Choose readTimeout comfortably above p99
  query latency. Raise `maxOpenConns` from 16 to a load-tested value (pair with a saturation
  load test).
- **Later (optional)**: `ExecContext` plumbing through `dbe` (`modifyWith` and friends) for
  true per-request deadlines — invasive, post-launch.
- **Accept**: a write against an unresponsive MySQL returns within the configured timeout.

### T-54 gatewayd refresh loop + S3 deadlines + GM caching (GW-3, GW-4, GW-7, GW-8, GW-9) — M
- **Files**: `go/gatewayd/gatewayd.go`, `selector/selector.go`,
  `maintenance/maintenance.go`, `route/gm/gm_handler.go`, `common/aws/s3` (ctx overload).
- **Change**:
  1. GW-3: background `time.Ticker` goroutine (interval `versionCtrl.refreshSec`, default
     60s) calling `RefreshVersion`/`RefreshMaintenance`; on failure keep last-good and log.
     Today the public version/maintenance gate is frozen at the last GM-tool poll.
  2. GW-4: GM handlers serve the cached snapshot (or singleflight-coalesce a forced
     refresh) instead of a synchronous unbounded S3 GET per request.
  3. GW-7: every S3 call gets a `context.WithTimeout` (add a ctx-accepting overload to
     `DownloadJSON`).
  4. GW-8: `RefreshVersion` should unmarshal the downloaded bytes directly (drop the
     write-then-reread round-trip); if the on-disk seed file is kept, write via temp-file +
     `os.Rename` and serialize refreshes with a mutex (two concurrent GM refreshes race on
     the same path today).
  5. GW-9: unify startup policy — with the ticker in place, a transient S3 failure at boot
     should degrade to "serve static fallback + retry on next tick" rather than
     `zapper.Fatal` (a bad GM publish currently hard-downs every gateway; an empty
     `Required` version string is enough). Keep Fatal only for unrecoverable config errors.
- **Tests**: `refresh_loop_test.go` (periodic refresh + last-good retention);
  `handleStatus` end-to-end table tests (bad platform, NA, maintenance-on, review redirect)
  — this endpoint currently has no handler tests.
- **Accept**: an S3 maintenance change reaches clients within one interval with no GM call;
  GM requests do no per-request S3 I/O; a malformed published version file cannot down the
  gateway.

### T-55 websvc WriteTimeout/IdleTimeout (GW-6, RM-6, RM-11) — S
- **Files**: `go/common/websvc/svc.go`, each daemon's `websvc.Init` call sites,
  `realmd/gconf.go`.
- **Change**: add `WriteTimeout` to `FDesc` and set it on both `http.Server` constructions
  (it does not exist at all today); set sane defaults (Write 10s, Idle 60s) at each daemon.
  RM-11: default realmd `ShutdownTimeout` to 5s when the config int is 0 (a missing key
  currently yields `context.WithTimeout(.., 0)` → immediate-cancel shutdown).
- **Accept**: slow-reader clients are cut at WriteTimeout; idle keep-alives reaped.

### T-56 config env loader: named environments (GW-5, CM-31, PD-8) — M
- **File**: `go/common/config/config.go`; gatewayd/pushd gconf boot assertions.
- **Problem**: the loader merges only `default → (development|production) → local`;
  `kr_live`/`thai_live`/`stage`/`*_review` ymls are NEVER loaded by name, and
  `IsProduction()` is false even against a live DB — defeating every production-keyed guard.
- **Change**: extend `GORUN_ENV` to accept arbitrary names (`kr_live`, `stage`, …) merged by
  `mergeConfigIfExist(GetRunEnv())`; set `gProduction=true` when the name matches a
  production set (contains `live`/`stage`/`review`/`deploy` — or `production`). Keep the
  `applied` config-name boot log; WARN if a `*live*` file exists in the config dir but was
  not loaded. Boot assertions: gatewayd in production must not serve `default.yml`
  placeholders (`127.0.0.1`, `to/patch/server`, bucket `fs1-gmtool`) — Fatal if it would;
  pushd `resolveServerIds` already panics in production when `serverIds` is unset — with
  `IsProduction()` now correct, populate `serverIds` in each live yml (they are currently
  commented out → silent broadcast drop today).
- **Tests**: `config_test.go::TestNamedEnvLoads` (`GORUN_ENV=kr_live` merges the file and
  `IsProduction()==true`); gatewayd placeholder-assertion test.
- **Accept**: live configs load by name; `IsProduction()` is trustworthy (unblocks T-30's
  assertion and T-50's gate); pushd live boots fail-fast without `serverIds`.

---

## P3 — Feature-gated and operational workstreams

### T-60 IAP purchase pipeline (LD-1 + prerequisites LD-4, LD-9; T-10/T-19 already in P0) — L, own workstream
The verifiers (`apple/google/onestore/galaxystore.ValidateReceipt`,
`admob.FetchAdMobTransactionInfo`) have **zero callers**; there is no purchase endpoint, no
idempotency table, no credit path, no audit log. Design skeleton (settled decisions):
1. **Prerequisite bug fixes** (before any route calls them):
   - LD-4 Apple refund loop: `isCanceled` is overwritten per iteration (only the LAST
     refund-history group counts) and is never matched to the transaction under validation.
     Fix: accumulate with OR AND match `t.TransactionID == transactionId`. Harden the
     prod→sandbox fallback: in production either disable it or record `env=sandbox` on the
     purchase row + flag in the audit log.
   - LD-9 admob: no SSV signature verification, no replay guard — decide the trust model
     (internal mediation service behind mTLS/shared secret, or implement real AdMob SSV
     with Google's public keys + consumed-transaction table).
2. **Schema** (new migration + `/db-schema-update`): `purchases` table —
   `id BIGINT AI PK`, `account_id`, `user_id`, `store VARCHAR(16)`, `product_id`,
   `transaction_id VARCHAR(255)`, `env VARCHAR(16)`, `state TINYINT` (0 credited,
   1 refunded), timestamps, **UNIQUE KEY (store, transaction_id)**. Add `purchases` to the
   RDB lock-order list (position: right after `accounts`).
3. **Endpoint** `/shop/buy` (or `/iap/verify`) following the API Coding Flow: validate
   packet → session → `ValidateReceipt` → ONE tx { INSERT purchases (UNIQUE = the
   replay/double-credit guard, global across accounts) + credit items via the existing
   witem diff flow } → mirror store → GetItem hook → respond. UNIQUE conflict → "already
   processed", no re-credit. Sandbox receipt on prod → reject unless dev account.
   Audit-log every attempt (account, product, txn id, store, env, result).
4. **Server notifications** (refund/chargeback reconciliation webhook) — required before
   real monetization; flips `purchases.state` and claws back/flags.
- **Tests**: replay (same txn twice → one credit), cross-account replay → reject,
  sandbox-on-prod → reject, refund ordering (LD-4 regression), UNIQUE-conflict-on-retry.

### T-61 facility placement validation (LR-3) — M now + CMS data dependency
- **Files**: new `wfacility.ValidatePlacement(store, item, posX, posY, dir)`, called from
  `route/facility/facility.go` `handleMove` (both Inventory→Placed and move/rotate branches).
- **Phase 1 (ship now, no new data)**: absolute coordinate cap (`0 ≤ pos <
  MaxHomesteadTiles` constant, documented as client-parity); per-user overlap at 1-tile
  granularity via the in-memory placed-facility map (exclude self by FacilityId; pure
  rotation and move-to-own-tile allowed). Reject with `CodeInvalidParam`.
- **Phase 2 (data dependency — request from the user, do not invent)**: grid bounds derived
  from `users.homestead_expansion_count` require a NEW CMS table (expansion → grid W×H);
  multi-tile footprints require a NEW per-facility footprint field. The server has neither
  today.
- **Tests**: `TestMove_RejectsOutOfBounds`, `_RejectsOverlap`, `_AllowsInPlaceRotate`,
  `_AllowsMoveToOwnTile`.

### T-62 account deletion / PII erasure (ARCH-11) — L, compliance blocker before public launch
`DeleteAccount` only sets `deleted_dt`; the endpoint is not even wired. Build the real
pipeline: erase/anonymize `apple_id`/`google_id`/`email`/`device_id`/nickname, cascade or
tombstone user-owned rows, define a retention window, expose the secure deleteAccount
endpoint. Coordinate with whatever stores logs/analytics PII (T-63 viewer included).

### T-63 observability substrate (ARCH-5, CM-23, LC-14, RM-8, RM-10) — L
No daemon serves `/metrics`; lobbyd's metrics config keys are dead; there is no slow-query
log. Build: `promhttp` listener per daemon on the already-configured `metrics.bindAddr`;
instrument request rate/latency/errors by route, CCU, store-cache hit ratio, wredis op
latency/errors + heartbeat-fail counter (feeds T-52), DB pool stats, sqflake clock-rollback
counter (T-50), realmd job last-run/last-error + server-list staleness age (RM-8). Add a
slow-query threshold log in `dbe.modifyWith`/`Query`. Secure the metrics-viewer app
(`go/metrics`): auth on `/retention` (it serves per-account PII with no auth today),
`InsecureSkipVerify=false`, retention policy for the on-disk cache.

### T-64 rate limiting / anti-abuse (ARCH-9, LR-7, LR-8, PD-9) — M
Per-IP and per-account token buckets (`golang.org/x/time/rate`) as websvc middleware on
auth + write routes; `/login/dev` additionally needs an attempt throttle (it is an
unthrottled bcrypt oracle that auto-creates accounts — verify `user.blockDevLogin=true` in
prod config, and consider splitting create from login); pushd `/chat/msg` per-session
send-rate bucket with a serr reject. Sizes via config.

### T-65 lobbyd misc hardening (small items) — S each
- **LR-11** nickname validation: rune-count vs `cms.NicknameMinLength/MaxLength`, reject
  control/zero-width/whitespace-only, always run the forbidden-name check (degrade
  gracefully when pushd is off).
- **LD-10** storage-gate bypass: in `ValidateOptionalDiff`, when the diff is net-positive
  on Goods and `store.Facility == nil`, force-load the facility store (witem→wdb import is
  layer-legal) instead of silently skipping the cap; keep the skip for net≤0; verify the
  account-creation default-grant path stays exempt.
- **LD-6** witem time math behind an injectable clock (`nowFn`, mirroring wfleet) — test
  determinism + skew hygiene.
- **LD-15** mail attachment resolution: WARN-log dropped entries (missing CMS row / parse
  failure) with mail id + item no; decide fail-vs-partial on unresolvable attachments
  (recommend fail the receive).
- **LD-16** `handleArrive` should reuse `item.GetOrComputePath` instead of a second
  `FindPath` so the anti-hack length and the client ETA are provably the same series.
- **LC-9/LC-11** aid: give `New()` a timeout (blocked channel today hangs login forever if
  the fetch goroutine dies), a retry budget in `generate()` with a loud failure, and a
  range-saturation metric.
- **LC-10** cvar reload: add range/sanity validation in `postLoadCvarFile`
  (`allocUsersPerServer > 0`, non-empty mult tables) — reject and keep last-good.
- **LR-13a** inbox cap at insert/resolve time (`EnsureMailbox`/`ResolvePendingMails`).
- **GW-16/LR-21** trim PII logging (IP/UA/nickname) on hot paths; sample `/endpoint/status`
  logs; remove the service name from public `/health` responses.
- **GW-19** parse the maintenance cron once at refresh, not per request.
- **ARCH-16** prod config lint: assert `profile.enabled==false`, `intentionalDelayMs==0`,
  pprof bound to localhost, dev `GET /` not registered, when `IsProduction()`.
- **ARCH-14** boot-assert the process TZ equals the expected zone (`Asia/Seoul`) in
  production (DSN `loc=Local` makes a UTC container silently shift every DATETIME).

### T-66 pushd hardening batch (PD-10..14, 16, 18, 19, 20) — M
- **PD-10**: length-check and text-filter the DECODED `clientMsg.Msg`, re-marshal a clean
  envelope for broadcast, and bound the raw `packet.Msg` size before unmarshal (today the
  filter runs over the JSON envelope and the broadcast stores the unchecked outer string).
- **PD-11**: `RegisterUserIfNotExists` must reject (or unregister-then-register) when the
  existing session's `userId` differs from the incoming one.
- **PD-12**: wrap hub `Shutdown` in `sync.Once`; signal blocked long-polls via a hub-wide
  done channel selected in `GetMessages` so shutdown does not wait out the 5s poll.
- **PD-13**: track joined channels on the session and remove only from those at logout
  (currently O(all channels) scan per unregister).
- **PD-14**: reap empty dynamic channels (grace period) — currently unbounded growth.
- **PD-16**: document the text filter as best-effort; optionally NFKC-normalize + strip
  zero-width before matching.
- **PD-18**: gate `/health` CCU exposure on the client-facing port.
- **PD-19**: dedupe system-broadcast replay for already-connected sessions re-joining the
  system channel.
- **PD-20**: pref write last-wins note — optional ETag/If-Match if client needs it.

### T-67 dbe explicit batch modes (CM-30) — S
Replace the `rows*2`/`/2` sentinel in `FBatch`/`FImmediate`/`fStmt` with an explicit
`mode` enum + `n int` (removes the `ModifyN(1)` exactly-one foot-gun); make `End()` error
on an empty batch in non-test paths (`EndSilently` stays lenient).

### T-68 realmd provider cancellation (RM-7) — S
Thread a `context.Context` through the server-list provider's injected `getServers`
(`wdb.GetServers` → `QueryContext`) and cancel it in `stop()`, so the documented
drain-before-close shutdown invariant actually holds when MySQL stalls.

---

## P4 — Deferred / dropped (with reasons)

| Item | Decision | Reason |
|---|---|---|
| ARCH-13 (extract `lobbyd/wdb` → `common/gamedb` for realmd) | **Defer post-launch** | Hygiene, not risk; realmd uses a 4-column read + pings. Revisit when realmd grows real jobs. |
| LC-6/LC-12 realmd `last_lobbyd_id` reclaim job | **Drop unless a reader appears** | Only the self-healing login CAS reads the column today (notifier uses `last_pushd_id`; GM kick is a stub). Add a code comment at `wdb/user_node.go` stating this contract. |
| PD-4 single-flight `/fetch` guard | **Optional** | Refuted as a launch defect; drain is mutex-guarded. |
| LC-8 session-map sharding | **Measure first** | Real ceiling, but shard only after a load test shows contention; pairs with T-63 metrics. |
| ARCH-19 multi-pushd `pickFirstLivePushd` broadcasts | **Defer** | Affects dormant callers only; convert to pub/sub fan-out before restoring them. |
| ARCH-15 per-cluster maintenance gate | **Defer** | All-or-nothing maintenance is acceptable until multi-cluster is real. |
| ARCH-20 logout tx | **Done by T-45** | Folded in. |
| CM-17 App Store cert pool | **Delete** | Dead code (`NewCertPool` has no production caller; the embedded pinned root is used). Remove `pool.go`, or fix the error-overwrite + add timeouts if kept. |
| CM-34 optional `*NoRow` nil derefs | **Doc + audit** | Add doc comments on optional FK fields; grep `route/`/`world/` for unguarded derefs. |
| CM-35 integration harness isolation (ports TOCTOU, shared dev DB cleanup) | **CI-infra task** | Run serially on a dedicated runner (current model is safe single-host); fix before parallelizing. |
| CM-37 proto codegen JSON tags | **Additive, post-launch** | Pins wire names against a client resolver change; not an active bug. |
| CM-38 misc (dead `snowflake` package → delete; zapper/app/config init races; crlf FileMode; IAP Retry-After read from request header) | **Opportunistic one-liners** | Bundle into nearby PRs. |
| Misspelled public APIs (`RunUntilSiganl`, `KvForClent`, `maintanence`) | **Rename with deprecation alias** | Cosmetic but public-surface; batch in a cleanup PR. |
| LD-11 fleet speed constant | **Track as coupling note** | Internally consistent today; when per-ship speed ships, update server+client atomically. |
| LD-12 global item RNG lock | **Do with unboxing feature** | Use the existing `NewItemDiffWithRng` per-request when random rewards ship. |
| LD-13 notifier best-effort delivery | **Accepted semantics** | Documented walking-skeleton behavior; revisit with multi-pushd. |
| Redis pub/sub durable delivery (Streams) for system broadcasts | **Separate decision** | At-most-once is acceptable for launch given resync-on-status; document (T-49 includes the doc). |

## Suggested execution order

1. **P0 batch** (T-01..T-23) — immediate, low risk, independent.
2. **T-30 secrets rotation** (operator-led, start now — rotation has lead time) and
   **T-56 config env loader** (unblocks `IsProduction()`-keyed guards in T-30/T-34/T-50).
3. **T-31 internal auth**, **T-34 mig guards**, **T-40/T-41 pushd races**, **T-44 session
   unification** — the highest-impact safety items.
4. **T-45..T-55** in any order (T-51 needs T-48/T-49 only loosely; T-47 must coordinate
   with the client team; T-46 is independent).
5. **P3 workstreams** as their features approach: T-32/T-35 before social/email login,
   T-60 before monetization, T-61 phase 1 anytime, T-62 before public launch, T-63/T-64
   strongly advised pre-launch.

## Cross-team / non-code dependencies

- **Client (Unity)**: T-47 requires the client to treat HTTP 500 / `HandleServerError` as a
  retryable transient. Do not deploy server-side alone.
- **CMS data (user-authored)**: T-61 phase 2 needs an expansion→grid-size table and
  per-facility footprints. Surface as a data request.
- **Ops**: secret rotation + git history scrub (T-30); Redis AUTH/TLS rollout (T-30);
  NTP enforcement note (T-49 reduces but does not remove clock sensitivity); edge TLS
  termination documented + asserted (covered by T-31's internal auth + a config lint for
  `https` static URLs); MySQL HA/backup/restore runbook (the non-code half of ARCH-3);
  deploy runbook must set `GORUN_ENV=<named env>` per T-56.
- **Legal/compliance**: T-62 retention window and erasure scope.
