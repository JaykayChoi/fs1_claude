---
paths:
  - "go/integration/**"
---

# Integration Tests — Multi-Node E2E

Subprocess-based end-to-end tests that spawn real `lobbyd` / `pushd` / `gatewayd` / `realmd` binaries against real Redis + MySQL, then drive bots through them to verify distributed correctness.

Tests live under build tag `integration` so they do NOT run as part of `go test ./...`.

## Running

**ALWAYS run integration tests through the `run.ps1` / `run.sh` wrapper — never `go test -tags integration`
directly.** This applies to AI agents too: do not invoke `go test -tags integration ...` from the Bash
tool. The wrapper builds the test binary to a FIXED path (`go/integration/.bin/integration.test.exe`) and
the harness builds the four server binaries into the same `.bin/`, so a **one-time** Windows-firewall allow
covers every subsequent run (firewall rules are keyed by path, so they survive rebuilds). Calling `go test
-tags integration` directly builds the test binary to a NEW `%TEMP%\go-buildXXX\...` path every invocation,
which re-triggers the firewall prompt **on every run** — forcing the user to click "allow" each time.

```powershell
# Windows
go\integration\run.ps1                 # all scenarios
go\integration\run.ps1 -Run TestA1 -V  # one scenario (regex), verbose
```

```bash
# Linux / macOS
go/integration/run.sh
go/integration/run.sh -run TestA1 -v
```

From within a Claude session you can run it via the `!` prefix, e.g. `! go\integration\run.ps1 -Run TestJ1`.

**Never run this suite while the in-process suite (`go test ./lobbyd/...`) is running** — they share the
dev MySQL/Redis and corrupt each other's state; the mechanism and full exclusion rule live in
`GO_TEST_POLICY.md` §5 (Cross-suite mutual exclusion).

**Do NOT use `go test -tags integration ... ./go/integration/...` directly** — it re-prompts the firewall
every run (temp-path test binary). The only sanctioned exception is **compile-only** verification, which
builds no listening binary and never prompts: `go vet -tags integration ./integration/...` (or
`go test -tags integration -c -o ./integration/.bin/integration.test.exe ./integration/` to build to the
fixed path without running).

## Prerequisites

- **Docker** with `tools/docker/docker-compose.yml` running (Redis @ 6379, MySQL @ 3306).
- **MySQL schema** initialized for the integration test DB. The harness validates connectivity at start, but schema migration is a manual prerequisite — see `go/mig/`.
- **Free TCP ports** in the 19000+ range used by the harness.
- **Go toolchain** — server binaries are built once into `go/integration/.bin/` per `go test` invocation (incremental — no rebuild when sources are unchanged).

If either Redis or MySQL is unreachable, the harness fails fast with a clear error instead of hanging.

## Layout

| Path | Role |
|---|---|
| `harness/binary.go` | Builds the four server binaries into `go/integration/.bin/` (fixed path so the firewall allow rule survives across runs). |
| `harness/prereq.go` | Pings Redis + MySQL before any test starts. |
| `harness/process.go` | Spawns a binary with env overrides, captures stdout/stderr, waits for HTTP readiness, kills (graceful or `KillNow`) on teardown. |
| `harness/ports.go` | Allocates unique TCP ports in the 19000+ range so multiple instances don't collide. |
| `harness/kill_unix.go` / `kill_windows.go` | OS-specific graceful kill (Unix: SIGTERM → grace → SIGKILL; Windows: TerminateProcess — see godoc for the divergence). |
| `harness/cleanup.go` | `CleanupTestData()` — deletes `dev_account` rows whose name starts with `IntegrationAccountPrefix` (`it-`) and flushes the Redis keys matched by its `patterns` slice (`FS1-CLEANUP` marker — self-maintaining, see that slice for the current key set). Called automatically by `harness.New(t)`. |
| `a1_smoke_test.go` | Scenario A1 — full stack boots, one bot completes a `/devLogin → /verify` round trip. |
| `a2_multi_instance_test.go` | Scenario A2 — three lobbyd + two pushd register with distinct nodeIds; verifies dual registration (`pushd` + `pushd-notify`). |
| `c1_dup_kick_test.go` | Scenario C1 — same account logs in to two lobbyd nodes; first session is kicked, `users.last_lobbyd_id` migrates. |
| `e1_lobbyd_crash_test.go` | Scenario E1 — lobbyd is `KillNow`'d; the bot re-logs into the surviving lobbyd, ownership migrates via timeout-then-claim. |
| `db_helper_test.go` | `queryLastLobbydId(t, account)` — direct MySQL probe used by scenario assertions. |
| `run.ps1` / `run.sh` | Test runner wrappers — build the test binary into `.bin/integration.test[.exe]` and execute it. |
| `.bin/` | Build output directory (git-ignored). Contains all five binaries plus the test binary. |

Catalog of additional scenarios is tracked in `.omc/plans/integration-tests.md`.

## Environment overrides

Each binary reads its config from `./config/default.yml` (relative to its cwd) and merges environment variables matching its viper prefix. Viper translates `.` in config keys to `_` in env vars, and uppercases the result.

| Binary | Prefix | Example overrides |
|---|---|---|
| lobbyd | `LD_` | `LD_USER_BINDADDR=:19101`, `LD_SQFLAKE_NODEID=1` |
| pushd | `PD_` | `PD_CHAT_BINDADDR=:19201`, `PD_NOTIFY_BINDADDR=:19211`, `PD_PREFERENCE_BINDADDR=:19221`, `PD_SQFLAKE_NODEID=10` |
| gatewayd | `GW_` | `GW_USER_BINDADDR=:19301` (the `/endpoint/status` route lives on the user service) |
| realmd | `RM_` | `RM_ADMIN_BINDADDR=:19401` |

## Adding a new scenario

1. Create `<scenario>_test.go` under `go/integration/` with `//go:build integration` at the top.
2. `h := harness.New(t); defer h.Teardown()` — `New` runs the prereq pings, ensures the binaries are built, and clears any leftover test data from a previous run.
3. Allocate ports via `harness.NextPort()` and spawn each binary you need with `h.Spawn(name, bin, env, readyURL, timeout)`.
4. Drive bots via `botm/kaiju`. Set `gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}` before the first kaiju call so the app version check passes.
5. Use `harness.IntegrationAccountPrefix + random.Alphabet(6)` for any account name — that prefix is what the auto-cleanup recognises.
6. Assert via HTTP calls, direct Redis queries (`wredis.ListLive`), or direct MySQL queries (see `db_helper_test.go`).

For destructive scenarios (crash failover), use `process.KillNow()` to skip the graceful shutdown hook — that ensures the server's wredis entry stays around with a stale `lastHeartbeat`, which is the realistic crash state.
