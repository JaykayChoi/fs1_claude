---
paths:
  - "FS1/Assets/Scripts/LocalBackend/**"
  - "FS1/Assets/Scripts/Network/Backends/**"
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
load) **and** the writes (mutation + validation) the server used to do. Every
decision below follows from this.

## 2. Build modes & backend selection

`BuildMode` (`FS1.Models`): `Dev`, `Release`, `Steam`.
- **Dev / Release** — server-backed (`ILobbyClient` → lobbyd).
- **Steam** — fully local/offline. No lobbyd; `NetworkSession.IsValid` stays false.

Per-domain backend abstraction: an interface + a `Network*` (server) impl + a
`Local*` (offline) impl, selected by a **build-gated composition-root branch** in
`ProjectLifetimeScope` — consumers inject only the interface, the build variance
lives in the composition root:

```
#if FS1_STEAM_RELEASE            // Steam release: Local* fixed at build time
#elif FS1_INCLUDE_LOCALBACKEND   // editor/dev: a resolver picks by BuildMode.Current at runtime
#else                            // mobile/network: Network* fixed
```

Current backends:
- `IAuthBackend` → `NetworkAuthBackend` / `LocalAuthBackend` + `AuthBackendResolver`
- `IPostLoginGameStateLoader` → `NetworkPostLoginGameStateLoader` / `LocalPostLoginGameStateLoader` + `PostLoginLoaderResolver`
- `ISaveBackend` → `LocalSaveBackend` (save-slot CRUD; no Network counterpart needed yet)

**Runtime mode state**: the active mode is an Application State — `BuildMode`
exposed via `IReadOnlyBuildModeState` / `IBuildModeState` + `IBuildModeService`
(`FS1.Models.Application`, registered in `ProjectLifetimeScope`; default `Dev`).
`LoginView` / `LoginViewModel` **write** it (`IBuildModeService.Apply(mode)`) when
the player selects a mode / logs in; the resolvers (`AuthBackendResolver`,
`PostLoginLoaderResolver`) and `HomesteadSceneEntryGuard` **read**
`IReadOnlyBuildModeState.Current`.

Scripting defines:
- `FS1_INCLUDE_LOCALBACKEND` — LocalBackend/Steam code compiled in (editor + Steam builds; excluded from mobile/network).
- `FS1_STEAM_RELEASE` — Steam release (Local* fixed; cheat defense active) = `FS1_INCLUDE_LOCALBACKEND && !UNITY_EDITOR && !DEVELOPMENT_BUILD`.

**Extension point**: adding a new server domain to offline mode = add
`IXxxBackend` + `NetworkXxxBackend` + `LocalXxxBackend` and register them in the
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
- **Save (write path)**: mutations write rows inside a transaction
  (`RunInTransactionAsync`).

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

## 4. Cheat-defense — three independent layers

Threat model: **casual-cheat deterrence for offline single-player** (a player
using a save editor or a memory scanner). Honest ceiling: this is client-side, so
a determined attacker with the binary can bypass any layer — it raises the bar,
it is not unbreakable. Applies in the Steam build only.

The three layers are **independent** — do not conflate them:

| Layer | Threat | Defense | Status |
|---|---|---|---|
| **1. Save file (disk)** | Editing `LocalBackend_*.db` with a SQLite tool | Encryption + integrity + backup/restore | **Implemented** |
| **2. RAM (runtime)** | Memory scanner finds/edits a value (e.g. gold) | `Secure*` obfuscated fields on the Store + a Store mutation chokepoint | **Not yet** |
| **3. Logic / economy** | Invoking a mutation with invalid state (build without resources, exceed caps) | Authoritative local validation | **Opt-in only** |

**Layer 1 — save file.** Per-Steam-user encrypted SQLite
(`LocalBackend_{steamId}.db`, SQLite3MultipleCiphers; 32-byte PBKDF2-SHA256 key
from SteamID + a hardcoded app salt, derived off-thread). Opened lazily/keyed via
`EnsureOpenAsync` (serialized). Every open verifies integrity (`PRAGMA
quick_check`) + a structural sanity check on `save_files`; a rolling verified
`.bak` is refreshed after each committed write and after a verified open; on
open/verify failure the DB is restored from `.bak`, recreated fresh (losing the
save, logged) only when no valid backup exists. **Independent of the
persistence/mutation model.** Files: `LocalBackend.cs`, `SaveKeyDerivation.cs`.

**Layer 2 — RAM (this is where memory defense lives).** Wrap cheat-sensitive
in-RAM values (gold, key resource counts) in self-implemented
`SecureInt`/`SecureLong`/`SecureFloat` (XOR/offset obfuscation, so a memory scan
cannot find the plaintext) **on the offline Store's backing fields**, and route
**all** user-data writes through the Store's single validated mutation API
(range/sanity checks). This is **independent of Layer 3** — it works whether or
not mutations are economically validated, and is the correct home for memory
defense (it does not require an authoritative backend). `Secure*` compiles to
plain wrappers (zero overhead) in non-Steam builds.

**Layer 3 — logic/economy (NOT default; opt-in per mutation).** The default
offline mutation path is **thin**: the Store / local backend applies + persists a
mutation with **input/range validation only**, NOT full economic validation — we
do **not** port lobbyd's whole rule set client-side. For a specific
cheat-sensitive mutation (e.g. earning currency), economic validation can be added
**selectively** by calling a local validator inside that Store/backend mutation
method, without a full rewrite. Raises the bar exactly where a value is worth
protecting.

Why this split: Layers 1+2 already cover the stated casual threat (save editor +
memory scanner). Layer 3 defends against *logic abuse*, a higher tier and a much
larger (server-rule-porting) effort — pay for it only where it matters.

## 5. Offline identity, status & scene/session behavior

- **Login**: Steam mode has no server account. `LocalAuthBackend` synthesizes the
  `Login` locally — `AccountId`/`UserId` from a per-save locally-minted `OwnerId`,
  `Nickname` from the save's character name (fallback `"Player"`), `SessionId =
  "local:{saveId}"`, `SessionTimeoutSec = int.MaxValue`. It does **not** populate
  `NetworkSession` (so `NetworkSession.IsValid` stays false — any future
  session-required check must guard on `BuildMode.Steam`). It publishes the `Login`
  on `NetworkEventBus` so `AccountStore` etc. populate exactly as on the Dev path.
- **Post-login status**: in server mode `NetworkPostLoginGameStateLoader.LoadAllAsync()`
  calls 5 lobbyd fetches (`ReqItemStatus` / `ReqFacilityStatus` / `ReqCrewStatus`
  / `ReqFleetStatus` / `ReqMailStatus`). In Steam mode `LocalPostLoginGameStateLoader`
  publishes the 5 matching **empty** status events — **no lobbyd calls**. Once
  domain tables exist (§3/§6), this loader builds real DTOs from rows.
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
2. **Read**: in the domain's `Local*` loader (or by extending
   `LocalPostLoginGameStateLoader`), `SELECT` rows → build the L2C status DTO →
   `Publish<TStatus>` (replacing the empty stub). Keep the publish order
   consistent with `NetworkPostLoginGameStateLoader`. (Use a settable POCO row —
   sqlite-net cannot map init-only records.)
3. **Backend pair (if the domain has mutations)**: add `IXxxBackend` +
   `NetworkXxxBackend` (wraps `lobby.ReqXxx`) + `LocalXxxBackend` (SQLite + local
   logic), register in the composition-root branch (mirror `IAuthBackend`).
   Consumers inject `IXxxBackend` only.
4. **Memory defense (Layer 2)**: in the offline path the Store gains mutation
   methods — wrap cheat-sensitive values in `Secure*` and make the Store's
   validated mutation API the single write chokepoint. Cross-domain effects go
   through the owning Store's chokepoint (e.g. Facility.Buy → `ItemStore.Spend`).
5. **Persist**: mutations write rows within a transaction. Layer 1 (encryption +
   `.bak`/restore) covers them automatically.
6. **Economic validation (Layer 3, optional)**: for a cheat-sensitive mutation,
   validate resources/caps in the `Local*` backend / Store method before applying.
7. **Migration**: bump `save_version` and handle migration when a domain table
   schema changes.

## 7. Current status

- **Implemented**: login (`IAuthBackend`), save-slot management (`ISaveBackend`:
  create / list / load / delete + 100-cap), save-file encryption / integrity /
  backup-restore (Layer 1), the `BuildMode` Application State, the scene guard,
  and the Steam-mode `SessionRecoveryManager` guard.
- **Not yet implemented**: domain tables + real status load/save (the post-login
  status loaders publish empty events today); `Secure*` + the Store memory-defense
  chokepoint (Layer 2); economic validation (Layer 3). The concrete build-out plan
  + progress for these is the temporary TODO in `STEAM_BUILD_MODE.md`.

## Testing

Tests are **custom static `[MenuItem]` runners** under `Editor/Diagnostics/` (NOT
NUnit / Unity Test Framework — the client has no `.asmdef`), invoked via
`unity-cli exec "FS1.Editor.Diagnostics.RunXxx.RunAllTests();"` and reporting
`✓/✗` + a `=== N passed, M failed ===` summary to the console. Existing runners:
`RunLocalSaveBackendTests`, `RunSaveEncryptionTests`, `RunLocalAuthBackendTests`,
`RunBootDiSmoke`. Mirror these for new domains. unity-cli quirks (no `--usings`,
no `await` in `exec`, `ResetPool()` before file ops, etc.) → `UNITY_CLI.md`.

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

- `LocalBackend.cs` — encrypted connection, `EnsureOpenAsync` (keyed/serialized
  open), schema, integrity, `.bak`/restore, `OpenedSteamId`, active-save context.
- `SaveKeyDerivation.cs` — PBKDF2 key + app salt.
- `LocalSaveBackend.cs` — save-slot CRUD (`ISaveBackend`).
- `LocalAuthBackend.cs` — offline `Login` synthesis (`IAuthBackend`).
- `LocalPostLoginGameStateLoader.cs` — status publishing (currently empty; the §6
  read path extends here).
- `Network/Backends/` — interfaces, DTOs, resolvers (`AuthBackendResolver`,
  `PostLoginLoaderResolver`).
- `Models/Application/` — `BuildModeState` / `IBuildModeService`, `IReadOnlyActiveSaveContext`.
- `Game/HomesteadSceneEntryGuard.cs` — offline scene-entry guard.
- `ProjectLifetimeScope.cs` — the build-gated composition-root branch.
- `SteamIdProvider.cs` / `SteamCallbacksDriver.cs` — Steam SDK glue (see `STEAMWORKS.md`).
- `Editor/Diagnostics/RunLocal*Tests.cs`, `RunBootDiSmoke.cs` — the `[MenuItem]` test runners.

## Cross-references

- `STEAM_BUILD_MODE.md` — the Steam-excluded-features list + the "ask before implementing for Steam" rule + the temporary offline build-out TODO.
- `STEAMWORKS.md` — Steamworks SDK, App ID, third-party attribution.
- `.omc/plans/localbackend-steam-login-consensus-plan.md` — consensus plan, ADR, follow-ups.
- `CLIENT_RULE.md` — Store/MVVM layering; `NETWORK_FRAMEWORK.md` — the C2L/L2C request flow; `DI_GUIDE.md` — VContainer rules.
