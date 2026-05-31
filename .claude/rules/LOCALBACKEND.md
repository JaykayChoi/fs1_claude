---
paths:
  - "FS1/Assets/Scripts/Backend/**"
  - "FS1/Assets/Scripts/Steam/**"
---

## 1. The one fact that shapes everything

Steam mode has **no lobbyd**, so the local backend must own **both** the reads (status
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
- `ISaveBackend` → `LocalSaveBackend` (save-slot CRUD business) + `LocalSaveDatabase`
  (the Save DB layer: all save SQL + the New-Game seed composite tx); no Remote counterpart needed yet
- Domain mutation ports (ports-always — gameplay/console never call `ILobbyClient`
  directly): `IFacilityBackend` / `IMailBackend` / `IFleetBackend` (+ dev-gated
  `ICheatBackend`). Signatures mirror `ILobbyClient` (carry `NetworkResponse` / `Proto`),
  so the ports are call-site-compatible, not yet transport-neutral. **`IFacilityBackend`
  is offline** — `LocalFacilityBackend` (Move + Buy) + `FacilityBackendResolverForDev`,
  a build-gated triad like `IAuthBackend`. `IMailBackend` / `IFleetBackend` are still
  bound directly to `Remote*`; each gains its `Local*` + resolver triad as it goes
  offline (so `BuildMode.Steam` Mail/Fleet mutations are unsupported until then).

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

**Runtime authority = an in-memory model, exactly like lobbyd.** lobbyd does not
re-read MySQL to validate each request — it holds the user's state in an in-memory
session store (`genv`, e.g. `s.Store().Facility`), validates against that, and
persists changes to MySQL. The offline backend mirrors this: each `LocalXBackend`
loads its domain rows from the encrypted DB into an **in-memory authoritative model**
at login/first-use and treats that model as the runtime source of truth. Because that
model lives in the player's RAM, its **cheat-sensitive numeric fields are
`Secure*`-wrapped** (§4 Layer 2) — that is what makes the RAM layer real, not the
encrypted-DB read. The encrypted DB is persistence-at-rest (Layer 1); the in-memory
`Secure*` model is the runtime authority (Layer 2); the validation logic is the rules
(Layer 3).

- **Load (read path)**: each `LocalXBackend` `SELECT`s its rows → populates its
  **in-memory `Secure*` model** → builds the L2C status DTO (`ItemStatus { List<Item> }`,
  …) from that model → `eventBus.Publish<TStatus>(...)` on `NetworkEventBus`. The
  existing `Store`s then populate **exactly as in server mode** (they subscribe to the
  same event types). Reuses the whole client pipeline unchanged.
- **Save (write path)**: a `LocalXBackend` validates the request **against its
  in-memory `Secure*` model** (never the Store), then on success mutates the model and
  writes the rows inside a transaction (`RunInTransactionAsync`), and **publishes the
  resulting L2C event** so the existing `Store` ingests it — the Store is never mutated
  directly (it stays identical to server mode). A failed check rejects exactly as lobbyd
  would, without persisting. Cheat-defense detail: §4 + `STEAM_BUILD_MODE.md`
  § Cheat-Defense Policy.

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

### New-save seeding

New-save seeding is the Save domain's cross-domain **composite transaction**:
`LocalSaveDatabase.CreateNewSaveAsync` owns the single transaction and, after the
`save_files` / `save_state` inserts, calls each domain's conn-taking
`LocalXDatabase.SeedDefaults(conn, …)` primitive on that SAME connection, so the whole
starter state commits atomically (the go `wdb` composer pattern). `LocalSaveBackend` stays
pure business (mint ids, gather CMS rows) and owns no SQL. The seeds mirror lobbyd's
`giveDefaults`: default **items**
(stack-merged / unique / vault per `ItemTypeEx`), **facilities** (the `IsOwned`
defaults, `State = Placed`), **fleets** (all default fleets, at-rest: `pos == target`,
`move_start_us = NULL`), and **mail** (the default mail, with its CMS attachment
**materialized** into the row — the offline Mail load has no CMS-attachment fallback, so
seeding `NULL` would lose the reward). **Crew-type *default items* are routed OUT of the
`items` table** by `ItemTypeEx.BelongsInItemsTable` (mirroring the go server's
`saveItemsBatch`) and seeded into `crews` instead — so a default item that is actually a
starter crew lands in `crews`, not dropped (lobbyd seeds no crew default table; crews
arrive solely via these crew-type default items). **Facility-type default *items* are
likewise excluded from `items`, but offline does NOT yet re-route them into `facilities`** —
no facility-type default item exists in current CMS data (so nothing is dropped today), but
one added later would be silently lost offline until a `SeedDefaultFacilitiesFromItems`
mirror is added. (The separate `CmsDefaultFacility` table IS seeded — a different path from
facility-type default *items*.) Instance ids
(`item_id` / `mail_id` / `facility_id`) are minted `SELECT MAX(id)+1` per save (no server
snowflake — deterministic, single-player); `crew_no` / `fleet_idx` are natural keys.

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

**Layer 1 — save file** Per-user **encrypted** SQLite
(SQLCipher / `SQLite3MultipleCiphers`, PBKDF2 key from SteamID + app salt) +
open-time integrity (`quick_check` + per-page HMAC + `save_files` sanity) + rolling
`.bak`/restore. Casual-cheat deterrence only. Code: `LocalBackend.cs`,
`SaveKeyDerivation.cs`. (`.bak` write-rule for new mutations: §6 step 5.)

**The invariant that keeps it effective** (convention, not compiler-enforced): **all
persisted gameplay state lives in the encrypted DB and is reached only through
`LocalBackend`'s keyed/verified connection.** Voided by: state persisted outside the
DB (PlayerPrefs / plaintext file / second un-encrypted SQLite); any open bypassing
`EnsureOpenAsync` (unkeyed/unverified connection); or a weakened `SaveKeyDerivation`
(constant key / changed `AppSalt`).

**Client unchanged.** Stores stay pure caches; gameplay calls `IXxxBackend`.
Offline state reaches a Store only via L2C events a `LocalXBackend` publishes —
**never add Steam-specific methods, validation, or `Secure*` to a Store**.

**Layer 3 — logic/economy (the offline authority).** Each `LocalXBackend` does what
lobbyd does server-side: (1) **validate** the request against its **own in-memory
`Secure*` model** (never the Store; the model is loaded from the encrypted DB at
login, exactly as lobbyd validates against its `genv` session store) — the
cheat-relevant invariants (resource sufficiency, caps, non-negative); (2) on success
**mutate the model and persist** the change in a transaction; (3) **publish** the
resulting L2C event(s) on `NetworkEventBus` so the existing Store ingests them. A
failed check rejects exactly as lobbyd would (same error path), without persisting.
Validation scope = the cheat-relevant invariants, not a full go-rule port. This is
the **primary runtime defense**.

**Layer 2 — RAM (the in-memory authoritative model; required, backend-only).**
Because Layer 3 validates against the backend's in-memory model (§3) and that model
lives in the player's RAM, the model **is** the value a memory scanner would target —
so its cheat-sensitive numeric fields **must** be wrapped in
`SecureInt`/`SecureLong`/`SecureFloat` (XOR/offset obfuscation; `==`/`!=`/`GetHashCode`;
implicit→plain; `#if` → plain wrapper, zero overhead in non-Steam builds). The backend
validates against these `Secure*` values, so editing the plaintext in RAM does not pass
validation. `Secure*` is **never used on a Store** — the Store stays a pure display
cache with no defense (the hard rule); the in-RAM Store value is display-only and a
memory editor only changes the display, while the backend rejects the action on its own
`Secure*` model. Wrap only the cheat-relevant numeric fields (amounts, positions,
states, levels); plain display fields (names, text) need no wrapper. A load-only
domain (no mutation in its `LocalXBackend`) still holds its `Secure*` model for
`genv`-parity and forward-consistency, so later mutations and cross-domain checks
(e.g. crew↔facility) validate against the same protected state.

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
  All five domains (Item/Facility/Crew/Fleet/Mail) load real data — every transitional
  empty has been removed as its loader shipped, so the orchestrator now runs only real
  loaders. There is **no empties fallback** anymore: a future not-yet-built domain would
  publish nothing and its Store would keep stale/zero state, so every status domain MUST
  ship a loader (re-introduce a typed-empty pre-publish if a transitional gap is ever
  needed).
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

The permanent pattern for porting a server domain to offline mode. For domain `X`
(the established examples: the Item/Crew/Fleet/Mail loaders and the Facility
load+Move+Buy backend):

1. **Table**: add the domain table(s) to `LocalBackend.EnsureSchemaAsync`,
   mirroring the L2C DTO fields; key by `save_id`; FK → `save_files` CASCADE;
   include `save_version`.
2. **Read** (two classes per domain — see `LocalItemBackend` + `LocalItemDatabase`):
   a DB-query class `LocalXDatabase` (+ `ILocalXDatabase` for test-mockability) owns the
   `SELECT` + row→DTO mapping (settable POCO row — sqlite-net cannot map init-only
   records); an API class `LocalXBackend : ILocalStatusLoader` (load-only) or
   `: IXBackend, ILocalStatusLoader` (mutation) loads the rows into its **in-memory
   `Secure*` model** (§3 / §4 Layer 2), assembles the L2C status DTO from that model,
   and `Publish`es it. Register both in the composition-root
   `#if FS1_INCLUDE_LOCALBACKEND` block (`LocalXBackend` `.As<ILocalStatusLoader>()`) —
   the orchestrator auto-runs it in `Order` — then delete that domain's transitional
   empty in `LocalPostLoginGameStateLoader`.
3. **Mutation backend (if the domain has mutations)**: add `IXxxBackend` +
   `RemoteXxxBackend` (wraps `lobby.ReqXxx`) + `LocalXxxBackend`, register in the
   composition-root branch (mirror `IAuthBackend`). Gameplay injects `IXxxBackend`
   only — unchanged across modes. **If the domain is BOTH a status loader AND a mutation
   backend** (like Facility), `LocalXxxBackend` implements `IXxxBackend, ILocalStatusLoader`
   and MUST be registered **exactly once** — in the port triad as
   `.As<ILocalStatusLoader>().AsSelf()`, with the `*ForDev` resolver injecting that
   `.AsSelf()` concrete — NOT once in the loader block AND again in the triad. Two
   registrations = two instances, and the mutation then validates a model the loader
   never populated (every mutation spuriously rejects). `RunBootDiSmoke` asserts the
   loader instance is reference-equal to the resolver-injected authority.
4. **`LocalXxxBackend` = the offline authority (like lobbyd)**: validate the
   request **against its in-memory `Secure*` model** (never the Store; the model is
   loaded from the encrypted DB, like lobbyd's `genv`) — the cheat-relevant invariants
   (resource sufficiency, caps, non-negative); on success mutate the model and persist
   in a transaction; then **publish the resulting L2C event(s)** so the existing Store
   ingests them; a failed check rejects like lobbyd, without persisting (mirror the go
   reject codes — e.g. not-found → `InvalidParam`, bad-state → `InvalidState`).
   **Never add methods or `Secure*` to a Store.** Mutate the model + publish **after**
   the tx commits (so a tx throw leaves model == DB); the continuation resumes on the
   main thread via the captured SyncContext (the established `LocalItemBackend` pattern —
   no explicit `SwitchToMainThread`).
   - **Cross-domain item changes** (e.g. `Facility.Buy` spends materials; `Mail.Receive`
     would grant rewards): there is **no `IItemBackend`** — items are mutated through the
     **shared `Secure*` items model** (`LocalItemModel`, a DI singleton the Item loader
     fills and every mutation backend injects; it is NOT `new`d privately). Validate
     sufficiency against it, then deduct/grant in the model + the `items` rows **in the
     same transaction** as the domain's own rows. Item amounts stack-merge by `item_no`;
     unique items are one row each (`ItemTypeEx.IsUniqueType`).
   - **GOTCHA — drive `ItemStore` yourself.** Online, `ItemStore` is updated by
     `NetworkClientBase.DispatchResponseEffects`, which reflectively reads the L2C
     response's `ItemDiff` property → publishes `ItemDiffEvent` (a **delta**, applied
     `existing.Amount + d.Amount`, matched by `Id`) and its `ItemStatus` property →
     `ItemStatusEvent` (post-state per-`Id` upsert). **That bridge runs only in the
     online `SendAsync` path** — an offline backend publishing its L2C event straight on
     `NetworkEventBus` bypasses it, so `ItemStore` would NOT update. The offline mutation
     backend must therefore **also publish the matching `ItemDiffEvent`/`ItemStatusEvent`
     itself** (build `ItemDiff` as negative-amount **deltas** carrying each affected
     row's `Id`). `FacilityStore`/`MailStore` subscribe to their own L2C event directly,
     so only the item side needs this manual bridge. (`Facility.Buy` does exactly this:
     publishes `FacilityBuy` for `FacilityStore` + `ItemDiffEvent` for `ItemStore`.)
5. **Refresh the backup after the commit**: call `backend.BackupVerifiedAsync(steamId)`
   right after the transaction commits (as `LocalSaveBackend` does). Encryption +
   integrity are automatic, but the `.bak` is **write-driven** — **once per
   transaction, not per table** (a `Facility.Buy` call also covers the `items` rows it
   wrote). Skip it and the write is missing from the snapshot until the next open.
6. **`Secure*` on the in-memory model (required, backend-only)**: wrap the model's
   cheat-relevant numeric fields (amounts, positions, states, levels) in
   `SecureInt`/`SecureLong`/`SecureFloat` so Layer 3 validates against obfuscated RAM
   (§4 Layer 2). Plain display fields (names, text) need no wrapper. **Never on a Store.**
7. **Migration**: bump `save_version` and handle migration when a domain table
   schema changes.

## Testing

Tests are **custom static `[MenuItem]` runners** under `Editor/Diagnostics/` (NOT
NUnit / Unity Test Framework — the client has no `.asmdef`), invoked via
`unity-cli menu "FS1/Test/Run Xxx Tests"` (prefer `menu` over `exec` to fire these —
see `UNITY_CLI.md`) and reporting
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
- `Backend/Local/LocalSaveBackend.cs` — save-slot CRUD business (`ISaveBackend`); owns no SQL.
- `Backend/Local/LocalSaveDatabase.cs` — the Save DB layer (`ILocalSaveDatabase`): all
  `save_files` / `save_state` SQL + the New-Game seed **composite transaction** that calls
  each domain's conn-taking `SeedDefaults(conn, …)`.
- `Backend/Local/LocalAuthBackend.cs` — offline `Login` synthesis (`IAuthBackend`).
- `Backend/Local/LocalPostLoginGameStateLoader.cs` — thin orchestrator: transitional empties
  then each domain's `ILocalStatusLoader` in Order.
- `Core/Base/SecureNumeric.cs` — `SecureInt`/`SecureLong`/`SecureFloat`, the Layer-2
  RAM-obfuscation primitive (per-instance XOR key; plain zero-overhead wrapper in non-Steam builds).
- `Backend/Local/ILocalStatusLoader.cs` / `LocalItemBackend.cs` / `LocalItemDatabase.cs` /
  `LocalItemModel.cs` / `ItemRowMapper.cs` — the per-domain pattern: `LocalXDatabase` (SQLite
  queries) → `LocalXModel` (in-memory `Secure*` authoritative model) → `LocalXBackend`
  (API/business; load + any mutation). `LocalItemModel` is the **shared** cross-domain items model.
- `Backend/Local/LocalFacilityBackend.cs` + `Backend/Dev/FacilityBackendResolverForDev.cs` —
  the first offline mutation domain (load + Move + Buy); the single instance is both the
  loader and the `IFacilityBackend` authority.
- `Backend/` — backend ports + DTOs (`Backend/Dto/`); `Backend/Remote/` server
  adapters; `Backend/Dev/` the dev-only `*ForDev` resolvers.
- `Models/Application/` — `BuildModeState` / `IBuildModeService`, `IReadOnlyActiveSaveContext`.
- `Game/HomesteadSceneEntryGuard.cs` — offline scene-entry guard.
- `ProjectLifetimeScope.cs` — the build-gated composition-root branch.
- `Steam/SteamRuntime.cs` (SDK init) / `Steam/SteamIdProvider.cs` / `Steam/SteamCallbacksDriver.cs` — Steam SDK glue (see `STEAMWORKS.md`).
- `Editor/Diagnostics/RunLocal*Tests.cs`, `RunBootDiSmoke.cs` — the `[MenuItem]` test runners.
