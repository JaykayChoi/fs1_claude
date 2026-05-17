# Operations Runbook — FS1 Server Cluster

Incident response procedures for the multi-lobbyd / multi-pushd / realmd / gatewayd deployment.

Each scenario follows the same shape:
- **Detection** — the signal that surfaces the problem
- **Triage** — what to check first
- **Mitigation** — how to restore service
- **Escalation** — when to wake a human owner

Scope: a single-region cluster with N lobbyd + M pushd + 1 realmd + K gatewayd nodes, backed by one Redis (Sentinel HA pending, see `TODO.md` Pre-Launch). Metrics named in this doc are the target observability surface from `TODO.md` "Observability"; while that work is incomplete, fall back to structured logs from `zapper` (JSON, fields `AccountId`/`ServerId`/`NodeId`/`Reason`).

---

## 1. Redis outage

The most catastrophic single point of failure today. Service discovery (`wredis.ListLive`/`GetNodeInfo`), kick Pub/Sub, heartbeat registry, and broadcast Pub/Sub all depend on Redis.

**Detection**
- `wredis_heartbeat_failures_total{service_type}` rising across every binary simultaneously
- gatewayd `/endpoint/status` returns static fallback URL (no live `lobbyd` entries)
- realmd `/readyz` returns 503 (wredis.Ping fails)
- lobbyd/pushd logs: `wredis SCAN`, `wredis HGETALL`, `wredis HSet` errors with `connection refused` / `i/o timeout`

**Triage**
1. Hit Redis directly: `redis-cli -h <addr> PING`. If `PONG` → network-partition class; if no reply → process down.
2. Check Redis container/service status on its host.
3. Inspect Redis memory and persistence: `INFO memory`, `INFO persistence`. OOM kills look like a clean exit; AOF corruption looks like start-loop.

**Mitigation**
- **Brief outage (<RegistryTTL ≈ heartbeat window)**: last-known-good cache (`common/wredis/last_known_good.go`) absorbs the gap — `ListLive`/`GetNodeInfo` keep returning the most recent successful response. No operator action needed.
- **Sustained outage**: clients keep hitting static fallback URL (single lobbyd). Throughput degrades, dup-login detection stops (cross-node kick relies on Pub/Sub). Restart Redis; once `PING` succeeds, lobbyd/pushd heartbeats refresh within one cycle.
- **lobbyd `HeartbeatFailThreshold` reached**: lobbyd self-shutdowns (graceful, drains sessions). Restart it after Redis recovers. pushd has `HeartbeatFailThreshold=0` (opt-out) by design — it does **not** self-shutdown.

**Escalation**
- If Redis is down >5 minutes, page the infra owner.
- Plan the Sentinel HA roll-out from `TODO.md` Pre-Launch — single-Redis is a known launch blocker.

---

## 2. lobbyd crash

**Detection**
- `lobbyd_session_count{nodeId=N}` drops to 0 abruptly
- gatewayd P2C distribution shifts (other lobbyd nodes pick up traffic)
- Sessions on the crashed node disappear from Redis after `RegistryTTL`
- realmd settles `users.last_lobbyd_id = N` rows back to 0 within one cleanup cycle (see realmd logs `Cleanup completed`)

**Triage**
1. Pull the lobbyd stderr/stdout log file. zapper logs to `./log/lobbyd-YYYY-MM-DD-HH.log`.
2. Look for panic stack, OOM-killer kernel message (`dmesg | tail`), or graceful self-shutdown trigger from `gWredisFailWatchStop`.
3. Confirm Redis is healthy (a Redis outage will cascade — handle that first, not the lobbyd crash).

**Mitigation**
- Restart lobbyd. It re-registers with Redis on boot and resumes serving.
- Active users on the dead node experience session loss; client `SessionRecoveryManager` re-logs them in and gateway P2C routes to a survivor.
- Verify `last_lobbyd_id` for the dead node clears within ~5 minutes — if not, realmd is failing (see §4).

**Escalation**
- Repeated crashes (>2 in 1 hour) on the same binary version: pull stack trace, page the server owner, consider rolling back the deploy.

---

## 3. pushd crash

**Detection**
- `pushd_session_count{nodeId=N}` drops to 0
- gatewayd `/endpoint/status` no longer returns the dead pushd's URL
- Affected users observe long-poll close on `/chat/fetch` — Unity `StatusClient` should publish `FGatewayStatusFailedEvent`, then re-query `/endpoint/status` and reconnect to a survivor

**Triage**
1. Pull pushd log. Same shape as lobbyd.
2. Confirm `serverIds` config matches the operational plan (Step 4 pre-launch guard panics on missing `serverIds` in production — see `pushd/config/*.yml`).
3. Check if the crash correlates with a notifier broadcast spike (large `SendItemBroadcasting` payload).

**Mitigation**
- Restart pushd. It re-registers and re-subscribes to its `serverIds` channels.
- Users on the dead pushd are routed to a survivor at next `/endpoint/status` poll. Long-poll `/chat/fetch` resumes; in-flight messages on the dead node are lost — Pub/Sub has no replay (this is a known limitation; chat messages are best-effort by design).

**Escalation**
- If multiple pushd nodes crash in a window: suspect a Redis Pub/Sub overload or a malformed broadcast payload. Page the server owner.
- Verify `serverIds` rosters across all surviving pushd nodes cover the affected `cms.FServerId` — if a server has zero pushd subscribers, all `system:server:{N}` and `chat:global:server:{N}` traffic for it silently drops.

---

## 4. realmd crash

realmd is single-instance by design (Step A-full atomic Lua eviction). It cleans up stale lobbyd/pushd entries and `users.last_lobbyd_id`/`last_pushd_id` rows.

**Detection**
- `realmd_last_run_unix` stops advancing; alert fires when >5 minutes stale
- Stale registry entries accumulate: `redis-cli KEYS 'live:lobbyd:*'` shows nodes whose lobbyd binary is no longer running
- Dup-login detection fails on rapid re-login because `users.last_lobbyd_id` points at a dead node

**Triage**
1. Pull realmd log. Look for the last successful `ProcessTimeout` cycle and the error after it.
2. realmd `/readyz` — 503 means wredis or wdb Ping failed.
3. If wdb Ping fails: the DB is the upstream problem, see §5.

**Mitigation**
- Restart realmd. It picks up cleanup on next cycle (default `CleanupPeriodSec`).
- After restart, manually verify orphaned rows clear within 2 cycles. If not, escalate.

**Escalation**
- realmd downtime >15 minutes meaningfully degrades correctness (dup-kick can mis-target, `pickPushdForUser` sticky logic gets confused). Page on threshold.
- Active-passive HA for realmd is a known gap; document the manual failover plan once a second instance is provisioned.

---

## 5. DB pool exhaustion

**Detection**
- `wdb_pool_waits_total` rising sharply
- `wdb_pool_in_use` pinned near `maxOpenConns`
- Lobbyd request latency p99 climbs across endpoints simultaneously
- realmd `/readyz` returns 503 if wdb.Ping itself can't acquire a connection

**Triage**
1. Identify slow queries — MySQL `SHOW FULL PROCESSLIST` for long-running statements.
2. Check `gconf.WdbConfig.MaxOpenConns` per binary (lobbyd typically 64). Multiply by lobbyd count — that's the cluster-wide ceiling. Compare against MySQL `max_connections`.
3. Look for migration in progress — a long-running `ALTER TABLE` holds metadata locks and starves the pool.

**Mitigation**
- **Slow query** → kill the offending session in MySQL, add an index, deploy a fix.
- **Capacity** → bump `maxOpenConns` per lobbyd, or scale out lobbyd horizontally. Watch MySQL ceiling — bumping lobbyd-side without raising MySQL `max_connections` just shifts the bottleneck.
- **Stuck migration** → see `TODO.md` "Migration deployment hint" — production migrations should use `ALGORITHM=INPLACE, LOCK=NONE` or `pt-online-schema-change`.

**Escalation**
- If `wdb_pool_waits_total` stays elevated >10 min with no obvious slow query, page the DB owner. Consider load shedding (refuse new logins on gatewayd) before MySQL becomes the cascading failure.

---

## 6. Gatewayd P2C imbalance

**Detection**
- Alert: `max(ccu) - min(ccu) > 30%` across live lobbyd nodes, sustained 5 minutes
- `gatewayd_p2c_pick_total{lobbyd_node}` distribution skewed
- One lobbyd node consistently hotter than peers

**Triage**
1. Confirm `ListLive` is returning all expected lobbyd nodes — a missing node makes the rest look balanced relative to a smaller set.
2. Check Redis registry: `redis-cli HGETALL live:lobbyd:N` for each node. A node with stale `lastHeartbeat` is "dead" from P2C's view even if running.
3. Verify all lobbyd nodes are publishing `ccu` correctly (`wredis.Register` heartbeat fn).

**Mitigation**
- **Stale heartbeat**: the offending lobbyd's heartbeat goroutine is stuck. Restart it.
- **Roster mismatch**: a node mis-configured with the wrong `sqflake.nodeId` may double-register at a different slot. Audit `gconf.SqflakeNodeId` per node.
- **Genuine load skew during low CCU**: with only a few dozen users, two-choice randomness is high-variance. Wait for CCU to grow and re-measure; do not over-correct.

**Escalation**
- Persistent imbalance with healthy heartbeats and correct nodeIds is a P2C algorithm bug. File an issue, page the server owner.

---

## 7. Dup-kick storm

A "dup-kick storm" = the dup-login confirmation rate spikes well above the steady-state baseline, indicating either a misbehaving client (reconnecting in a loop) or a cross-node detection bug.

**Detection**
- Alert: `lobbyd_dup_login_total{result="confirmed"}` spike outside normal baseline
- Logs filled with `KickPrevLobbydAndWait` / `handleKickMessage` activity
- Affected user accounts cycle in/out of sessions rapidly

**Triage**
1. Aggregate the spike by `AccountId` (field is structured-log-standardized — see `TODO.md` "Observability"). If concentrated on a few accounts → likely client reconnect loop. If spread across many → cross-node detection issue.
2. For concentrated case: inspect that user's Unity client logs. `SessionRecoveryManager` mis-firing on transient 5xx? Re-login loop from a stuck UI state? `BeginExternalLogin`/`EndExternalLogin` flag not unset?
3. For spread case: verify `FKickReq.TargetNode` is populated correctly (kick acks targeting old nodes after a restart should be ignored by the `// FS1-G1:` receiver-guard logic).

**Mitigation**
- **Concentrated**: ban the misbehaving session at the gatewayd level (rate limit per `AccountId` once that lands — see `TODO.md` Network Security).
- **Spread**: roll back the most recent lobbyd deploy if the spike correlates with the deploy timestamp.
- **Storm during deploy**: dup-kick spike during a rolling restart is expected (sessions migrating to new nodes). Suppress the alert during deploy windows.

**Escalation**
- If `result="timeout"` rate also spikes: kick ack delivery is degraded — suspect Redis Pub/Sub backlog. See §1.
- If a single account exhausts the kick nonce space (impossibly fast reconnect): suspect a malformed client or attack. Page the security owner.

---

## Appendix A. Standard log field names

All scalability-related lines use these field names (see `TODO.md` "Structured log field-name standardization"). Use them in Loki/Grafana queries:

| Field | Meaning |
|---|---|
| `AccountId` | The DB account/user identity |
| `ServerId` | The `cms.FServerId` shard the user is on |
| `NodeId` | The `gconf.SqflakeNodeId` of the binary emitting the log |
| `Reason` | Free-text reason for transitions (register, kick, evict, etc.) |

## Appendix B. Health endpoints

- `realmd /readyz` — wredis.Ping + wdb.Ping, 500ms timeout. Returns 200 only when both pass.
- Other binaries currently expose simpler `/health`. A deep readiness probe equivalent to realmd's `/readyz` is a tracked TODO for lobbyd/pushd/gatewayd.

## Appendix C. What lives in code vs. here

This document captures **operational response**. Code-level invariants (kick ack nonce design, eviction Lua atomicity, lobbyd locking order, etc.) live next to the code they describe — read the comments in `go/common/wredis/`, `go/lobbyd/session/`, `go/realmd/` first when investigating root cause.
