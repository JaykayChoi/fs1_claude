---
paths:
  - "FS1/Assets/Scripts/**/*.cs"
  - "go/**/*.go"
---

# Steam Build Mode — Feature Gating

Steam build mode is fully local / offline (no lobby server). Some server-dependent
features are HIDDEN and must NOT be developed for the Steam build. This is a
**cross-cutting policy**: it applies to **any** new feature, server (`go/`) or
client (`FS1/`) — which is why this rule attaches broadly to all feature code.

## Excluded features (authoritative list)

Features hidden from / not built for the Steam (local/offline) build. The user
appends to this list as more are designated:

- `gatewayd` (entire service)
- `pushd` (entire service)
- chat (채팅)

## Rule

When adding any feature (server `go/` **or** client `FS1/`), if the user has NOT
specified, **ALWAYS ask whether it must also work in Steam (local/offline) mode
before implementing** — e.g. "이 기능은 스팀모드에서도 동작해야 되나요?".

## Cheat-Defense Policy

Applies to the **Steam (local/offline) build only**. Dev/Release are
server-authoritative — the client cannot cheat the server — so no client-side
cheat defense is needed there.

### Hard rule — the Steam build NEVER changes existing client code

**The client Stores and gameplay call sites MUST behave identically in Dev /
Release / Steam. The Steam build must NOT alter any existing client
implementation.** Concretely:

- **Stores stay pure caches**, populated only by `NetworkEventBus` L2C events. No
  Steam-specific mutation methods, no Store-side validation, **no `Secure*` on any
  Store field**. The exact same Store code runs in every mode.
- **Gameplay calls the per-domain backend interface** (`IXxxBackend`) unchanged —
  never `ILobbyClient` directly (ports-always). The only variance is which
  implementation is bound (`Remote*` server vs `Local*` offline) — see
  `LOCALBACKEND.md` §2.

If a change would touch a Store (or any shared client class) for the sake of the
Steam build, that is the wrong design — push it into the `LocalXBackend` instead.

### Where validation lives — in the `LocalXBackend`, exactly like the go server

In Dev/Release, **lobbyd (the go server) is the authority**: it validates a
request, mutates its DB, returns the resulting L2C status/delta; the client trusts
it. In Steam, the **`LocalXBackend` IS that authority** — it does the same job
locally:

1. **Validate** the request **against its own state — the encrypted local DB**
   (NOT against the client Store, which is only a display cache and is never
   trusted as the source of truth). Mirror the go server's relevant checks.
2. **Persist** the mutation to the encrypted DB (transaction).
3. **Publish** the resulting L2C event(s) — the same `L2C.*` status/delta types
   the server returns — on `NetworkEventBus`. The existing Store ingests them
   through its existing handler, exactly as it ingests a server response. **The
   Store is never mutated directly and never knows it is offline.**

**Validation scope.** Offline is single-player, so a perfect port of every go rule
is NOT required (the server validates partly for multiplayer integrity, which is
moot offline). Port the **cheat-relevant invariants** — can't spend resources you
don't have, can't exceed caps, no negative counts — enough that casual cheats
don't trivially work. Full go parity is the ideal, not a requirement. Accept some
**rule duplication / drift with the go server**; keep the ported checks minimal
and obvious.

### The three layers under this model

Threat model = **casual-cheat deterrence** for offline single-player (save-file
editor / RAM scanner). Honest ceiling: client-side, so a determined attacker with
the binary can bypass it — we raise the bar, not unbreakable.

| Layer | Threat | Defense (this model) | Status |
|---|---|---|---|
| **1. Save file (disk)** | Editing `LocalBackend_*.db` | **Encrypt** the per-user DB (SQLite3MultipleCiphers, PBKDF2 key) + integrity + `.bak`/restore. | **Implemented** |
| **3. Logic / economy** | Spending without resources, exceeding caps | The **`LocalXBackend` validates authoritatively** against the encrypted DB (like the go server). **This is the primary runtime defense** — built into every offline mutation. | **Built into each backend** |
| **2. RAM (runtime)** | Memory scanner edits an in-RAM value | **Mostly moot.** Because Layer 3 validates against the encrypted DB and not the Store, the in-RAM Store value is **display-only** — editing it is cosmetic (the backend rejects the action on the real value, and what persists comes from the DB, not the Store). `Secure*` is therefore **NOT used on Stores**; it is optional defense-in-depth **only on a `LocalXBackend`'s own long-lived plaintext RAM cache (if any)** — prefer reading from the DB so plaintext barely lives in RAM. | **Not needed by default** |

(Listed 1 → 3 → 2 on purpose: the authoritative backend (Layer 3) is what makes
the RAM layer (Layer 2) mostly unnecessary.)

### Binding rules — apply when building any offline domain

1. **Never change a Store (or any shared client class) for Steam.** Offline state reaches the Store only via published L2C events.
2. **The `LocalXBackend` is the offline authority.** It validates against the encrypted DB (never the Store), persists, then publishes the resulting L2C event(s) — mirroring the go server.
3. **Validate the cheat-relevant invariants** (resource sufficiency, caps, non-negative); mirror the go server's checks for those, scoped to what matters offline.
4. **`Secure*` is optional and backend-only** — never on a Store. Use it only if a `LocalXBackend` keeps a sensitive value in a long-lived plaintext RAM cache; prefer DB reads instead.
5. All defense code is gated to the Steam / LocalBackend build (`#if FS1_INCLUDE_LOCALBACKEND`); `Secure*`, if used, compiles to a plain wrapper (zero overhead) in non-Steam builds.

Implementation detail (encryption mechanics, the publish-events flow): see
`LOCALBACKEND.md` §4.

## TODO (TEMPORARY) — Offline domain build-out

> Working checklist for porting lobbyd's domains to Steam/offline mode.
> **Temporary** — delete this section (migrating any lasting notes to the
> `LOCALBACKEND.md` follow-ups) once the build-out is done. Architecture/rationale
> lives in `LOCALBACKEND.md` (§3 persistence, §4 cheat layers, §6 per-domain
> recipe); this section is the concrete plan + progress.

**Locked decisions** (see `LOCALBACKEND.md` §3/§4 + the Cheat-Defense Policy
above): persistence = **domain SQLite tables (B)** keyed by `save_id`; **validation
lives in the `LocalXBackend`, authoritative like the go server** (validate against
the encrypted DB → persist → publish the L2C event); **the client Store is NEVER
changed by the Steam build** (it ingests the published events exactly like a
server response); `Secure*` is **optional and backend-only** (never on a Store);
**chat is excluded**.

### Build order (phased)

1. **Phase 1 — status loads.** — [ ] Implement the read path for the remaining status
   domains — **Facility, Crew, Fleet, Mail** (the **Load** column below) — following
   the Item pattern (`LocalItemBackend` + `LocalItemDatabase`, per `LOCALBACKEND.md`
   §6). Goal: every Store populates from the local DB on Steam login.
2. **Scope review with the user — [ ] (do AFTER all status loads are done).** Only
   once Phase 1 is complete, review the remaining not-yet-Steam APIs **together
   with the user (me)** — the per-domain mutations (Facility Buy/Keep/Move, Mail
   Read/Receive/…, Fleet Target/Path/Arrive) and the dev/cheat APIs — and decide
   **implement / stub-empty / skip** for each. Do NOT assume "implement all".
3. **Phase 2 — mutations (only the APIs agreed in step 2).** — [ ] Implement each
   agreed mutation in its `LocalXBackend`: validate against the encrypted DB
   (cheat-relevant invariants, like the go server) → persist → publish the L2C
   event. **No Store change** (the **Mutations** column below).

### Domain roadmap (lobbyd `ILobbyClient` surface → offline)

Order: **Facility, Mail, Fleet, Crew** (Item load is the established pattern — see
`LocalItemBackend` / `LocalItemDatabase`; `items` is the resource other domains
spend/grant).

| Domain | Status load | Mutations (`Req*`) | Notes | Load | Mutations |
|---|---|---|---|:--:|:--:|
| **Facility** | `ReqFacilityStatus` | `ReqFacilityBuy` (spends items), `ReqFacilityKeep`, `ReqFacilityMove` | `LocalFacilityBackend.Buy`: validate gold/items vs DB → deduct + add facility (DB) → publish `FacilityBuy` / `ItemStatus` events. | [ ] | [ ] |
| **Mail** | `ReqMailStatus` | `ReqMailRead`, `ReqMailReceive`, `ReqMailReceiveAll`, `ReqMailDelete` | `LocalMailBackend.Receive`: grant items (DB) + mark mail → publish `MailReceive` / `ItemStatus`. | [ ] | [ ] |
| **Fleet** | `ReqFleetStatus` | `ReqFleetTarget`, `ReqFleetPath`, `ReqFleetArrive` | movement state in DB → publish the matching events. | [ ] | [ ] |
| **Crew** | `ReqCrewStatus` | *(none)* | load-only | [ ] | n/a |

Excluded / not offline: **chat** (`ReqRegisterChat`). Dev-only (optional
editor-gated local equivalents): `ReqCheatItem`, `ReqCheatNewUniqueItem`,
`ReqCheatMail`, `ReqCheatPendingMail`. N/A offline: `ReqDevLogin` (done via
`LocalAuthBackend`), `ReqPing` (no session offline).

**Items (no standalone domain).** `items` has no `Req*` mutation and **no
`IItemBackend`** — item-quantity changes happen **inside the Facility/Mail mutation
backends** (Phase 2): validate sufficiency against the DB, update the `items` rows in
the **same transaction** as the domain's own rows, and publish `ItemStatus` so
`ItemStore` updates (`ItemStore` stays a pure cache). Load is done (`LocalItemBackend`
+ `LocalItemDatabase`); optional `Secure*` per recipe step 6.

### Per-domain recipe (apply to each domain above)

Mirrors `LOCALBACKEND.md` §6. For domain `X`:

1. **Table(s)** in `LocalBackend.EnsureSchemaAsync` mirroring the `L2C.XStatus` / `X` DTO; `save_id TEXT` FK → `save_files` CASCADE; `save_version`; sensible PK/index.
2. **Row↔DTO**: settable POCO row (sqlite-net can't map init-only records) + `row → L2C.X` mapper.
3. **Load**: a DB class `LocalXDatabase` (+ `ILocalXDatabase`) runs the `SELECT`; an API class `LocalXBackend : ILocalStatusLoader` builds `L2C.XStatus` + publishes on `NetworkEventBus`. Register both and delete that domain's transitional empty in `LocalPostLoginGameStateLoader` (the existing Store fills as in server mode — **no Store change**).
4. **Mutation backend** (if `X` has `Req*` mutations): add `IXBackend` (un-gated, `FS1.Backend`) + `RemoteXBackend` (wraps `lobby.ReqX*`) + `LocalXBackend` (`#if FS1_INCLUDE_LOCALBACKEND`), registered in the composition-root branch (mirror `IAuthBackend`). Gameplay injects `IXBackend` only — unchanged across modes.
5. **`LocalXBackend` = the offline authority (like the go server)**: validate the request **against the encrypted DB** (NOT the Store) — cheat-relevant invariants (resource sufficiency, caps, non-negative); persist the mutation in `RunInTransactionAsync`; then **publish the resulting L2C event(s)** so the existing Store ingests them. **Do NOT add methods or `Secure*` to the Store.** Cross-domain effects publish the other domain's event too (e.g. Facility.Buy publishes `ItemStatus` after deducting items in the DB).
6. **(opt) `Secure*` (backend-only)**: only if this `LocalXBackend` keeps a sensitive value in a long-lived plaintext RAM cache — never on a Store. Prefer DB reads.
7. **Migration**: bump `save_version`; migrate when a table schema changes.
8. **Tests** (custom `[MenuItem]` runners): `RunLocalXTests` (table / load / mutation / persist / invariant-reject) + `RunBootDiSmoke` resolves `IXBackend`.

## See also

- `.claude/rules/LOCALBACKEND.md` — how Steam-mode (offline) features are actually built locally (backend architecture, persistence, cheat-defense).
- `.claude/rules/STEAMWORKS.md` — Steamworks SDK, App ID, third-party attribution.
