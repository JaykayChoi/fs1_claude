---
paths:
  - go/**/*_test.go
  - go/integration/**/*.go
  - go/botm/kaiju/**/*.go
---

# Go Server Test Policy

> **Mirror**: `docs/.claude/rules/GO_TEST_POLICY.html` (Korean walk-through). Both files MUST be updated together — see §7 cleanup markers for the convention.

Shared rules for all Go server tests (in-process unit/integration + multi-process integration + load). Violating these invariants causes silent data pollution, schema drift, or false-pass invariants in production-facing code.

## 1. Bot boot/teardown — `prepareDevToPlay` + `removeKaijuFromDb` split pattern

Both in-process tests (`go/lobbyd/*_test.go`) and integration tests (`go/integration/*_test.go`) follow this pattern:

```go
// in-process
k, err := prepareDevToPlay()
if err != nil { t.Fatalf(...) }
defer removeKaijuFromDb(k)

// integration
k, err := harness.PrepareDevToPlay(lobbydBaseURL)
if err != nil { t.Fatalf(...) }
defer harness.RemoveKaijuFromDb(k)
```

**Why split?** To preserve the `defer` pattern. If boot and teardown are merged into one helper, `defer cleanup` is impossible — a test that fails mid-flow leaks state and the next test races against stale rows. Keeping them separated is the canonical shape.

## 2. `kaiju.ReqStatus()` single-truth invariant

The status sequence a bot runs after login lives entirely inside **`kaiju.go:ReqStatus()`**. It mirrors the client's `FS1/Assets/Scripts/Network/PostLoginGameStateLoader.cs` one-to-one.

**Procedure to add a new status** (example: `MailStatus`):
1. Define the packet type in `c2l/l2c` (via codegen).
2. Create `go/botm/kaiju/mail.go` with `func (this *FKaiju) ReqMailStatus()` and `func (this *FKaiju) onMailStatus()` (mirror the pattern in `facility.go` / `crew.go`).
3. **Append one line to `ReqStatus()` in `kaiju.go`**:
   ```go
   this.ReqMailStatus()
   if this.GetLastErr() != nil { return }
   ```
4. Every caller — in-process `prepareDevToPlay`, integration `harness.PrepareDevToPlay`, and load test bots — picks it up **automatically**. No registry or list updates needed.

Violation: a new status is called by some bots but not others, leading to inconsistent verification surface.

## 3. DB schema change → cleanup helper update invariant

When a new table with a foreign key to `users` or `accounts` is added, update both:

**(a) `go/lobbyd/wdb_test.go::removeTestAccount`** — cleanup for in-process tests
```go
wdb.GetDbe().Modify("DELETE FROM <new_table> WHERE user_id = ?", userId)
```

**(b) `go/integration/harness/cleanup.go::deleteTestRows`** — cleanup for integration / load tests. Append a line to `byUserId` or `byAccountId`. The `// FS1-CLEANUP:` marker guards this section.

**Checklist when changing schema**:
1. Update the MySQL schema (via codegen or migration).
2. Update both cleanup functions (a + b).
3. Run an integration test once and verify no orphan rows are left in the new table (`SELECT COUNT(*) FROM <new_table>` returns 0 after `run.ps1`).

Violation: rows in the new table are never cleaned, so the dev DB slowly bloats and eventually collides.

## 4. wredis schema change → cleanup helper update invariant

Adding a new wredis key prefix (e.g. `chat:guild:`, `notify:user:`, or other user-scoped keys):

- Update **`go/integration/harness/cleanup.go::cleanupRedis`** — add to the `patterns` slice.
- It scans by prefix with `SCAN` and `DEL`s. Operationally safe: integration tests run against the dev `localhost:6379` Redis only, gated by the `integration` build tag.

Cleanup targets are the `patterns` slice itself (`FS1-CLEANUP` marker) — self-maintaining, do not re-enumerate here.

## 5. Integration vs in-process test separation

| | In-process | Integration |
|---|---|---|
| Build tag | (none) | `//go:build integration` |
| Server | `httptest.NewRecorder` (`fTestHttpClient`) | Child processes via `go/integration/harness/` |
| Binaries | 1 (test process initializes lobbyd directly) | 4 binaries (lobbyd/pushd/gatewayd/realmd) built to the fixed `go/integration/.bin/` directory |
| Account prefix | random alphabet | `harness.IntegrationAccountPrefix` = `"it-"` (cleanup matches on it) |
| Cleanup | `removeKaijuFromDb` | `defer harness.RemoveKaijuFromDb(k)` + auto `MustCleanupTestData` (on start) |
| `t.Parallel()` | OK when the test does not mutate package globals | **Forbidden** — wredis singleton and dev DB/Redis are shared |
| Runner | `go test ./lobbyd/...` | `go/integration/run.ps1` or `run.sh` |

### Cross-suite mutual exclusion — the two suites MUST NOT run concurrently

Never run the in-process suite (`go test ./lobbyd/...`) and the integration suite
(`go/integration/run.ps1`) at the same time — including launching one in the background
while the other runs. Both target the SAME local dev MySQL + Redis, and each corrupts the
other mid-flight:

- The integration harness (`harness.New`) runs `MustCleanupTestData` at START, flushing
  the shared Redis trade/town key families (the `patterns` slice in
  `harness/cleanup.go`). An in-process trade/cargo test that read the live 시세 seam
  (`serverBuyTotal`) a moment earlier then reaches the handler AFTER the wipe → spurious
  `TradePriceChanged` failures.
- The reverse holds too: in-process bots move the shared 시세/이벤트 state (every buy
  fires ApplyImpact), so integration scenarios asserting trade/event values (the
  j-series) fail while the in-process suite runs.

The same exclusion applies to ANY other concurrent consumer of the dev MySQL/Redis (a
second `go test ./lobbyd/...`, a manually spawned lobbyd/realmd against localhost). The
Unity editor localbackend runners are exempt — they use per-user SQLite, not the dev
DB/Redis.

## 6. Load test authoring — multi-instance harness + bot fleet

Location: `go/integration/` (build tag `integration`; ENV gate for nightly/on-demand). Shaped as an N-bot fleet.

**One bot = one goroutine**:
1. `harness.PrepareDevToPlay(lobbydURL)` — `zapper.InitForTest` + `DevLogin` + `RegisterNickname` + `ReqStatus`.
2. (optional) `kaiju.ReqRegisterChat()` — register the chat channel with pushd.
3. `defer harness.RemoveKaijuFromDb(k)`.

**Multi-instance harness**:
- `harness.SpawnCluster(t, h, FClusterSpec{Gateways: K, Lobbyds: N, Pushds: M})` — spawns `K` gatewayds, `N` lobbyds, `M` pushds, plus one realmd.
- Each bot picks a lobbyd URL via gatewayd `/endpoint/status` (P2C distribution).

**Measurement**: stdout summary (success/fail counts, p50/p99 latency). Gated by `INTEGRATION_NIGHTLY=1` (or `LOAD_TEST=1`) so a default `go test` invocation does not pay the cost.

## 7. Cleanup marker convention

Mark code sites with the following comments so future schema/registry changes are not missed:

- **`// FS1-CLEANUP:`** — this line/function/list must be updated together when schema or registry changes.
- **`// FS1-LOADTEST:`** — call sites used by load test bots. Must be updated together with new status / API additions.

Grep to discover them:
```bash
grep -rn "FS1-CLEANUP\|FS1-LOADTEST" go/
```

## 8. Pre-existing test code — do not modify (restoration policy)

The existing `prepareDevToPlay` / `removeKaijuFromDb` helpers in `go/lobbyd/*_test.go` are the canonical, battle-tested pattern. Wrapping the same idea for the integration environment (`harness/bot.go`) is fine, but **do not modify the originals** — they are called from dozens of in-process tests, so changes carry regression risk.

A new status only needs `kaiju.ReqStatus()` to be updated (the single-truth invariant); the original helpers automatically pick it up.
