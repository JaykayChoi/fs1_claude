# Integration Tests — Multi-Node E2E

Subprocess-based end-to-end tests that spawn real `lobbyd` / `pushd` / `gatewayd` / `realmd` binaries against real Redis + MySQL, then drive bots through them to verify distributed correctness.

Tests live under build tag `integration` so they do NOT run as part of `go test ./...`.

## Running

**Recommended (fixed-path test binary)** — Windows 방화벽이 매번 prompt 띄우는 걸 회피하려면 `run.ps1` / `run.sh` 사용. 자식 server binary 와 test binary 둘 다 `.bin/` 에 고정 경로로 빌드되므로 한 번 방화벽 허용하면 다음부터 조용.

```powershell
# Windows
go\integration\run.ps1
go\integration\run.ps1 -Run TestA1 -V
```

```bash
# Linux/macOS
go/integration/run.sh
go/integration/run.sh -run TestA1 -v
```

**Direct (편의용 — Windows 면 매번 방화벽 prompt)**:
```bash
go test -tags integration -count=1 -v ./go/integration/...
```

## Prerequisites

- **Docker** with `tools/docker/docker-compose.yml` running (Redis @ 6379, MySQL @ 3306).
- **MySQL schema** initialized for the integration test DB (the harness validates connectivity; schema migration is currently a manual prerequisite — see `go/mig/`).
- **Free TCP ports** in the range used by the test (default base 19000+).
- **Go toolchain** — binaries are built into a temp directory at test start.

The harness asserts both prerequisites at start. If either is missing, the test fails fast with a clear error rather than hanging.

## Layout

| Path | Role |
|---|---|
| `harness/binary.go` | Builds the 4 server binaries into a temp dir once per test run. |
| `harness/prereq.go` | Checks Redis + MySQL reachability before any test starts. |
| `harness/process.go` | Spawns a binary with env overrides, captures stdout/stderr, waits for HTTP readiness, kills cleanly on teardown. |
| `harness/ports.go` | Allocates unique TCP ports per binary so multiple instances don't collide. |
| `a1_smoke_test.go` | Scenario A1 — full stack boots, one bot completes a round trip. |
| `*_test.go` (future) | A2, B1, C1, E1, etc. per `.omc/plans/integration-tests.md`. |

## Environment overrides

Each binary reads its config from `./config/default.yml` (cwd) and merges env vars matching its `EnvPrefix`:

| Binary | Prefix | Example override |
|---|---|---|
| lobbyd | `LD_` | `LD_USER_BINDADDR=":19101"`, `LD_SQFLAKE_NODEID=1` |
| pushd | `PD_` | `PD_CHAT_BINDADDR=":19201"`, `PD_NOTIFY_BINDADDR=":19211"`, `PD_SQFLAKE_NODEID=1` |
| gatewayd | `GW_` | `GW_BINDADDR=":19301"` |
| realmd | `RM_` | `RM_BINDADDR=":19401"` |

Viper translates `.` in keys to `_` in env vars, so `chat.bindAddr` becomes `PD_CHAT_BINDADDR`.

## Adding a new scenario

1. Add a `<scenario>_test.go` under `go/integration/` with `//go:build integration` at the top.
2. Use `harness.New(t)` to get a fresh harness; defer `h.Teardown()`.
3. Spawn the binaries you need; allocate ports via `h.NextPort()`.
4. Drive bots via `botm/kaiju`.
5. Assert via HTTP calls, direct Redis queries (`wredis.ListLive`), direct MySQL queries.

Scenarios are tracked in `.omc/plans/integration-tests.md`.
