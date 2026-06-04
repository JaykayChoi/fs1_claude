# FS1 Distributed Session Management — External Review Packet

> Self-contained request for external/expert review. FS1 is a Go game server
> reimplementing distributed session logic modeled on **UWO** (a long-lived,
> production-proven Node.js MMO server). We deliberately diverged from UWO in a
> few places and want to know whether those divergences are sound. Concrete
> questions are in §7.

---

## 1. System context

**Processes** (each is a separate binary; multiple instances of lobbyd/pushd run):

| Process | Role |
|---|---|
| `gatewayd` | Client entry; hands out a lobbyd URL (P2C load distribution). |
| `lobbyd` | Main game server. **Login happens here** (no separate auth server). Holds the authoritative in-memory game session. |
| `pushd` | Separate push/chat delivery service (long-poll fetch). |
| `realmd` | Scheduled jobs + ops/admin. |

**Shared infra:** Redis (pub/sub + a node "liveness registry"), MySQL.

**Product model (same as UWO):** one account plays **one server at a time**
(single-session-online). An account may own characters on multiple servers, but
only one is online. In FS1 this is enforced by an account-level pin
`accounts.last_login_server_id`; cross-server switch (`changeServer`) is currently
**dormant** (commented out).

**Lineage:** UWO = Node.js reference. FS1 was forked from an earlier Go project
("japchae") and its distributed pieces were re-modeled on UWO. So when we say
"UWO does X", that is the proven reference design we are comparing against.

---

## 2. Subsystem A — Duplicate-login kick (cross-lobbyd)

When the same account logs in on a second lobbyd, the previous session must be
retired. FS1 uses a per-node Redis pub/sub channel + an in-memory waiter map.

### 2.1 Protocol (FS1)

```
Flow (B kicks A's prev session):
 1. User X logged in on A → users.last_lobbyd_id = A. (A subscribes lobbyd:kick:{A})
 2. Same user logs in on B → CAS finds prev = A.
 3. B registers a waiter in pendingKicks[accountId] (before publishing — ack race).
 4. B publishes a `req` to A's channel lobbyd:kick:{A} via PublishCount.
    If subscriber count == 0 (A dead / not subscribed) → short-circuit, no wait.
 5. A receives (point-to-point) → if it holds the session: Kickout; if not: nothing.
    EITHER WAY A publishes an `ack` to the requester's channel lobbyd:kick:{B}.
    (The only exception: Kickout *failure* suppresses the ack → requester times out.)
 6. B receives the ack on its own channel → wakes pendingKicks[accountId].
 7. Ack never arrives (prev dead → step 4 short-circuit, or Kickout failed) → 3s
    timeout, then proceed anyway; prev session is reaped by its idle timer.
```

Channel key carries **only the node id** (`lobbyd:kick:{nodeId}`); the `accountId`
travels in the payload and is routed *inside* the node via an in-memory map. This
keeps subscriptions O(nodes), not O(accounts).

### 2.2 Code — `go/lobbyd/session/kick_subscriber.go`

```go
const (
	kickTypeReq = "req"
	kickTypeAck = "ack"
)

// Unified payload on the per-node channel. Channel key has only the node id;
// accountId is here; in-node routing is via the in-memory map.
type FKickMsg struct {
	Type      string `json:"type"`             // kickTypeReq | kickTypeAck
	AccountId int64  `json:"accountId"`        // target account
	FromNode  int    `json:"fromNode"`         // req: requester (= where to ack) / ack: handler
	Reason    string `json:"reason,omitempty"` // req only
}

// pendingKicks — ack waiters for kicks THIS node issued. accountId → signal chan.
//
// LOAD-BEARING INVARIANT — why accountId keying is correct:
//   "an account has at most ONE online game session at a time."
// FS1 and UWO are both single-server-online. In FS1 this holds because login
// always targets the account-level pin accounts.last_login_server_id (so the
// active (account, server) row is unique), the single row's dup-login CAS kicks
// the prev owner, and the session manager rejects a 2nd session per account.
// (UWO keys the kick by userId only because userId is its lobbyd's runtime
// session handle — a session = a character; the single-session rule is enforced
// upstream at the account level, a_accounts.lastUserId.)
//
// ⚠ CAVEAT: this depends on the account always logging into the same server
// (changeServer dormant). Enabling server-switch is NOT a kick-KEY problem but an
// OWNERSHIP-GRANULARITY one: FS1 ownership is per-(account,server) ROW, so a new
// server's CAS won't see/kick the account's live session on a DIFFERENT server →
// account online on two servers. Server-switch must then explicitly kick the
// prior-server session via an account-level lookup (UWO's account-level slot does
// this for free).
var (
	pendingKicksMu sync.Mutex
	pendingKicks   = make(map[int64]chan struct{})
)

// B side. Publish req to prev node's channel, wait for ack or timeout.
func KickPrevLobbydAndWait(accountId cms.FAccountId, prevNodeId int) (acked bool) {
	ackCh := registerPendingKick(int64(accountId)) // before publish (ack race)
	defer unregisterPendingKick(int64(accountId))

	payload, _ := json.Marshal(FKickMsg{
		Type: kickTypeReq, AccountId: int64(accountId),
		FromNode: gconf.SqflakeNodeId, Reason: KickReasonDuplicate,
	})
	count, err := fnPublishCount(wredis.ChannelLobbydKickNode(prevNodeId), string(payload))
	if err != nil {
		return false
	}
	if count == 0 {
		// prev not subscribed (dead / gone). Nothing to kick → no wait.
		return false
	}
	select {
	case <-ackCh:
		return true
	case <-time.After(kickWaitTimeout): // 3s
		return false
	}
}

// A side. Self-publish guard, then: session present → Kickout, else immediate.
// EITHER way → ack the requester (ack-on-no-session, UWO userManager.ts:152).
// Only Kickout failure suppresses the ack (session not actually retired).
func handleKickReq(msg FKickMsg) {
	if msg.FromNode == gconf.SqflakeNodeId {
		return // never ack/kick own request
	}
	accountId := cms.FAccountId(msg.AccountId)

	if fnIsOnline(accountId) {
		if err := fnKickout(accountId, LogoutReasonDuplicate); err != nil {
			zapper.Warn("Kick: Kickout failed (no ack — requester will timeout)", ...)
			return
		}
		zapper.Info("Kick: processed", ...)
	} else {
		// no local session (already logged out / handled by other node / nodeId
		// reuse after restart). Nothing to kick → ack immediately.
		zapper.Info("Kick: no local session — acking clear", ...)
	}
	sendKickAck(msg.FromNode, msg.AccountId) // ack on (no-session) OR (kick success)
}
```

Login-side dup detection — `go/lobbyd/route/auth/dev.go`:

```go
// prevNodeId comes from the CAS on users.last_lobbyd_id (CompareAndSwap returns prev).
if prevNodeId != 0 && prevNodeId != gconf.SqflakeNodeId {
	alive, _, ok := wredis.IsLive("lobbyd", prevNodeId)
	treatAsAlive := alive || !ok // fail-safe: Redis-uncertain ⇒ try kick
	if treatAsAlive {
		session.KickPrevLobbydAndWait(dbAccount.Id, prevNodeId)
	}
}
// login proceeds regardless (ack / timeout / skip) — single-ownership is the CAS.
```

### 2.3 vs UWO

| Aspect | UWO (reference) | FS1 |
|---|---|---|
| Kick initiator | **authd** (separate auth node) during `/login` | **lobbyd itself** (login is on lobbyd; no authd) |
| Channels | **TWO**: req on `kick:{lobbyId}`, ack on `kick:{authdId}` | **ONE** `lobbyd:kick:{nodeId}` + `type` field |
| In-memory waiter key | **userId** (character) | **accountId** |
| Skip-wait when prev absent | `numClients==0` from PUBLISH | `PublishCount==0` (identical) |
| Timeout | 3000 ms | 3 s (identical) |
| Ack-on-no-session | **yes** (`userManager.ts:152`) | **yes** (now aligned) |
| Nonce / request-id | none | none |

---

## 3. Subsystem B — pushd per-user delivery

Per-user notifications (new mail, personal system message) are delivered by an
**HTTP RPC to the pushd that owns the user**, resolved via `users.last_pushd_id`,
then delivered through pushd's in-memory `userId → session` map. There are **no
per-user pub/sub channels** (deliberately — they would force O(users)
subscriptions). Broadcasts use audience-scoped pub/sub channels.

### 3.1 Code — `go/lobbyd/subsys/notifier/request.go`

```go
// Resolve the owning pushd via the user's last_pushd_id, RPC it; best-effort.
func sendToUserPushd(userId cms.FUserId, path, payload string) error {
	pushdNodeId, err := fnGetUserLastPushdIdByUserId(userId) // SELECT last_pushd_id ...
	if err != nil || pushdNodeId == 0 { return nil }          // offline → drop
	addr, ok := resolvePushdAddrByNodeId(pushdNodeId)         // wredis registry
	if !ok { return nil }                                     // dead pushd → drop
	packet := l2p.FPersonalMsg{UserId: userId, Msg: payload}
	if err := request(addr, path, packet, onPersonalMsg); err != nil {
		zapper.Warn("sendToUserPushd: RPC failed (best-effort)", ...)
		return nil
	}
	return nil
}

func SendNewMailNotification(userId cms.FUserId, mailCount int32) error {
	// payload "NewMail:{json}" → pushd /gameEvent → BroadcastPersonalGameEvent
	return sendToUserPushd(userId, "/gameEvent", getGameEventPayload(...))
}
func SendAssumeGuildMaster(userId, oldMasterId cms.FUserId, name string) error {
	// pushd /personalMsg → BroadcastPersonalSystemMsg (caller currently dormant)
	return sendToUserPushd(userId, "/personalMsg", getSystemMsgPayload(...))
}
```

pushd delivery — `go/pushd/hub/hub.go`: `BroadcastPersonalGameEvent(userId, ...)`
looks up `getSessionByUserId(userId)` (in-memory) and `WriteMessage`s into that
session's buffer; the client drains it via long-poll `/fetch`. If the session is
absent it logs a warn and drops.

Broadcast channels (audience-scoped): `system:server:{N}`,
`chat:global:server:{N}`, `chat:guild:{G}` — fanned out by pushd's pub/sub
dispatcher to local sessions.

### 3.2 vs UWO

| Aspect | UWO | FS1 |
|---|---|---|
| Separate push server | **none** — owning **lobbyd** is the push target (one ownership: `lastLobby`) | **separate `pushd`** with its **own** ownership `last_pushd_id` (a 2nd ownership + 2nd node registry) |
| Per-user delivery | RPC to owning lobbyd + in-memory `userId→session` | RPC to owning pushd + in-memory `userId→session` (same idea) |
| Per-user pub/sub | none | none (same; deliberate) |
| Broadcast addressing | **fixed unscoped channels** (`world_broadcast`, `guild_updated`) + audience id-list **in the payload**, filtered in-memory | **audience-scoped channel names** (`system:server:{N}`, `chat:guild:{G}`) |
| World isolation | separate Redis instance per world | channel suffix (server id) on one Redis |
| Chat transport | **offloaded to external 3rd-party** (Volante / LINE Games SDK) over REST; lobbyd only manages membership | handled **inside pushd** (long-poll fetch) |

---

## 4. Subsystem C — Ownership tracking + realmd

### 4.1 Ownership model (FS1)

`users` table, unique key `(account_id, server_id)`:

```sql
last_lobbyd_id INT NOT NULL DEFAULT 0,   -- which lobbyd owns this (account,server) session
last_pushd_id  INT NOT NULL DEFAULT 0,   -- which pushd  owns it
-- bare node ids, NO heartbeat timestamp on the row
```

Plus an account-level pin: `accounts.last_login_server_id` (the account's current
server). Login always targets that pin (`getOrCreateUser`), so the active
`(account, server)` row is unique → accountId-level reasoning is valid.

Ownership is claimed by an atomic CAS at login:
`CompareAndSwapUserLastLobbydId(account, server, expectedPrev, newNode)`; the
returned `prev` drives the dup-login kick (§2). Staleness of a `last_*_id` is
**not** derivable from the row itself (no timestamp); it is judged at use-time
against a separate Redis node registry (`IsLive`, read-time freshness, TTL 30s)
or, for the kick, directly by `PublishCount`.

**Self-heal (the model after sweep removal — see §4.3):** a stale `last_lobbyd_id`
is overwritten by the next login's CAS; a stale `last_pushd_id` by the next
`registerChat`'s write. In between, every reader gates on liveness (kick:
PublishCount==0 skip; pushd pick: registry liveness; pushd RPC: best-effort drop),
so a stale value only ever causes a graceful no-op.

### 4.2 Node liveness registry — `go/common/wredis/registry.go`

```go
const (
	RegistryTTL     = 30 * time.Second // entry considered fresh within this window
	HeartbeatPeriod = 10 * time.Second // node re-writes its entry every 10s
)
// ListLive/IsLive filter by read-time freshness: lastHeartbeat >= now - RegistryTTL.
// Keys also carry a natural Redis TTL. pushd registers TWO service types:
// "pushd" (chat) + "pushd-notify".
```

### 4.3 realmd — what it does NOW (after we removed the ownership sweep)

`realmd` previously ran a periodic **ownership cleanup sweep**: scan
`users` for `DISTINCT last_lobbyd_id/last_pushd_id`, and for any node not live in
the registry, `UPDATE ... SET last_*_id = 0`. **We removed this sweep** to converge
on UWO's lazy model (UWO has no such per-user-ownership sweep; see §4.4). realmd
now keeps only the schedule framework (idle — reserved for upcoming per-server
jobs like trade-good pricing) + admin HTTP:

```go
// realmd boot (post-sweep-removal): no cleanup job is registered.
gServerListProvider = schedule.NewServerListProvider(wdb.GetServers, refresh)
gServerListProvider.Start()
gScheduler = schedule.New(gServerListProvider)
gScheduler.Start() // zero jobs registered today

// shutdown drains the (currently empty) scheduler before closing wredis/wdb.
func cleanupAfterServe() {
	if gScheduler != nil {
		select {
		case <-gScheduler.Stop().Done():
		case <-time.After(gSchedulerShutdownTimeout):
		}
	}
	_ = wredis.Close(); wdb.Cleanup(); app.Cleanup()
}
```

### 4.4 vs UWO — **the central divergence**

| Aspect | UWO | FS1 |
|---|---|---|
| Where "current online owner" lives | **account-level SINGULAR slot** `a_accounts.{lastWorldId,lastLobby,lastUserId}`, mirrored in Redis `account:<id>` hash with a **`heartBeatTs`** | **per-(account,server) ROW** `users.last_lobbyd_id`/`last_pushd_id` (bare ids, **no timestamp**) + account pin |
| Staleness judged by | the ownership's **own `heartBeatTs`** (logical TTL) — self-evident at read time | a **separate** node registry (`IsLive`, read-time freshness); the row itself can't tell |
| Periodic ownership cleanup | **none** — lazy overwrite at re-login | **none, now** (we just removed the sweep; previously had one) |
| Dead-node reaper | realmd polling reaper (`processLobbydPingTimeout`), node-level only; does **not** touch user ownership | wredis read-time freshness (+ a deferred Lua reaper); also node-level only |
| Server-switch correctness | overwrite the one slot + kick the old `userId` (account-level) → **correct for free** | per-row CAS on the NEW server does **not** kick the OLD server's session → would need an explicit account-level kick when `changeServer` is enabled (dormant today) |

---

## 5. KEY DIFFERENCES FROM UWO (consolidated — the things to scrutinize)

1. **No separate auth server.** Login + dup-kick origination live in `lobbyd`
   (UWO: `authd`). Kick is lobbyd→lobbyd, not authd→lobbyd.

2. **Separate `pushd` service with its own ownership.** UWO has no push server;
   the owning lobbyd is the push target (one ownership, `lastLobby`). FS1 splits
   push into `pushd` → a **second** ownership column `last_pushd_id` and a second
   node registry. (This is the single biggest structural divergence.)

3. **Ownership granularity: per-(account,server) ROW (FS1) vs account-level
   SINGULAR slot (UWO).** Equivalent under the single-server pin today, but FS1's
   row model has no account-level "where is this account online right now" answer,
   which matters for a future `changeServer`.

4. **No heartbeat timestamp on the ownership record.** UWO's ownership carries
   `heartBeatTs` (logical TTL) so staleness is self-evident at read time. FS1's
   `last_*_id` are bare ids; FS1 leans on a separate node registry + use-time
   liveness checks instead.

5. **Kick wire format:** single channel + `type` field (FS1) vs two channels
   (UWO); **accountId** waiter key (FS1) vs **userId** (UWO). Behaviorally
   equivalent under single-server-online; semantics (skip-wait, 3s timeout,
   ack-on-no-session, no nonce) are now identical.

6. **Broadcast addressing:** audience in the **channel name** (FS1) vs audience
   id-list in the **payload** on fixed channels (UWO). Opposite trade-off
   (subscription count vs every-node-receives-every-message).

7. **Chat transport:** in-house `pushd` long-poll (FS1) vs **external 3rd-party
   chat service** (UWO).

8. **World/server isolation:** channel suffix on one Redis (FS1) vs separate Redis
   instance per world (UWO).

---

## 6. Test coverage (current)

**Unit:** kick (`kick_subscriber_test.go` — incl. ack-on-no-session, PublishCount
skip, ack-via-subscriber, timeout, publish-error, e2e), notifier RPC
(`request_test.go`), pushd hub/dispatcher/session/lifecycle, realmd schedule
framework (`scheduler/fire/job/stagger/server_list_test.go`), wdb owner-CAS guards.

**Integration** (`go/integration`, real binaries + Redis/MySQL, build tag
`integration`): a1 smoke, a2 multi-instance, b1/b2 P2C distribution + dead-node
skip, **c1 dup-kick**, **c2 ack-on-no-session (restarted same-nodeId → fast login,
no 3s timeout)**, c3 near-concurrent CAS race, d1 pushd static channel, e1 lobbyd
crash failover, e2 pushd crash, f redis outage, g1 pushd idle reaper, h1 registry
atomic eviction, **i1 pushd per-user RPC (mail → owning pushd → bot fetches)**, **i2
multi-node per-user routing isolation**, **i4 system broadcast pub/sub fan-out**,
**i5 per-user /personalMsg delivery**, load_login fleet.

Full suite is green.

---

## 7. Open questions for the reviewer

1. **Sweep removal.** We removed realmd's periodic ownership-cleanup sweep to match
   UWO's lazy model. Stale `last_lobbyd_id/last_pushd_id` now self-heal only at next
   login/registerChat; in between, every reader gates on liveness. **Is relying on
   lazy overwrite + use-time liveness (no periodic reconciliation) sound for a
   bare-id ownership column that has no heartbeat timestamp?** UWO can do this
   because its ownership carries `heartBeatTs`; we do not. Is the separate node
   registry a sufficient substitute?

2. **accountId vs userId kick keying.** We key the kick waiter/payload by
   `accountId` (UWO uses `userId`). We argue this is safe under the documented
   single-session-per-account invariant (single-server pin). **Is that invariant
   load-bearing in a dangerous way?** Specifically, if `changeServer`
   (multi-server-per-account *online*, which neither system does) were ever
   enabled, our per-(account,server) ownership would let an account be online on
   two servers. We documented this as a tripwire rather than pre-emptively
   re-keying to userId. Right call?

3. **ack-on-no-session safety.** A node now acks the requester even when it holds
   no session for that account ("nothing to kick, proceed"). We believe this is
   safe because at most one waiter exists per account (same invariant as #2). **Any
   race where a stale/cross-cycle ack wrongly releases a different login?** (No
   nonce; correlation is accountId only.)

4. **Two ownership records (last_lobbyd_id + last_pushd_id).** Splitting push into a
   separate `pushd` created a second ownership + second registry that UWO doesn't
   have. **Is the added distributed-state surface (two things that can be stale
   independently) worth it, or should push delivery fold back into lobbyd like
   UWO?**

5. **Idle realmd scheduler.** realmd now boots the schedule framework with zero
   jobs (reserved for upcoming per-server pricing jobs); its server-list provider
   refreshes a `GetServers` cache every 5 min with no consumer. Keep it warm, or
   strip realmd to admin-only until the first real job lands?

---

## 8. Where the code lives

- Kick: `go/lobbyd/session/kick_subscriber.go`, login `go/lobbyd/route/auth/dev.go`,
  session manager `go/lobbyd/session/session.go`.
- pushd per-user RPC: `go/lobbyd/subsys/notifier/request.go`,
  `go/pushd/hub/hub.go`, `go/pushd/route/noti/channel.go`.
- Ownership/CAS: `go/lobbyd/wdb/user_node.go`, registry `go/common/wredis/registry.go`.
- realmd: `go/realmd/realmd.go`, schedule framework `go/realmd/schedule/`.
- Integration tests: `go/integration/`.
```
