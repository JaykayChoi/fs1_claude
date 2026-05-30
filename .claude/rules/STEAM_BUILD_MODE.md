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

## TODO (TEMPORARY) — Offline domain build-out

> Working checklist for porting lobbyd's domains to Steam/offline mode.
> **Temporary** — delete this section (migrating any lasting notes to the
> `LOCALBACKEND.md` follow-ups) once the build-out is done. Architecture/rationale
> lives in `LOCALBACKEND.md` (§3 persistence, §4 cheat layers, §6 per-domain
> recipe); this section is the concrete plan + progress.

**Locked decisions** (see `LOCALBACKEND.md` §3/§4): persistence = **domain SQLite
tables (B)** keyed by `save_id`; mutation = **thin (#3a) + Store-side `Secure*` +
a single validated mutation chokepoint**; **Layer-3 economic validation =
opt-in** per cheat-sensitive mutation (not by default); **chat is excluded** (do
not implement offline).

### Build order (phased)

1. **Phase 1 — status loads (ALL domains FIRST).** — [ ] Implement the read path
   (table + load → publish) for **every** status domain — Item, Facility, Crew,
   Fleet, Mail (the **Load** column below). Do `items` first as the pattern-setter
   (detailed below — its iteration 1), then the other four via the recipe. Goal:
   every Store populates from the local DB on Steam login.
2. **Scope review with the user — [ ] (do AFTER all status loads are done).** Only
   once Phase 1 is complete, review the remaining not-yet-Steam APIs **together
   with the user (me)** — the per-domain mutations (Facility Buy/Keep/Move, Mail
   Read/Receive/…, Fleet Target/Path/Arrive) and the dev/cheat APIs — and decide
   **implement / stub-empty / skip** for each. Do NOT assume "implement all".
3. **Phase 2 — mutations + `Secure*` (only the APIs agreed in step 2).** — [ ]
   Implement the agreed mutations with `Secure*` + the Store mutation chokepoint
   (Layer 2), per the recipe (the **Mut+Secure*** column below; `items` iteration 2).

### Domain roadmap (lobbyd `ILobbyClient` surface → offline)

Order: **Item first** (load + the shared item-count chokepoint the other domains
use), then Facility, Mail, Fleet, Crew.

| Domain | Status load | Mutations (`Req*`) | Notes | Load | Mut+Secure* |
|---|---|---|---|:--:|:--:|
| **Item** | `ReqItemStatus` | *(none standalone)* | counts change via Facility.Buy / Mail.Receive → build a shared `ItemStore` Add/Spend chokepoint; `SecureInt` count | [ ] | [ ] |
| **Facility** | `ReqFacilityStatus` | `ReqFacilityBuy` (spends items), `ReqFacilityKeep`, `ReqFacilityMove` | Buy → `ItemStore.Spend` | [ ] | [ ] |
| **Mail** | `ReqMailStatus` | `ReqMailRead`, `ReqMailReceive`, `ReqMailReceiveAll`, `ReqMailDelete` | Receive(All) → grant items via `ItemStore.Add` | [ ] | [ ] |
| **Fleet** | `ReqFleetStatus` | `ReqFleetTarget`, `ReqFleetPath`, `ReqFleetArrive` | movement state | [ ] | [ ] |
| **Crew** | `ReqCrewStatus` | *(none)* | load-only | [ ] | n/a |

Excluded / not offline: **chat** (`ReqRegisterChat`). Dev-only (optional
editor-gated local equivalents): `ReqCheatItem`, `ReqCheatNewUniqueItem`,
`ReqCheatMail`, `ReqCheatPendingMail`. N/A offline: `ReqDevLogin` (done via
`LocalAuthBackend`), `ReqPing` (no session offline).

### Per-domain recipe (apply to each domain above)

Mirrors `LOCALBACKEND.md` §6. For domain `X`:
1. **Table(s)** in `LocalBackend.EnsureSchemaAsync` mirroring the `L2C.XStatus` / `X` DTO; `save_id TEXT` FK → `save_files` CASCADE; `save_version`; sensible PK/index.
2. **Row↔DTO**: settable POCO row (sqlite-net can't map init-only records) + `row → L2C.X` mapper.
3. **Load**: query rows for the active `save_id` → build `L2C.XStatus` → publish on `NetworkEventBus` (replace the empty stub in `LocalPostLoginGameStateLoader`; the Store fills exactly as in server mode).
4. **Mutations** (if `X` has `Req*` mutations): `IXBackend` (un-gated, `FS1.Network.Backends`) + `NetworkXBackend` (wraps `lobby.ReqX*`) + `LocalXBackend` (`#if FS1_INCLUDE_LOCALBACKEND`; SQLite write + Store update), registered in the `ProjectLifetimeScope` composition-root branch (mirror `IAuthBackend`). Consumers inject `IXBackend` only.
5. **`Secure*` + chokepoint**: wrap cheat-sensitive fields (counts/quantities/currency) in `Secure*`; route ALL writes through the Store's single validated mutation API (range/sanity). Cross-domain effects go through the owning Store's chokepoint (e.g. Facility.Buy → `ItemStore.Spend`).
6. **Persist**: write rows in `RunInTransactionAsync`; Layer-1 encryption + `.bak`/restore cover them.
7. **(opt) Layer 3**: economic validation in `LocalXBackend` / the Store method only where a value is worth protecting.
8. **Tests** (custom `[MenuItem]` runners): `RunLocalXTests` (table / load / mutation / persist / range-reject) + `RunBootDiSmoke` resolves `IXBackend`.

### First domain — `items` (DETAILED)

Sets the pattern **and** the shared item-count chokepoint the other domains
consume. `ReqItemStatus` is **load-only**, so there is **no `IItemBackend`
network pair** — item-quantity changes are driven by other domains calling
`ItemStore`'s mutation API.

**Re-read first**: `LOCALBACKEND.md` §3/§4/§6; `L2C.ItemStatus`/`Item` shape in
`L2C_gen.cs`; `ItemStore` (`Models/`) — slices + which field is the count;
`LocalPostLoginGameStateLoader.BuildEmptyItemStatus()` (the stub to replace);
`LocalBackend.EnsureSchemaAsync` + `LocalSaveBackend` (row-mapping/transaction
patterns); `LOBBYD_API.md` / `MYSQL_SCHEMA.md` for the server item table to mirror.

**Confirm with user early**: which `Item` field(s) are cheat-sensitive (→
`Secure*`); starter items on New Game (seed in `CreateNewSaveAsync`, or none);
`save_version` migration approach.

**Iteration 1 — load (read path)**
1. `items` table in `EnsureSchemaAsync`: `save_id TEXT` (FK → `save_files` CASCADE), `item_no INTEGER`, `count INTEGER NOT NULL`, other `Item` fields; PK `(save_id, item_no)`; `save_version INTEGER NOT NULL`; index on `save_id`. (Confirm columns vs `L2C.Item`.)
2. Settable POCO row + `row → L2C.Item` mapper.
3. Replace `BuildEmptyItemStatus()` with `SELECT … FROM items WHERE save_id = {LocalBackend.ActiveSaveId}` → `new ItemStatus { Items = rows.Select(map).ToList() }` → keep the existing `Publish<ItemStatus>`. Other four statuses stay empty for now.
4. Editor seeder (mirror `LocalBackendTestSeeder`) inserting N test item rows for the active save.
5. Verify: Steam login → `ItemStore` populated from `items` (not empty). `RunLocalItemLoadTests` (table / seed / load / store reflects) green; compile-clean.

**Iteration 2 — `Secure*` + `ItemStore` mutation chokepoint** *(Phase 2 — only after the step-2 scope review; iteration 1 above is Phase 1)*
6. `Secure*` value types (new): `SecureInt` (XOR/offset; correct `==`/`!=`/`GetHashCode`; implicit→plain, explicit←plain; `#if` → plain wrapper in non-Steam builds, zero overhead). `RunSecureTypesTests` (round-trip / equality / conversion).
7. `ItemStore` offline mutation chokepoint: the count becomes a `SecureInt` backing field; expose ONE validated API (`Add(itemNo, n)` / `Spend(itemNo, n)`) with range/sanity (`count >= 0`, `<= max`) and no public setter. This is what Facility.Buy / Mail.Receive call later.
8. Persist: each Add/Spend writes the `items` row(s) inside `RunInTransactionAsync`; Layer-1 covers it.
9. (opt) Layer 3: validate a sensitive gain before applying.
10. Verify: compile-clean; `RunLocalItemMutationTests` (Add/Spend persists + `ItemStore` reflects + survives reload; range-reject) + `RunSecureTypesTests` green; Play-Mode SMOKE — items persist across a reload; (manual) memory scan for the plaintext count fails. Mind the cold-open latency on Play-Mode item tests.

**Files**: `LocalBackend.cs` (table + query), `LocalPostLoginGameStateLoader.cs` (real load), `Secure*` types + `ItemStore` (count `SecureInt` + Add/Spend chokepoint), `Editor/Diagnostics/RunLocalItem*Tests.cs` + `RunSecureTypesTests.cs`.

**Definition of done (items)**: Steam login populates `ItemStore` from the
encrypted `items` table; items persist across a reload; the count is `Secure*` in
RAM and mutated only via the validated `ItemStore` chokepoint; new runners green;
compile-clean (baseline warnings only).

## See also

- `.claude/rules/LOCALBACKEND.md` — how Steam-mode (offline) features are actually built locally (backend architecture, persistence, cheat-defense).
- `.claude/rules/STEAMWORKS.md` — Steamworks SDK, App ID, third-party attribution.
