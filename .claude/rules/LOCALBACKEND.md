---
paths:
  - "FS1/Assets/Scripts/Backend/**"
  - "FS1/Assets/Scripts/Steam/**"
---

# LocalBackend — Steam Offline Mode Architecture

Reference for the Steam **local / offline** backend. Read this before
implementing offline persistence or extending the local backend to a new server
domain. For the Steamworks SDK, App ID, and third-party attribution, see
`STEAMWORKS.md`. The current build-out checklist + progress is the temporary TODO
in `STEAM_BUILD_MODE.md` (this file is the permanent architecture/reference).

## 1. The one fact that shapes everything

In Dev/Release the client holds **no game logic**: the UI sends a C2L request,
`lobbyd` validates + mutates + returns an L2C status, and the client `Store`s
only **cache** that response (CLIENT_RULE: "Store = server-state cache"). Steam
mode has **no lobbyd**, so the local backend must own **both** the reads (status
load) **and** the writes (mutation + validation) the server used to do — **while
the client `Store`s and gameplay call sites stay UNCHANGED across modes**. The
offline backend mimics the server (validate → persist → publish L2C events; the
Store just ingests them like a server response), so the Steam build never alters
existing client code. Every decision below follows from this.

## 2. Build modes & backend selection

`BuildMode` (`FS1.Models`): `Dev`, `Release`, `Steam`.
- **Dev / Release** — server-backed (`ILobbyClient` → lobbyd).
- **Steam** — fully local/offline. No lobbyd; `NetworkSession.IsValid` stays false.

Per-domain backend abstraction: an interface + a `Remote*` (server) impl + a
`Local*` (offline) impl, selected by a **build-gated composition-root branch** in
`ProjectLifetimeScope` — consumers inject only the interface, the build variance
lives in the composition root:

```
#if FS1_STEAM_RELEASE            // Steam release: Local* fixed at build time
#elif FS1_INCLUDE_LOCALBACKEND   // editor/dev: a resolver picks by BuildMode.Current at runtime
#else                            // mobile/network: Remote* fixed
```

Namespace layout (folder = namespace):
- `FS1.Backend` — backend ports + DTOs (`Backend/Dto/` = `FS1.Backend.Dto`):
  `IAuthBackend`, `ISaveBackend`, `IPostLoginGameStateLoader`, `IAuthRequest`,
  `IAuthCredentialStore` (+ `MemoryAuthCredentialStore` / `NoOpAuthCredentialStore`),
  `DevAuthRequest` / `SteamAuthRequest`, save DTOs.
- `FS1.Backend.Remote` — server-backed adapters (thin `ILobbyClient` wrappers). Un-gated.
- `FS1.Backend.Local` — offline adapters + infrastructure (DB / encryption core).
  `#if FS1_INCLUDE_LOCALBACKEND`.
- `FS1.Backend.Dev` — the dev-only `*ForDev` resolvers. `#if FS1_INCLUDE_LOCALBACKEND`.
- `FS1.Steam` — Steamworks SDK glue (`SteamRuntime` / `SteamIdProvider` / `SteamCallbacksDriver`);
  the only module that touches the SDK directly. `#if FS1_INCLUDE_LOCALBACKEND`.

Current backends:
- `IAuthBackend` → `RemoteAuthBackend` / `LocalAuthBackend` + `AuthBackendResolverForDev`
- `IPostLoginGameStateLoader` → `RemotePostLoginGameStateLoader` / `LocalPostLoginGameStateLoader` + `PostLoginLoaderResolverForDev`
- `ISaveBackend` → `LocalSaveBackend` (save-slot CRUD; no Remote counterpart needed yet)
- Domain mutation ports (ports-always — gameplay/console never call `ILobbyClient`
  directly): `IFacilityBackend` / `IMailBackend` / `IFleetBackend` (+ dev-gated
  `ICheatBackend`) → `Remote*` adapters. Signatures currently mirror `ILobbyClient`
  (carry `NetworkResponse` / `Proto`), so the ports are call-site-compatible, not yet
  transport-neutral. Bound directly to `Remote*` today; a `Local*` + resolver triad is
  added per-domain as it goes offline (so `BuildMode.Steam` mutations are unsupported
  until then).

**Runtime mode state**: the active mode is an Application State — `BuildMode`
exposed via `IReadOnlyBuildModeState` / `IBuildModeState` + `IBuildModeService`
(`FS1.Models.Application`, registered in `ProjectLifetimeScope`; default `Dev`).
`LoginView` / `LoginViewModel` **write** it (`IBuildModeService.Apply(mode)`) when
the player selects a mode / logs in; the resolvers (`AuthBackendResolverForDev`,
`PostLoginLoaderResolverForDev`) and `HomesteadSceneEntryGuard` **read**
`IReadOnlyBuildModeState.Current`.

Scripting defines:
- `FS1_INCLUDE_LOCALBACKEND` — LocalBackend/Steam code compiled in (editor + Steam builds; excluded from mobile/network).
- `FS1_STEAM_RELEASE` — Steam release (Local* fixed; cheat defense active) = `FS1_INCLUDE_LOCALBACKEND && !UNITY_EDITOR && !DEVELOPMENT_BUILD`.

**Extension point**: adding a new server domain to offline mode = add
`IXxxBackend` + `RemoteXxxBackend` + `LocalXxxBackend` and register them in the
same composition-root branch. Mirror `IAuthBackend`. (Step-by-step in §6.)

## 3. Persistence model — DECISION: domain tables (option B)

Game data is persisted as **per-domain SQLite tables** that mirror the L2C status
DTO shapes, inside the encrypted local DB. (The alternative — one opaque
`save_blob` per save — was considered; domain tables were chosen for
queryability, granular load/update, and symmetry with the server schema.)

- **Load (read path)**: each `Local*` loader `SELECT`s rows → builds the L2C
  status DTO (`ItemStatus { List<Item> }`, …) → `eventBus.Publish<TStatus>(...)`
  on `NetworkEventBus`. The existing `Store`s then populate **exactly as in
  server mode** (they subscribe to the same event types). Reuses the whole client
  pipeline unchanged.
- **Save (write path)**: a `LocalXBackend` validates the request against the
  encrypted DB, writes rows inside a transaction (`RunInTransactionAsync`), and
  **publishes the resulting L2C event** so the existing `Store` ingests it — the
  Store is never mutated directly (it stays identical to server mode). Cheat-defense
  detail: §4 + `STEAM_BUILD_MODE.md` § Cheat-Defense Policy.

### Current SQLite schema

Two tables exist today (per-user encrypted DB; new domain tables join these and
key off `save_id`):

- `save_files` — one row per save slot: `save_id TEXT PRIMARY KEY`, `steam_id
  INTEGER`, `owner_id INTEGER`, `save_name`, `character_name?`, `settlement_name?`,
  `created_at`, `last_played_at`, `playtime_seconds`, `save_version`, `save_status`
  (`active` / `corrupted`), `thumbnail_path?`. Index `idx_save_files_steam_lastplayed
  (steam_id, last_played_at DESC)`.
- `save_state` — one row per save: `save_id TEXT PRIMARY KEY REFERENCES
  save_files(save_id) ON DELETE CASCADE`, `save_version`, `save_blob BLOB`
  (currently empty `byte[0]`), `updated_at`.

New domain tables MUST key on `save_id` with `FK → save_files(save_id) ON DELETE
CASCADE` so deleting a save cascades all its data, and carry a `save_version`.

### Connection & active-save lifecycle

- **Per-user path**: `Application.persistentDataPath/LocalBackend_{steamId}.db`
  (per-SteamID because the encryption key is per-SteamID).
- **Deferred keyed open**: the `LocalBackend` ctor opens nothing.
  `EnsureOpenAsync(steamId)` derives the key (off-thread) and opens the keyed
  connection on first use, **serialized by a `SemaphoreSlim`** (concurrent
  first-callers await the same open, never racing the shared connection).
- **DB owner = `OpenedSteamId`, not the active-save context.** steamId-less
  methods (`LoadSaveAsync` / `DeleteSaveAsync` / `AutoSaveAsync`) operate on the
  already-open DB (`OpenedSteamId`) and must NOT re-open by a stale `ActiveSteamId`.
- **Active-save context** (`IReadOnlyActiveSaveContext` on `LocalBackend`):
  `ActiveSteamId` / `ActiveSaveId` / `ActiveOwnerId` / `HasActiveContext`, set by
  `LocalSaveBackend` after a successful Create/Load, read by `LocalAuthBackend`
  (login synthesis) and `HomesteadSceneEntryGuard`. Cleared on user switch / logout.

## 4. Cheat-defense — implementation

**Policy** — threat model, the casual-cheat ceiling, the per-layer commitments,
the thin-vs-opt-in decision, and the binding rules — lives in `STEAM_BUILD_MODE.md`
§ Cheat-Defense Policy. This section is **how the layers are built** (Steam build
only).

**Layer 1 — save file (implemented).** Per-Steam-user encrypted SQLite
(`LocalBackend_{steamId}.db`, SQLite3MultipleCiphers; 32-byte PBKDF2-SHA256 key
from SteamID + a hardcoded app salt, derived off-thread). Opened lazily/keyed via
`EnsureOpenAsync` (serialized by a `SemaphoreSlim`). Every open verifies integrity
(`PRAGMA quick_check`) + a structural sanity check on `save_files`; a rolling
verified `.bak` is refreshed after each committed write and after a verified open;
on open/verify failure the DB is restored from `.bak`, recreated fresh (losing the
save, logged) only when no valid backup exists. Independent of the
persistence/mutation model. Files: `LocalBackend.cs`, `SaveKeyDerivation.cs`.

**Client unchanged.** Stores stay pure caches; gameplay calls `IXxxBackend`.
Offline state reaches a Store only via L2C events a `LocalXBackend` publishes —
**never add Steam-specific methods, validation, or `Secure*` to a Store**.

**Layer 3 — logic/economy (the offline authority).** Each `LocalXBackend` does what
lobbyd does server-side: (1) **validate** the request against its **own
encrypted-DB state** (never the Store) — the cheat-relevant invariants (resource
sufficiency, caps, non-negative); (2) **persist** the mutation in a transaction;
(3) **publish** the resulting L2C event(s) on `NetworkEventBus` so the existing
Store ingests them. Validation scope = the cheat-relevant invariants, not a full
go-rule port. This is the **primary runtime defense**.

**Layer 2 — RAM (mostly moot; optional, backend-only).** Because Layer 3 validates
against the encrypted DB and not the Store, the in-RAM Store value is display-only
— a memory editor only changes the display, and the backend rejects the action on
the real value. So `Secure*` is **not used on Stores**. If a `LocalXBackend` keeps
a sensitive value in a long-lived plaintext RAM cache, you *may* wrap that backend
field in `SecureInt`/`SecureLong`/`SecureFloat` (XOR/offset obfuscation;
`==`/`!=`/`GetHashCode`; implicit→plain; `#if` → plain wrapper, zero overhead in
non-Steam builds) as defense-in-depth — but prefer reading from the DB so plaintext
barely lives in RAM.

## 5. Offline identity, status & scene/session behavior

- **Login**: Steam mode has no server account. `LocalAuthBackend` synthesizes the
  `Login` locally — `AccountId`/`UserId` from a per-save locally-minted `OwnerId`,
  `Nickname` from the save's character name (fallback `"Player"`), `SessionId =
  "local:{saveId}"`, `SessionTimeoutSec = int.MaxValue`. It does **not** populate
  `NetworkSession` (so `NetworkSession.IsValid` stays false — any future
  session-required check must guard on `BuildMode.Steam`). It publishes the `Login`
  on `NetworkEventBus` so `AccountStore` etc. populate exactly as on the Dev path.
- **Post-login status**: in server mode `RemotePostLoginGameStateLoader.LoadAllAsync()`
  calls 5 lobbyd fetches (`ReqItemStatus` / `ReqFacilityStatus` / `ReqCrewStatus`
  / `ReqFleetStatus` / `ReqMailStatus`). In Steam mode `LocalPostLoginGameStateLoader`
  is a **thin orchestrator**: it publishes typed-**empty** status for not-yet-built
  domains FIRST, then runs each built domain's `ILocalStatusLoader.LoadAndPublishAsync()`
  in Order (the real load OVERWRITES its empty, so a forgotten cleanup can't clobber).
  Per-domain load logic lives in each `LocalXBackend`, never in the orchestrator (§6).
  Item is implemented; Facility/Crew/Fleet/Mail are transitional empties until their
  tables exist.
- **Scene guard**: `HomesteadSceneEntryGuard` (placed in `HomesteadScene`,
  `#if FS1_INCLUDE_LOCALBACKEND`, registered via `RegisterComponentInHierarchy`)
  checks on `Start` — if `BuildMode.Steam && !activeSaveContext.HasActiveContext`,
  it returns to LoginScene (`IGameSceneService.LoadLogin`). Prevents entering
  gameplay offline without a loaded save. No-op in Dev/Release.
- **Session recovery**: `SessionRecoveryManager.RunRecoveryAsync` early-returns in
  Steam mode (no server session to recover; the flag is reset on that path). In
  Steam release its `IAuthCredentialStore` ctor dep is satisfied by a
  `NoOpAuthCredentialStore` (Null Object — explicitly NOT a polymorphism instance).

## 6. Recipe — adding a new offline domain (reference)

The permanent pattern for porting a server domain to offline mode (the live
build-out checklist + progress is the temporary TODO in `STEAM_BUILD_MODE.md`).
For domain `X`:

1. **Table**: add the domain table(s) to `LocalBackend.EnsureSchemaAsync`,
   mirroring the L2C DTO fields; key by `save_id`; FK → `save_files` CASCADE;
   include `save_version`.
2. **Read** (two classes per domain — see `LocalItemBackend` + `LocalItemDatabase`):
   a DB-query class `LocalXDatabase` (+ `ILocalXDatabase` for test-mockability) owns the
   `SELECT` + row→DTO mapping (settable POCO row — sqlite-net cannot map init-only
   records); an API class `LocalXBackend : ILocalStatusLoader` (load-only) or
   `: IXBackend, ILocalStatusLoader` (mutation) assembles the L2C status DTO and
   `Publish`es it via the database. Register both in the composition-root
   `#if FS1_INCLUDE_LOCALBACKEND` block (`LocalXBackend` `.As<ILocalStatusLoader>()`) —
   the orchestrator auto-runs it in `Order` — then delete that domain's transitional
   empty in `LocalPostLoginGameStateLoader`.
3. **Mutation backend (if the domain has mutations)**: add `IXxxBackend` +
   `RemoteXxxBackend` (wraps `lobby.ReqXxx`) + `LocalXxxBackend`, register in the
   composition-root branch (mirror `IAuthBackend`). Gameplay injects `IXxxBackend`
   only — unchanged across modes.
4. **`LocalXxxBackend` = the offline authority (like lobbyd)**: validate the
   request **against the encrypted DB** (never the Store) — the cheat-relevant
   invariants (resource sufficiency, caps, non-negative); persist in a transaction;
   then **publish the resulting L2C event(s)** so the existing Store ingests them.
   Cross-domain effects publish the other domain's event too (e.g. Facility.Buy
   deducts items in the DB and publishes `ItemStatus`). **Never add methods or
   `Secure*` to a Store** — Layer 1 (encryption + `.bak`/restore) covers the
   persisted rows automatically.
5. **(opt) `Secure*` (backend-only)**: only if this backend keeps a sensitive value
   in a long-lived plaintext RAM cache — never on a Store. Prefer DB reads.
6. **Migration**: bump `save_version` and handle migration when a domain table
   schema changes.

## 7. Current status

- **Implemented**: login (`IAuthBackend`), save-slot management (`ISaveBackend`:
  create / list / load / delete + 100-cap), save-file encryption / integrity /
  backup-restore (Layer 1), the `BuildMode` Application State, the scene guard,
  and the Steam-mode `SessionRecoveryManager` guard.
- **Not yet implemented**: domain tables + real status load/save (the post-login
  status loaders publish empty events today); the per-domain `LocalXBackend`
  mutation authority — validate-against-DB → persist → publish L2C event (Layer 3,
  the primary runtime defense). The concrete build-out plan + progress for these is
  the temporary TODO in `STEAM_BUILD_MODE.md`.

## Testing

Tests are **custom static `[MenuItem]` runners** under `Editor/Diagnostics/` (NOT
NUnit / Unity Test Framework — the client has no `.asmdef`), invoked via
`unity-cli exec "FS1.Editor.Diagnostics.RunXxx.RunAllTests();"` and reporting
`✓/✗` + a `=== N passed, M failed ===` summary to the console. Existing runners:
`RunLocalSaveBackendTests`, `RunSaveEncryptionTests`, `RunLocalAuthBackendTests`,
`RunLocalItemLoadTests`, `RunBootDiSmoke`. Mirror these for new domains. unity-cli
quirks (no `--usings`, no `await` in `exec`, `ResetPool()` before file ops, etc.) →
`UNITY_CLI.md`.

**Shared async-pool drain (mandatory in runners).** `SQLiteAsyncConnection` uses a
single GLOBAL static connection pool and runs reads/writes on background Tasks. A
bare `SQLiteAsyncConnection.ResetPool()` or `File.Delete` on a DB file can free a
native connection a still-running `WriteAsync` is using → native use-after-free that
**crashes the whole editor process** (the runtime is immune: `EnsureOpenAsync` is
serialized and never resets mid-session — this is a test-harness-only hazard, since
runners rapidly open/reset/delete many DBs and share that one static pool). All
runners therefore route every pool reset / file delete through
`LocalBackendTestSupport` (`Editor/Diagnostics/`): `DrainAndResetPoolAsync()` quiesces
the background queue (thread-pool hop + player-loop yields + a short delay) before
`ResetPool()`, and `CleanupTestDbFilesAsync(testSteamId)` drains then deletes with
retry. Never call bare `ResetPool()` / `File.Delete` in a runner; always `await` the
helper. Run runners one at a time (never chain all in one `exec`), and run the
play-mode `RunBootDiSmoke` last and alone — a domain reload mid-drain is the same
hazard. Read a play-mode runner's `PlayerPrefs` result AFTER exiting play mode (the
unity-cli connector drops on play-mode entry, so an in-play poll can read stale).

## Known issues / caveats

- **Cold-open latency**: the first open of a populated encrypted DB can be slow
  and highly variable in-editor (off-thread PBKDF2 + `ISteamIdProvider` hitting a
  real Steam client + integrity + backup). Likely editor-confounded, not a
  shipped-build defect — but confirm acceptable first-login latency before a Steam
  release (and consider showing the popup immediately + loading async).
- `PRAGMA cipher_integrity_check` is not consumable in this `com.gilzoide.sqlite-net`
  build (a healthy run yields a zero-column result the API rejects) → `quick_check`
  is used; per-page HMAC still fails the keyed open on tampered pages, so tamper is
  still caught.

## 8. Key files

- `Backend/Local/LocalBackend.cs` — encrypted connection, `EnsureOpenAsync` (keyed/serialized
  open), schema, integrity, `.bak`/restore, `OpenedSteamId`, active-save context.
- `Backend/Local/SaveKeyDerivation.cs` — PBKDF2 key + app salt.
- `Backend/Local/LocalSaveBackend.cs` — save-slot CRUD (`ISaveBackend`).
- `Backend/Local/LocalAuthBackend.cs` — offline `Login` synthesis (`IAuthBackend`).
- `Backend/Local/LocalPostLoginGameStateLoader.cs` — thin orchestrator: transitional empties
  then each domain's `ILocalStatusLoader` in Order.
- `Backend/Local/ILocalStatusLoader.cs` / `LocalItemBackend.cs` / `LocalItemDatabase.cs` —
  the per-domain status-load pattern (Backend = API/business, Database = SQLite queries).
- `Backend/` — backend ports + DTOs (`Backend/Dto/`); `Backend/Remote/` server
  adapters; `Backend/Dev/` the dev-only `*ForDev` resolvers.
- `Models/Application/` — `BuildModeState` / `IBuildModeService`, `IReadOnlyActiveSaveContext`.
- `Game/HomesteadSceneEntryGuard.cs` — offline scene-entry guard.
- `ProjectLifetimeScope.cs` — the build-gated composition-root branch.
- `Steam/SteamRuntime.cs` (SDK init) / `Steam/SteamIdProvider.cs` / `Steam/SteamCallbacksDriver.cs` — Steam SDK glue (see `STEAMWORKS.md`).
- `Editor/Diagnostics/RunLocal*Tests.cs`, `RunBootDiSmoke.cs` — the `[MenuItem]` test runners.

## Cross-references

- `STEAM_BUILD_MODE.md` — the Steam-excluded-features list + the "ask before implementing for Steam" rule + the temporary offline build-out TODO.
- `STEAMWORKS.md` — Steamworks SDK, App ID, third-party attribution.
- `.omc/plans/localbackend-steam-login-consensus-plan.md` — consensus plan, ADR, follow-ups.
- `CLIENT_RULE.md` — Store/MVVM layering; `NETWORK_FRAMEWORK.md` — the C2L/L2C request flow; `DI_GUIDE.md` — VContainer rules.
