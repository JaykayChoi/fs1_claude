---
paths:
  - "FS1/Assets/Scripts/**/*.cs"
  - "go/**/*.go"
---

# Steam Build Mode — Feature Gating

> **Scope.** Steam-build-specific characteristics and cautions only — NOT a place to document every
> feature implemented in the Steam build.

Steam build mode is fully localbackend (no lobby server). Some server-dependent
features are HIDDEN and must NOT be developed for the Steam build. This is a
**cross-cutting policy**: it applies to **any** new feature, server (`go/`) or
client (`FS1/`) — which is why this rule attaches broadly to all feature code.

## Excluded features (authoritative list)

Features hidden from / not built for the Steam (localbackend) build. The user
appends to this list as more are designated:

- `gatewayd` (entire service)
- `pushd` (entire service)
- chat (채팅)

For the full file/route-level go↔localbackend no-counterpart catalog — including the
route-level non-implementation `cheat/setBoolVar` and intentional divergences such as
`cheat/pendingMail` (localbackend materializes the mail row directly instead of queuing) — see
[`LOCALBACKEND_NO_COUNTERPART.md`](../memory/LOCALBACKEND_NO_COUNTERPART.md).

## Rule

When adding any feature (server `go/` **or** client `FS1/`), if the user has NOT
specified, **ALWAYS ask whether it must also work in Steam (localbackend) mode
before implementing** — e.g. "이 기능은 스팀모드에서도 동작해야 되나요?".

## Client mode-agnosticism (and its sanctioned exceptions)

Gameplay / UI / ViewModel / Service / Store code MUST NOT know or branch on
whether the client is the Steam (localbackend) build or server-backed (Dev/Release).
The only place build-mode variance is allowed to live is the **composition root**
(`ProjectLifetimeScope`), which binds the `Remote*` vs `Local*` backend per domain;
every call site then injects the interface and behaves identically across modes
(CLIENT_RULE §3, ports-always). Never add a `BuildMode.Steam` test or a
`#if FS1_STEAM_RELEASE` gate to a View/ViewModel/Service/Store to hide or alter a
feature the backend port already abstracts.

**Sanctioned exceptions** — the only client-side mode branches allowed outside the
composition root. Annotate each such site with a comment linking back to this
section:

1. **Excluded-feature gating.** A feature on the Excluded-features list above
   (e.g. chat) genuinely does not exist in localbackend mode, so the HUD composition compiles it
   out with `#if !FS1_STEAM_RELEASE` (the `HudChromeSet.Chat` flag in each HUD's
   `OnEnterHud` / `PortHudService`). Allowed because the feature is wholly absent
   in localbackend mode, not because gameplay is reacting to mode.
2. **Session / save lifecycle guards.** The localbackend build genuinely has no server session, so
   the recovery / scene-entry guards branch on `BuildMode.Steam`
   (`SessionRecoveryManager`, `HomesteadSceneEntryGuard`). These guard a real
   absence (no session to recover / no save loaded), not a feature.

Anything NOT on this list — e.g. hiding 교역소/trade because its localbackend was
not yet written — is a VIOLATION: implement the localbackend `Local*` backend so the port
works in both modes instead of gating the UI.

## Cheat-Defense Policy

Applies to the **Steam (localbackend) build only**. Dev/Release are
server-authoritative — the client cannot cheat the go server — so no client-side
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
  implementation is bound (`Remote*` server vs `Local*` localbackend) 

If a change would touch a Store (or any shared client class) for the sake of the
Steam build, that is the wrong design — push it into the `LocalXBackend` instead.

### Where validation lives — in the `LocalXBackend`, exactly like the go server

In Dev/Release, **lobbyd (the go server) is the authority**: it validates a
request, mutates its DB, returns the resulting L2C status/delta; the client trusts
it. In Steam, the **`LocalXBackend` IS that authority** — it does the same job
locally:

1. **Validate** the request **against its own in-memory authoritative model** —
   the domain's user data loaded from the encrypted local DB at login, exactly as
   the go server validates against its `genv` session store. That model lives in the
   player's RAM, so its cheat-sensitive numeric fields are `Secure*`-wrapped, and the
   check runs against those `Secure*` values (NOT the client Store, which is only a
   display cache and is never trusted as the source of truth). Mirror the go server's
   relevant checks.
2. **Persist** the mutation to the encrypted DB (transaction).
3. **Publish** the resulting L2C event(s) — the same `L2C.*` status/delta types
   the go server returns — on `NetworkEventBus`. The existing Store ingests them
   through its existing handler, exactly as it ingests a server response. **The
   Store is never mutated directly and never knows it is localbackend.**

**Validation scope.** The localbackend build is single-player, so a perfect port of every go rule
is NOT required (the go server validates partly for multiplayer integrity, which is
moot in localbackend mode). Port the **cheat-relevant invariants** — can't spend resources you
don't have, can't exceed caps, no negative counts — enough that casual cheats
don't trivially work. Full go parity is the ideal, not a requirement. Accept some
**rule duplication / drift with the go server**; keep the ported checks minimal
and obvious.

### The three layers under this model

Threat model = **casual-cheat deterrence** for localbackend single-player (save-file
editor / RAM scanner). Honest ceiling: client-side, so a determined attacker with
the binary can bypass it — we raise the bar, not unbreakable.

| Layer | Threat | Defense (this model) | Status |
|---|---|---|---|
| **1. Save file (disk)** | Editing `LocalBackend_*.db` | **Encrypt** the per-user DB (SQLite3MultipleCiphers, PBKDF2 key) + integrity + `.bak`/restore. Persistence-at-rest. | **Implemented** |
| **2. RAM (runtime)** | Memory scanner edits an in-RAM value | Each `LocalXBackend` holds its domain's user data in an **in-memory authoritative model** (like the go server's `genv`), and its cheat-sensitive numeric fields are **`Secure*`-wrapped** (XOR/offset obfuscation). Layer 3 validates against these `Secure*` values, so editing plaintext RAM fails validation. **`Secure*` is NEVER on a Store** — the Store stays a pure display cache with no defense (hard rule); only the backend model is protected. | **Required on each backend model** |
| **3. Logic / economy** | Spending without resources, exceeding caps | The **`LocalXBackend` validates authoritatively** against its in-memory `Secure*` model (like the go server validates against `genv`), then persists + publishes. **This is the primary runtime defense** — built into every localbackend mutation. | **Built into each backend** |

(Listed 1 → 2 → 3: Layer 1 persists at rest, Layer 2 is the protected in-memory
authority a memory scanner would target, and Layer 3 is the validation that runs
against that `Secure*` model.)

**Layer 1 encryption is a PLAYER-BUILD guarantee only.** The Unity Editor and
CLI/batchmode tests open a plaintext `LocalBackend_{id}.editor.db` (DB-viewer access +
fast, no-PBKDF2 test opens) — controlled by the `LocalBackend.encrypt` field, which
`#if UNITY_EDITOR` defaults to false while EVERY player build (including development
Windows/standalone builds, not just Steam release) encrypts. This is a dev-convenience
hole on the editor machine only; it never ships. The encrypted-path parity suites
(`RunSaveEncryptionTests`, `RunSaveMigrationTests`) force encryption inside the editor
via `LocalBackend.CreateEncryptingWithKeyForTest(_ => fixedKey)` (a fixed 32-byte raw key,
no PBKDF2) so the real SQLCipher path stays under test.

### Binding rules — apply when building any localbackend domain

1. **Never change a Store (or any shared client class) for Steam.** Localbackend state reaches the Store only via published L2C events.
2. **The `LocalXBackend` is the localbackend authority.** It validates against its in-memory `Secure*` model (loaded from the encrypted DB; never the Store), persists, then publishes the resulting L2C event(s) — mirroring the go server's `genv`-backed flow.
3. **Validate the cheat-relevant invariants** (resource sufficiency, caps, non-negative); mirror the go server's checks for those, scoped to what matters in localbackend mode.
4. **`Secure*` is required and backend-only** — wrap the in-memory model's cheat-relevant numeric fields (amounts, positions, states, levels); never on a Store, and never on plain display fields.
5. All defense code is gated to the Steam / LocalBackend build (`#if FS1_INCLUDE_LOCALBACKEND`); `Secure*` compiles to a plain wrapper (zero overhead) in non-Steam builds.

### Trade 시세 (price) + tax storage — INTENTIONAL DIVERGENCE

The trade 시세 (market price percent) AND the per-port 총독 trade tax (천분율) **store their state
differently per runtime** — a sanctioned, deliberate divergence (the one domain where go and
localbackend do NOT mirror the storage path):

- **go** = **persistent Redis** (AOF/RDB). lobbyd reads it **directly per request** — Redis is
  server-side and untouchable by the client, so it is the authority as-is (no in-memory model). 시세
  = hash `tradePricePercents:{serverId}:{portNo}` field=goodsNo; tax = hash `tradeTaxPermille:{serverId}`
  field=portNo.
- **localbackend** = the runtime authority is an **in-memory `Secure*` model** (read/written during
  gameplay): `LocalTradePricePercentModel` (per-(port,goods) percent) + `LocalTradeTaxModel` (per-port tax
  permille). A SQLite **`redis(key, value)` table** (value = JSON, mirroring go's Redis key STRINGS, but
  collapsing each go hash's FIELDs into one JSON VALUE row) is the persistence backing — **loaded into the
  models at game-load, write-through on every change, never reloaded mid-session.**

Why diverge: localbackend is **client-side single-player**, so the 시세 + tax (which set buy/sell
prices) need an in-memory `Secure*` authority for hacking defense; go is server-authoritative so a
per-request Redis read is already safe. The *values* never match across runtimes anyway (independent
worlds; localbackend single-player has no 총독, so tax is effectively always 0) — only the *logic*
(price formula + seam) is mirrored, not the storage. Each site is marked
`// SERVER-PARITY (INTENTIONAL DIVERGENCE): <reason>`; also recorded in `LOCALBACKEND_NO_COUNTERPART.md`
(의도적 분기). Price/tax formulas: the header comment on `genv.TradeStore` / `LocalBackendTradeEconomy`.

The 시세 mean reversion (the mean-reverting drift toward 100) ADVANCES differently per runtime —
the same recovery FORMULA (`FS1.Backend.TradePricePercentMeanReversion`, the byte-mirror of `realmd/schedule/price_percent_mean_reversion.go`), different
clock: the go server runs one cycle per 10 minutes from a **realmd cron** (`*/10 * * * *`); the localbackend has no server/cron,
so it advances by **wall-clock catch-up** (`LocalTradePricePercentCatchup`) — at login and lazily before each
trade/port_status/buy/sell it applies `floor((now − lastAdvanced) / 600)` cycles (capped), advancing
the persisted `tradePricePercentLastAdvanced` stamp by the applied whole-intervals (keeping the sub-interval remainder).
Single-player CCU == CcuBase ⇒ ccuFactor 10000 (×1.0). The produced 시세 VALUES never match go (independent
worlds + RNG); only the mean-reversion SHAPE is parity-tested. The per-port commerce level feeding the mean reversion's
stability is the localbackend `LocalTradeCommerceModel` (mirror of `genv.GetCommerce`), backed by the same
redis table; with no in-game commerce writer yet it always reads the default level 1.
