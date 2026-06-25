---
paths:
  - "FS1/Assets/Scripts/Backend/**"
  - "FS1/Assets/Scripts/Steam/**"
---

## 1. The one fact that shapes everything

Steam mode has **no lobbyd**, so the local backend must own **both** the reads (status
load) **and** the writes (mutation + validation) lobbyd owns online — **while
the client `Store`s and gameplay call sites stay UNCHANGED across modes**. The
localbackend mimics the go server (validate → persist → publish L2C events; the
Store just ingests them like a go server response), so the Steam build never alters
existing client code. Every decision below follows from this.

## 2. Build modes & backend selection

`BuildMode` (`FS1.Models`): `Dev`, `Release`, `Steam`.
- **Dev / Release** — go-server-backed (`ILobbyClient` → lobbyd).
- **Steam** — fully localbackend. No lobbyd; `NetworkSession.IsValid` stays false.

Per-domain backend abstraction: an interface + a `Remote*` (go server) impl + a
`Local*` (localbackend) impl, selected by a **build-gated composition-root branch** in
`ProjectLifetimeScope` — consumers inject only the interface, the build variance
lives in the composition root:

```
#if FS1_STEAM_RELEASE            // Steam release: Local* fixed at build time
#elif FS1_INCLUDE_LOCALBACKEND   // editor/dev: a resolver picks by BuildMode.Current at runtime
#else                            // mobile/network: Remote* fixed
#endif
```

Namespace layout (folder = namespace):
- `FS1.Backend` — backend ports + DTOs (`Backend/Dto/` = `FS1.Backend.Dto`):
  `IAuthBackend`, `ISaveBackend`, `IPostLoginGameStateLoader`, `IAuthRequest`,
  `IAuthCredentialStore` (+ `MemoryAuthCredentialStore` / `NoOpAuthCredentialStore`),
  `DevAuthRequest` / `SteamAuthRequest`, save DTOs.
- `FS1.Backend.Remote` — go-server-backed adapters (thin `ILobbyClient` wrappers). Un-gated.
- `FS1.Backend.Local` — localbackend adapters + infrastructure (DB / encryption core).
  `#if FS1_INCLUDE_LOCALBACKEND`.
- `FS1.Backend.Dev` — the dev-only `*ForDev` resolvers. `#if FS1_INCLUDE_LOCALBACKEND`.
- `FS1.Steam` — Steamworks SDK glue (`SteamRuntime` / `SteamIdProvider` / `SteamCallbacksDriver`);
  the only module that touches the SDK directly. `#if FS1_INCLUDE_LOCALBACKEND`.

### Current backends (the triads)

Each mutation domain ships the triad `IXxxBackend` + `RemoteXxxBackend` +
`LocalXxxBackend` + a dev-gated `XxxBackendResolverForDev` (ports-always —
gameplay/console never call `ILobbyClient` directly). Signatures mirror
`ILobbyClient` (carry `NetworkResponse` / `Proto`), so the ports are
call-site-compatible, not transport-neutral. **Per-domain mechanics live as header
comments on each `LocalXxxBackend` (and its model/database/world classes) — read those
before touching a domain.** One line each:

The per-domain unit is a layered set mirroring the go server's `route → world → genv`
split. Where the go server has a `world/wX` package with domain logic, the localbackend
domain is a **QUAD**: `LocalXBackend` (the route — port surface, `mutationLock`, the DB
tx + lock order, `BackupVerifiedAsync`, every `eventBus.Publish`, the freshness guard) +
`LocalXWorld` (the world — the validate / value / diff / model-mutate / refresh domain
logic over the shared `Secure*` models) + `LocalXDatabase` (the store — SQL) +
`LocalXModel` (the genv — in-memory `Secure*` authority). Where the go server keeps the
logic in route/genv (no `world/wX` package), the localbackend domain has NO world and the
logic stays on the `LocalXBackend`.

| Domain | Localbackend authority | Role |
|---|---|---|
| Auth | `LocalAuthBackend` (`IAuthBackend`) | localbackend `Login` synthesis |
| Post-login | `LocalPostLoginGameStateLoader` (`IPostLoginGameStateLoader`) | thin orchestrator: runs each `ILocalStatusLoader` in `Order` |
| Save | `LocalSaveBackend` (`ISaveBackend`, no Remote yet) + `LocalSaveDatabase` | save-slot CRUD business / all save SQL + New-Game seed composite tx |
| Item | `LocalItemBackend` (load-only, no port) | fills the **shared** `LocalItemModel` every mutation backend spends/grants against — there is **no `IItemBackend`**; cross-domain item changes live inside the granting/spending backend |
| Facility | `LocalFacilityBackend` (`IFacilityBackend`) | load + Move / Buy / Keep / `facility/assignCrew` / LevelUpStorage + the storage-level cheat write; `LocalFacilityModel` is a shared singleton (grant backends READ its `PlacedStorageCapacity`) |
| Fleet | `LocalFleetBackend` (`IFleetBackend`) | load (ships ride `FleetStatus.Ships` — no standalone ship backend/model) + `fleet/target`/`path`/`arrive` + `fleet/assignCrew`; reuses the client's own `OceanPathfinder` |
| Crew | `LocalCrewBackend` (load-only, no port) | fills the **shared** `LocalCrewModel`; assignment is cross-domain (below) |
| Mail | `LocalMailBackend` (`IMailBackend`) | load + `mail/read`/`receive`/`receiveAll`/`delete`; attachment grants via the shared `LocalItemModel` |
| Track | `LocalTrackBackend` (`ITrackBackend`) | the ROUTE: ONE instance, three roles — status loader (Order 5), GetItem accumulation entry point (same-tx, injected by Mail/Cheat/Facility), and accept/reward/goto mutation authority. Owns the tx/lock/publish/freshness; the quest/track domain logic (completion judgment, value compute, accumulate/apply, reward advance, status refresh) lives in `LocalTrackWorld` |
| Cheat | `LocalCheatBackend` (`ICheatBackend`, dev-only gate) | item / mail / delUniqueItem cheats; delegates quest-goto → Track and storage level → Facility (the domain authorities) |
| Trade | `LocalTradeBackend` (`ITradeBackend`) | `trade/port_status`·`buy`·`sell`; PURE composition (no own table/model/loader) — validates/mutates the shared `LocalItemModel` (gold) + `LocalFleetModel` (cargo); economy via the injected `ILocalBackendTradeEconomy` placeholder (byte-mirror of `genv.TradeStore`); emits no `TrackDiff` (go-server parity) |
| User | `LocalUserBackend` (`IUserBackend`) | `user/registerNickname` → `users.character_name`; NOT a status loader, holds no `Secure*` model |
| Prologue | `LocalPrologueBackend` (`IPrologueBackend`) | idempotent `users.is_prologue_seen` ACK; NOT a status loader, holds no `Secure*` model |

### World tier (the localbackend `world/wX` mirror)

A `LocalXWorld` (namespace `FS1.Backend.Local.World`, `Backend/Local/World/`) exists ONLY
where the go server has a `world/wX` package carrying domain logic; method names map 1:1
against that go package so the localbackend authority greps against the same vocabulary as the
go server. Each is a `Lifetime.Singleton .AsSelf()` injected into the relevant
`LocalXBackend` ctor(s); it holds the validate / value / diff / model-mutate / refresh
logic over the shared `Secure*` models, while the backend keeps the route surface
(tx/lock/publish/freshness/`BackupVerifiedAsync`).

| Tier | Domains | World class | Notes |
|---|---|---|---|
| **Heavy** | Item / Track / Mail | `LocalItemWorld` (go `witem`), `LocalTrackWorld` (go `wtrack`), `LocalMailWorld` (go `wmail`) | substantial domain logic — item economy / quest completion + accumulate / mail attachment + state flips |
| **Thin** | Facility / Fleet | `LocalFacilityWorld` (go `wfacility`), `LocalFleetWorld` (go `wfleet`) | thin pass-through; both delegate their crew-derive to `LocalAssignmentRebuilder`. `LocalFleetWorld` consolidated the homestead dock gate once duplicated in Fleet + Facility backends |
| **None** | Crew, Trade, Cargo, Port, Cheat, Auth, Save, User, Prologue | — | go keeps the logic in route/genv, so localbackend keeps it on the `LocalXBackend` |

**Disambiguator — "logic-on-backend" now has TWO meanings**: (a) intentional
route-resident logic that go ALSO keeps in route/genv (go-faithful), vs (b) a domain that
simply has no world at all. The world-tier table above is the ONLY disambiguator between
the two — keep it current when a domain gains or loses a world.

**Crew assignment (cross-domain, no `ICrewBackend`)**: `crews.assigned_id` +
`ship_cabin_idx` are the SINGLE persisted assignment state — facility/ship views are
DERIVED in memory, rebuilt only by `LocalAssignmentRebuilder` (run before every
assignment-showing emission and before facility Keep). The `facility/assignCrew` /
`fleet/assignCrew` authorities (`LocalFacilityBackend` / `LocalFleetBackend`) validate
against and mutate the SAME shared `LocalCrewModel` the load-only `LocalCrewBackend`
fills, persisting via `LocalCrewDatabase.UpdateAssignmentsAsync` (one tx per
change-set; assignCrew touches ONLY crews). Cabin ordering (1-based, cabin 1 =
captain), the plain-not-`Secure*` decision, and the Keep same-tx crew clear: header
comments in `LocalCrewModel.cs` / `LocalAssignmentRebuilder.cs` / `LocalCrewDatabase.cs`
(+ `SQLITE_SCHEMA.md` § crews).

**Runtime mode state**: the active mode is an Application State — `BuildMode`
exposed via `IReadOnlyBuildModeState` / `IBuildModeState` + `IBuildModeService`
(`FS1.Models.Application`, registered in `ProjectLifetimeScope`; default `Dev`).
`LoginView` / `LoginViewModel` **write** it (`IBuildModeService.Apply(mode)`) when
the player selects a mode / logs in; the resolvers and `HomesteadSceneEntryGuard`
**read** `IReadOnlyBuildModeState.Current`.

Scripting defines:
- `FS1_INCLUDE_LOCALBACKEND` — LocalBackend/Steam code compiled in (editor + Steam builds; excluded from mobile/network).
- `FS1_STEAM_RELEASE` — Steam release (Local* fixed; cheat defense active) = `FS1_INCLUDE_LOCALBACKEND && !UNITY_EDITOR && !DEVELOPMENT_BUILD`.

**Extension point**: adding a new go server domain to localbackend mode = add
`IXxxBackend` + `RemoteXxxBackend` + `LocalXxxBackend` and register them in the
same composition-root branch. Mirror `IAuthBackend`. (Step-by-step in §6.)

## 3. Persistence model — DECISION: domain tables (option B)

Game data is persisted as **per-domain SQLite tables** that mirror the L2C status
DTO shapes, inside the encrypted local DB. (The alternative — one opaque
`save_blob` per save — was considered; domain tables were chosen for
queryability, granular load/update, and symmetry with the go server schema.)

**Runtime authority = an in-memory model, exactly like lobbyd.** lobbyd does not
re-read MySQL to validate each request — it holds the user's state in an in-memory
session store (`genv`), validates against that, and persists changes to MySQL. The
localbackend mirrors this: each `LocalXBackend` loads its domain rows from the
encrypted DB into an **in-memory authoritative model** at login/first-use and treats
that model as the runtime source of truth. Because that model lives in the player's
RAM, its **cheat-sensitive numeric fields are `Secure*`-wrapped** (§4 Layer 2). The
encrypted DB is persistence-at-rest (Layer 1); the in-memory `Secure*` model is the
runtime authority (Layer 2); the validation logic is the rules (Layer 3).

- **Load (read path)**: each `LocalXBackend` `SELECT`s its rows → populates its
  **in-memory `Secure*` model** → builds the L2C status DTO from that model →
  `eventBus.Publish<TStatus>(...)` on `NetworkEventBus`. The existing `Store`s then
  populate **exactly as in go-server mode**.
- **Save (write path)**: a `LocalXBackend` validates the request **against its
  in-memory `Secure*` model** (never the Store), then on success mutates the model and
  writes the rows inside a transaction, and **publishes the resulting L2C event** so
  the existing `Store` ingests it — the Store is never mutated directly. A failed
  check rejects exactly as lobbyd would, without persisting. Cheat-defense detail:
  §4 + `STEAM_BUILD_MODE.md` § Cheat-Defense Policy.

### Current SQLite schema

The full table-by-table schema (the snapshot the migration chain produces) is the
canonical record in `SQLITE_SCHEMA.md` — do not duplicate column lists here. The
tables are `users`, `save_state`, `items`, `crews`, `ships`, `fleets`, `mails`,
`facilities`, `main_quests`, `play_tracks`, plus the `migrations` ledger. Invariants:
every domain table keys on `user_id` with `FK → users(user_id) ON DELETE CASCADE`;
`users.user_id` is AUTOINCREMENT (DB-assigned at INSERT, never minted client-side —
the C# `SaveId` struct wraps it); schema version is per-DB — the set of applied ids in
the `migrations` table (§7) — and domain tables carry no version column. New domain
tables are added by a migration, never inline (`SQLITE_SCHEMA.md` § Changing the schema).

### New-save seeding

New-save seeding is the Save domain's cross-domain **composite transaction**:
`LocalSaveDatabase.CreateNewSaveAsync` owns the single transaction and, after the
`users` + `save_state` inserts, calls each domain's conn-taking
`LocalXDatabase.SeedDefaults(conn, userId, …)` primitive on that SAME connection, so
the whole starter state commits atomically. `LocalSaveBackend` stays pure business
(mint the `account_id`, gather CMS rows) and owns no SQL. The seeds mirror lobbyd's
`giveDefaults` (default items / facilities / fleets / mail). The routing rules —
crew-type default items re-routed into `crews`, the facility-type-default-item
no-reroute caveat, mail-attachment materialization, `MAX(id)+1` instance-id minting —
live as comments at the seed sites: `LocalSaveDatabase.cs`,
`LocalItemDatabase.SeedDefaults`, `LocalCrewDatabase.SeedDefaults`,
`LocalMailDatabase.SeedDefaults`.

### Connection & active-save lifecycle

Per-user DB at `Application.persistentDataPath/LocalBackend_{steamId}.db`
(the encryption key is per-SteamID). Player builds encrypt this file; the Unity Editor
and CLI/batchmode tests instead open an UNENCRYPTED `LocalBackend_{steamId}.editor.db`
beside it — a DISTINCT filename because encrypted and plaintext files are not
interchangeable (a cross-mode open throws `SQLITE_NOTADB`) — for DB-viewer access and
fast (no-PBKDF2) test opens. The mode is the `LocalBackend.encrypt` field: `#if
UNITY_EDITOR` defaults to plaintext, every player build (INCLUDING development
Windows/standalone builds) encrypts; the diagnostics factory
`LocalBackend.CreateEncryptingWithKeyForTest` (with a fixed raw key) forces encryption for
the encrypted-path parity suites. The open is **deferred, keyed, and serialized**
(`EnsureOpenAsync(steamId)`); the DB owner is **`OpenedSteamId`, not the active-save
context** — steamId-less methods (`LoadSaveAsync` / `DeleteSaveAsync` /
`AutoSaveAsync`) operate on the already-open DB and must NOT re-open by a stale
`ActiveSteamId`. The active-save context (`IReadOnlyActiveSaveContext`:
`ActiveSteamId` / `ActiveSaveId` / `ActiveOwnerId` / `HasActiveContext`) is set by
`LocalSaveBackend` after a successful Create/Load, read by `LocalAuthBackend` and
`HomesteadSceneEntryGuard`, cleared on user switch / logout. Full rationale: header +
member comments in `Backend/Local/LocalBackend.cs`.

## 4. Cheat-defense — implementation

**Policy** — threat model, the casual-cheat ceiling, the per-layer commitments, and
the binding rules — lives in `STEAM_BUILD_MODE.md` § Cheat-Defense Policy. This
section is **how the layers are built** (Steam build only).

**Layer 1 — save file.** Per-user **encrypted** SQLite
(SQLCipher / `SQLite3MultipleCiphers`, PBKDF2 key from SteamID + app salt) + the 3-lane
open flow (physical integrity → migrate → schema sanity; **refuse-never-wipe**, §7) +
rolling `.bak`/restore. Casual-cheat deterrence only. Code: `LocalBackend.cs`,
`SaveKeyDerivation.cs`, `Backend/Local/Migrations/`. (`.bak` write-rule for new
mutations: §6 step 5.) **Encryption is a PLAYER-BUILD guarantee only**: the Unity
Editor and CLI/batchmode tests open a plaintext `.editor.db` (DB-viewer + fast tests;
see §3 Connection & active-save lifecycle and `LocalBackend.encrypt`). This is not a
weakening of the shipped build — Layer 1 is fully active in every player build.

**Localbackend expiry time = wall-clock, by design.** Localbackend Mail (and the dev Cheat)
stamp expiry from wall-clock, not `IGameClock` — a system-clock rollback defeating
mail expiry is an accepted casual-cheat hole, not a defect. Rationale: comment on
`LocalMailBackend.NowSec`.

**The invariant that keeps it effective** (convention, not compiler-enforced): **all
persisted gameplay state lives in the encrypted DB and is reached only through
`LocalBackend`'s keyed/verified connection.** Voided by: state persisted outside the
DB (PlayerPrefs / plaintext file / second un-encrypted SQLite); any open bypassing
`EnsureOpenAsync`; a weakened `SaveKeyDerivation` (constant key / changed `AppSalt`); or
hardcoding the plaintext `.editor.db` suffix anywhere outside `PathForSteam` (the suffix
MUST stay `encrypt`-derived so a shipped build can only ever produce the encrypted `.db`).
(The editor's intentional plaintext `.editor.db` mode is NOT a void of this invariant:
it never ships — every player build encrypts via `LocalBackend.encrypt`, §3.)

**Client unchanged.** Stores stay pure caches; gameplay calls `IXxxBackend`.
Localbackend state reaches a Store only via L2C events a `LocalXBackend` publishes —
**never add Steam-specific methods, validation, or `Secure*` to a Store**.

**Layer 3 — logic/economy (the localbackend authority).** Each `LocalXBackend` does what
lobbyd does server-side: (1) **validate** the request against its **own in-memory
`Secure*` model** (never the Store) — the cheat-relevant invariants (resource
sufficiency, caps, non-negative); (2) on success **mutate the model and persist** the
change in a transaction; (3) **publish** the resulting L2C event(s) on
`NetworkEventBus`. A failed check rejects exactly as lobbyd would (same error path),
without persisting. Validation scope = the cheat-relevant invariants, not a full
go-rule port. This is the **primary runtime defense**.

Where the domain has a world (§2 world-tier table), the cheat-relevant
validation/economy lives in `LocalXWorld`, not inlined on the backend: the backend calls
the world's validate/value methods **inside the lock, pre-tx**, and the model-mutating
grant/consume methods **after the commit**. The mutate-after-commit step and every
`eventBus.Publish` stay on the `LocalXBackend` — the world only builds/validates and flips
the in-memory model, it never publishes.

**Storage capacity gate (Goods grants).** Every Goods-granting backend calls
`LocalStorageGuard` pre-tx against the in-memory `Secure*` models (semantics +
boundary rules: comments in `LocalStorageGuard.cs`) — the localbackend analog of the go
server's central `witem.ValidateOptionalDiff` hook. Coverage is per-backend by
necessity, so **any NEW Goods-granting backend must add the guard call**. Current
sites: mail receive, mail receiveAll (per-mail, go parity), cheat item, track reward.
New-game seeding bypasses the gate by construction (SeedDefaults writes rows directly).

**Layer 2 — RAM (the in-memory authoritative model; required, backend-only).**
Because Layer 3 validates against the backend's in-memory model (§3) and that model
lives in the player's RAM, the model **is** the value a memory scanner would target —
so its cheat-sensitive numeric fields **must** be wrapped in
`SecureInt`/`SecureLong`/`SecureFloat` (`Core/Base/SecureNumeric.cs` — XOR/offset
obfuscation; plain zero-overhead wrapper in non-Steam builds). The backend validates
against these `Secure*` values, so editing the plaintext in RAM does not pass
validation. `Secure*` is **never used on a Store** — the Store stays a pure display
cache with no defense (the hard rule). Wrap only the cheat-relevant numeric fields
(amounts, positions, states, levels); plain display fields need no wrapper. A
load-only domain still holds its `Secure*` model for `genv`-parity and
forward-consistency, so later mutations and cross-domain checks validate against the
same protected state.

## 5. Localbackend identity, status & scene/session behavior

- **Login**: Steam mode has no go server account. `LocalAuthBackend` synthesizes the
  `Login` locally (two DISTINCT AccountId/UserId values, nickname from the save,
  `local:` session id) and publishes it on `NetworkEventBus` so `AccountStore` etc.
  populate exactly as on the Dev path. It does **not** populate `NetworkSession` —
  `NetworkSession.IsValid` stays false, so **any future session-required check must
  guard on `BuildMode.Steam`**. Synthesis details: comments in
  `Backend/Local/LocalAuthBackend.cs`.
- **Post-login status**: `LocalPostLoginGameStateLoader` is a **thin orchestrator**
  running each status domain's `ILocalStatusLoader.LoadAndPublishAsync()` in `Order`
  (mirroring `RemotePostLoginGameStateLoader`'s 5 lobbyd fetches); per-domain load
  logic lives in each `LocalXBackend`, never in the orchestrator (§6). There is **no
  typed-empty fallback** — a status domain with no loader would publish nothing and
  its Store would keep stale/zero state, so every status domain MUST ship one.
- **Scene guard**: `HomesteadSceneEntryGuard` returns to LoginScene when gameplay is
  entered in localbackend mode without a loaded save (header comment in
  `Game/HomesteadSceneEntryGuard.cs`). No-op in Dev/Release.
- **Session recovery**: `SessionRecoveryManager.RunRecoveryAsync` early-returns in
  Steam mode (no go server session to recover). In every non-dev player build
  (Steam release AND mobile release) its `IAuthCredentialStore` ctor dep is a
  `NoOpAuthCredentialStore` (Null Object) — `MemoryAuthCredentialStore` is dev-only.
  `FS1_STEAM_RELEASE` is added to the Standalone defines by the build pipeline
  (`FS1.Editor.Build.PlayerBuilder`, in-memory) for release Windows builds; it is
  never stored in ProjectSettings (the editor would lose the dev resolvers).

## 6. Recipe — adding a new localbackend domain (reference)

The permanent pattern for porting a go server domain to localbackend mode. For domain `X`:

1. **Table**: add the domain table(s) via a new migration in the `SaveMigrations`
   registry (`Backend/Local/Migrations/`, ascending Id order) — there is no
   `EnsureSchemaAsync`; the migration chain is the sole schema source. Mirror the L2C
   DTO fields; key by `user_id`; FK → `users` CASCADE. No per-row version column.
   **Every `*_unix_sec` timestamp column/field (and proto `_unix_sec` field) is UNIX SECONDS,
   never microseconds — `_unix_sec` is unix epoch seconds, matching the go server and the proto
   "unix epoch seconds". When stamping or reading a localbackend `_unix_sec` column, write/read the
   seconds value verbatim — NEVER multiply or divide by 1e6.** (`SQLITE_SCHEMA.md`
   § Conventions states the same for the shipped columns.)
2. **Read** (two classes per domain — see `LocalItemBackend` + `LocalItemDatabase`):
   a DB-query class `LocalXDatabase` (+ `ILocalXDatabase` for test-mockability) owns the
   `SELECT` + row→DTO mapping (settable POCO row — sqlite-net cannot map init-only
   records); an API class `LocalXBackend : ILocalStatusLoader` (load-only) or
   `: IXBackend, ILocalStatusLoader` (mutation) loads the rows into its **in-memory
   `Secure*` model** (§3 / §4 Layer 2), assembles the L2C status DTO from that model,
   and `Publish`es it. Register both in the composition-root
   `#if FS1_INCLUDE_LOCALBACKEND` block (`LocalXBackend` `.As<ILocalStatusLoader>()`) —
   the orchestrator auto-runs it in `Order`.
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
4. **`LocalXxxBackend` = the localbackend authority (like lobbyd)**: validate the
   request **against its in-memory `Secure*` model** (never the Store) — the
   cheat-relevant invariants; on success mutate the model and persist in a transaction;
   then **publish the resulting L2C event(s)** so the existing Store ingests them; a
   failed check rejects like lobbyd, without persisting — **mirror the go reject codes, using
   a SPECIFIC reason code per distinct rejection** (e.g. not-found → `InvalidParam`,
   facility-not-placed → `FacilityNotPlaced`, uncollected-output blocking a recipe switch →
   `FacilityOutputUncollected`, storage-at-max-level → `StorageMaxLevel`). `InvalidState` is
   reserved for the localbackend-only guards with no go analogue — the freshness guard
   (stale/never-loaded model) and the tx-throw path — and for a genuinely invalid/unexpected
   state; it is NEVER used for a routine, recoverable validation rejection (those each map to a
   specific `handle:toast` reason code so the player is told why and the game is never closed).
   **Never add methods or `Secure*` to a Store.** Mutate the model + publish **after**
   the tx commits (so a tx throw leaves model == DB); the continuation resumes on the
   main thread via the captured SyncContext (the established `LocalItemBackend` pattern —
   no explicit `SwitchToMainThread`).
   - **Cross-domain item changes** (`Facility.Buy` spends materials; `Mail.Receive` /
     `Mail.ReceiveAll` grant attachment items; the Cheat backend grants items): there is
     **no `IItemBackend`** — items are mutated through the **shared `Secure*` items model**
     (`LocalItemModel`, a DI singleton the Item loader fills and every mutation backend
     injects; it is NOT `new`d privately). Validate sufficiency against it, then
     deduct/grant in the model + the `items` rows **in the same transaction** as the
     domain's own rows. Item amounts stack-merge by `item_no`; unique items are one row
     each (`ItemTypeEx.IsUniqueType`).
   - **GOTCHA — drive `ItemStore` yourself.** Online, `ItemStore` is updated by
     `NetworkClientBase.DispatchResponseEffects`, which reflectively reads the L2C
     response's `ItemDiff` property → publishes `ItemDiffEvent` (a **delta**, applied
     `existing.Amount + d.Amount`, matched by `Id`) and its `ItemStatus` property →
     `ItemStatusEvent` (post-state per-`Id` upsert). **That bridge runs only in the
     online `SendAsync` path** — a localbackend publishing its L2C event straight on
     `NetworkEventBus` bypasses it, so `ItemStore` would NOT update. The localbackend mutation
     backend must therefore **also publish the matching `ItemDiffEvent`/`ItemStatusEvent`
     itself** (spends → negative-amount deltas; grants → post-state upserts).
     `FacilityStore`/`MailStore` subscribe to their own L2C event directly, so only the
     item side needs this manual bridge.
5. **Extract a `LocalXWorld` (only where go has a `world/wX` package)**: DECISION RULE —
   create a `LocalXWorld` (namespace `FS1.Backend.Local.World`, `Backend/Local/World/`,
   `Lifetime.Singleton .AsSelf()`, injected into the relevant `LocalXBackend` ctor(s)) ONLY
   when the go server has a `world/wX` package holding domain logic; if go keeps the logic
   in route/genv, KEEP it on the `LocalXBackend` (no world — §2 world-tier table). Method
   names must match the go `wX` package 1:1 so the localbackend authority greps against the same
   vocabulary. The world owns validate / value / diff / model-mutate / refresh over the
   shared `Secure*` models; the backend keeps tx/lock/publish/freshness/`BackupVerifiedAsync`.
   Pre-tx validate/value methods are called inside the lock; model-mutating grant/consume
   methods are called after the commit (the backend publishes). A method that exposes an
   internal model type (`CargoSlot`, `FleetModelEntry`, `MailModelEntry`) is `internal`, not
   public. Update the §2 world-tier table when adding a world.
6. **Refresh the backup after the commit**: call `backend.BackupVerifiedAsync(steamId)`
   right after the transaction commits (as `LocalSaveBackend` does). Encryption +
   integrity are automatic, but the `.bak` is **write-driven** — **once per
   transaction, not per table** (a `Facility.Buy` call also covers the `items` rows it
   wrote). Skip it and the write is missing from the snapshot until the next open.
7. **`Secure*` on the in-memory model (required, backend-only)**: wrap the model's
   cheat-relevant numeric fields (amounts, positions, states, levels) in
   `SecureInt`/`SecureLong`/`SecureFloat` so Layer 3 validates against obfuscated RAM
   (§4 Layer 2). Plain display fields need no wrapper. **Never on a Store.**
8. **Migration**: when a domain table schema changes, add a new `ISaveMigration` to the
   `SaveMigrations` registry (ascending Id order) with the forward `Up` SQL — never edit a
   shipped migration's Id or Up. The runner applies it automatically and forward-only at
   open time; existing saves migrate in place (full workflow: `SQLITE_SCHEMA.md`
   § Changing the schema; runtime architecture: §7 below).

## 7. Schema migrations & the open-flow

The `migrations` table is the **sole schema + version source** (there is no
`EnsureSchemaAsync`). Migrations are **C#-embedded** `ISaveMigration` objects in a single
ascending-ordered registry (`SaveMigrations.All`); the runtime applies them **forward-only
and automatically at open**, mirroring the go server's `mig` / sql-migrate model but run
on the player's machine. The step-by-step for *adding* a migration lives in
`SQLITE_SCHEMA.md` § Changing the schema; this section is the runtime **architecture**.

**`EnsureOpenAsync` is a 3-lane flow** that keeps "old but valid" strictly apart from
"corrupt", so a version mismatch can never wipe a save:

| Lane | Check | On failure |
|---|---|---|
| 1 — physical | keyed open + `VerifyPhysicalIntegrityAsync` (`quick_check` + per-page HMAC) | **REAL corruption** → restore from `.bak` → re-verify physical → if `.bak` is also unreadable, recreate fresh (**the only wipe path**) |
| 2 — migrate | `SaveMigrationRunner` applies pending migrations in ONE transaction | **TooNew** (an applied id this client does not ship) → refuse, touch nothing. **Migration threw** → tx rolled back, restore the pre-migration `.premig`, refuse |
| 3 — schema sanity | `VerifyCurrentSchemaSanityAsync` — current-schema invariants only | restore pre-migration state, refuse — **never recreate** |

**Refuse, never wipe.** Recreate (the destructive last resort) is reachable from **Lane 1
only**, and only when both the main file and its `.bak` are physically unreadable. TooNew,
a thrown migration, and a post-migration sanity failure all **restore + refuse + preserve**.
The two refuse verdicts surface as `LoadSaveError.SaveFromNewerVersion` /
`MigrationProducedInvalidSchema` and `ISaveBackend.IsOpenedDbUnreadableForVersion`.
The OPEN flow stays refuse-never-wipe (it leaves the file + `.bak` intact), but the
LOGIN flow then DISCARDS the refused save: `LoginView.Steam.cs` reads
`IsOpenedDbUnreadableForVersion` / `IsVersionUnreadable(error)` and calls
`ISaveBackend.DeleteDatabaseFilesAsync(steamId)` to delete the whole per-user DB file set
silently (no player-facing popup) and hides Continue, so the build starts clean and New
Game works on the recreated empty DB. The whole-DB delete is caller-driven
(`LocalBackend.DeleteDatabaseAsync`) — the open flow never wipes a version-refused save on
its own; only this explicit login-flow call does.

**TooNew detection needs no version integer**: if the DB's `migrations` table holds an id
absent from this client's embedded registry, the save was written by a newer build → refuse.
(go/mig parity; Steam Cloud cross-version safe.)

**Backups.** The rolling `.bak` is the last-known-good snapshot (refreshed after a verified
open / committed write — §6 step 5). A migration additionally takes a **`.premig`** snapshot
to a distinct path just before the chain runs, so a failure restores the exact
pre-migration bytes **without clobbering** the `.bak`; `.premig` is deleted only after a
successful migration + `.bak` refresh. Both copies reuse `BackupVerifiedAsync`'s
`wal_checkpoint(TRUNCATE)` + sharing-violation fallback.

**Destructive schema changes** (drop / rename / retype a column, change PK/FK/constraints)
use the SQLite 12-step table rebuild; additive changes use `ALTER TABLE … ADD COLUMN` or a
new table / index. Full procedure: `SQLITE_SCHEMA.md` § Changing the schema.

## Testing

Tests are **custom static `[MenuItem]` runners** under `Editor/Diagnostics/` (NOT
NUnit / Unity Test Framework), invoked via `unity-cli menu "FS1/Test/Run Xxx Tests"`
(prefer `menu` over `exec` — see `UNITY_CLI.md`) and reporting `✓/✗` + a
`=== N passed, M failed ===` summary to the console. Existing runners:
`RunSaveMigrationTests`, `RunLocalSaveBackendTests`, `RunSaveEncryptionTests`,
`RunLocalAuthBackendTests`, `RunLocalItemLoadTests` / `RunLocalCrewLoadTests` /
`RunLocalFleetLoadTests` / `RunLocalMailLoadTests` / `RunLocalFacilityTests`
(per-domain load + seed), `RunLocalStorageTests`, `RunBootDiSmoke`. Mirror these for
new domains. unity-cli quirks → `UNITY_CLI.md`.

**Shared async-pool drain (mandatory in runners).** `SQLiteAsyncConnection` uses one
GLOBAL static connection pool; a bare `ResetPool()` or `File.Delete` mid-write is a
native use-after-free that **crashes the whole editor process** (a test-harness-only
hazard — the runtime open is serialized and never resets mid-session). Route every
pool reset / DB file delete through `LocalBackendTestSupport`
(`DrainAndResetPoolAsync()` / `CleanupTestDbFilesAsync(testSteamId)`) — hazard details
in that file's comments. Run runners one at a time (never chain all in one `exec`),
run the play-mode `RunBootDiSmoke` last and alone (a domain reload mid-drain is the
same hazard), and read a play-mode runner's `PlayerPrefs` result AFTER exiting play
mode (the unity-cli connector drops on play-mode entry).

**Encryption coverage in tests (deliberate asymmetry).** The per-domain runners
(`RunLocalItemLoadTests` … `RunLocalStorageTests`, etc.) build the backend with the
parameterless ctor, so in the editor they run against a PLAINTEXT `.editor.db` (fast, no
PBKDF2) and do NOT touch the SQLCipher layer. The cipher open / `.bak`-restore / migration
paths are covered ONLY by `RunSaveEncryptionTests` and `RunSaveMigrationTests`, which force
encryption via `LocalBackend.CreateEncryptingWithKeyForTest` with a fixed 32-byte raw key
(real AES open, PBKDF2 skipped for speed). This is intentional — the cipher layer is
domain-agnostic, so re-running all per-domain suites under encryption would re-pay cost for
no new signal. A regression in the keyed open or `pragma key` fails those two suites.

## Known issues / caveats

- **Cold-open latency**: the first open of a populated encrypted DB can be slow
  and highly variable in-editor (off-thread PBKDF2 + `ISteamIdProvider` hitting a
  real Steam client + integrity + backup). Likely editor-confounded, not a
  shipped-build defect — but confirm acceptable first-login latency before a Steam
  release (and consider showing the popup immediately + loading async).
- `PRAGMA cipher_integrity_check` is not consumable in this `com.gilzoide.sqlite-net`
  build → `quick_check` is used; per-page HMAC still fails the keyed open on tampered
  pages, so tamper is still caught.

## 8. Key files

Per-file responsibilities live as **header comments in each file** — read those first.
Paths relative to `FS1/Assets/Scripts/`:

- `Backend/Local/LocalBackend.cs` — encrypted connection; 3-lane open; save context
- `Backend/Local/Migrations/` — migration registry, runner, chain
- `Backend/Local/SaveKeyDerivation.cs` — PBKDF2 key derivation
- `Backend/Local/LocalSaveBackend.cs` — save-slot CRUD business
- `Backend/Local/LocalSaveDatabase.cs` — save SQL; seed composite tx
- `Backend/Local/LocalAuthBackend.cs` — localbackend Login synthesis
- `Backend/Local/LocalPostLoginGameStateLoader.cs` — status-loader orchestrator
- `Backend/Local/ILocalStatusLoader.cs` — per-domain status-load port
- `Backend/Local/LocalItemBackend.cs` / `LocalItemDatabase.cs` / `LocalItemModel.cs` — item load; shared items model
- `Backend/Local/LocalFacilityBackend.cs` / `LocalFacilityDatabase.cs` / `LocalFacilityModel.cs` — facility authority
- `Backend/Local/LocalFleetBackend.cs` / `LocalFleetDatabase.cs` / `LocalFleetModel.cs` — fleet + ships authority
- `Backend/Local/LocalCrewBackend.cs` / `LocalCrewDatabase.cs` / `LocalCrewModel.cs` — crew load; assignment state
- `Backend/Local/LocalAssignmentRebuilder.cs` — derived assignment-view rebuild
- `Backend/Local/LocalMailBackend.cs` / `LocalMailDatabase.cs` / `LocalMailModel.cs` — mail authority
- `Backend/Local/LocalTrackBackend.cs` / `LocalTrackDatabase.cs` / `LocalTrackModel.cs` — quest/track route + store + model
- `Backend/Local/World/LocalItemWorld.cs` — localbackend `witem` mirror; item-economy validate/diff/grant logic
- `Backend/Local/World/LocalTrackWorld.cs` — localbackend `wtrack` mirror; completion judgment / value compute / accumulate / reward advance / refresh
- `Backend/Local/World/LocalMailWorld.cs` — localbackend `wmail` mirror; attachment fold / expiry / read-receive-delete state flips
- `Backend/Local/World/LocalFacilityWorld.cs` — localbackend `wfacility` mirror (thin); InitialOpt + derive-assigned-crew delegate
- `Backend/Local/World/LocalFleetWorld.cs` — localbackend `wfleet` mirror (thin); FirstFleet + dock gate + ship-roster derive
- `Backend/Local/LocalCheatBackend.cs` — dev-only localbackend cheats
- `Backend/Local/LocalPrologueBackend.cs` — prologue-seen ACK
- `Backend/Local/LocalStorageGuard.cs` — storage-capacity gate math
- `Backend/Dev/*ResolverForDev.cs` — BuildMode-keyed Remote/Local resolvers
- `Backend/` — ports + DTOs; `Backend/Remote/` — go server adapters
- `Core/Base/SecureNumeric.cs` — Layer-2 RAM-obfuscation primitive
- `Core/Ocean/` — shared deterministic ocean math (`OCEAN_SYSTEM.md`)
- `Models/Application/` — `BuildModeState`; `IReadOnlyActiveSaveContext`
- `Game/HomesteadSceneEntryGuard.cs` — localbackend scene-entry guard
- `ProjectLifetimeScope.cs` — build-gated composition root
- `Steam/` — Steamworks SDK glue (`STEAMWORKS.md`)
- `Editor/Diagnostics/RunLocal*Tests.cs`, `RunBootDiSmoke.cs`, `LocalBackendTestSupport.cs` — test runners; pool-drain helpers

## SERVER-PARITY anchor contract

A `LocalXxx` file and its go twin must change together. Each side carries a co-located header
anchor naming the other — `// SERVER-PARITY: <repo-rel-path>#<symbol> — change both sides` — and a
deliberate difference is marked `// SERVER-PARITY (INTENTIONAL DIVERGENCE): <reason>`. The CI
link-checker `go/cmd/serverparity` (run `cd go && go run fs1/cmd/serverparity`) greps both trees and
fails on a dangling anchor (a renamed / moved / deleted twin). Pairing is FILE-LEVEL — a green run
proves the two files are linked, NOT that the prose on each side is still accurate.

Scope is the domain ROUTES (`Local*Backend`↔`route/*`), WORLDS (`Local*World`↔`world/w*`), and the
cross-domain helpers (`LocalAssignmentRebuilder`, `LocalStorageGuard`, `TrackAccumulator`,
`CargoCostBlend`). The **DB/Model tier is INTENTIONALLY un-anchored** (`Local*Database`↔`wdb/*`,
`Local*Model`↔`genv/*`): those genv/wdb symbols are unverified, the tier is structurally divergent by
design (`Secure*` + encrypted SQLite vs plain genv/MySQL), and a DB/Model change almost always rides
an already-anchored route/world change. The compensating control for a DB/Model-only change is the
`SQLITE_SCHEMA.md` migration workflow's grep-the-changed-column gate, not this checker. The full twin
map + difference catalog live under `.omc/state/parity-p4-*.md`.
