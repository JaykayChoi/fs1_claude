---
paths:
  - "go/**/*.go"
---

# Go Server Framework

Project structure, legacy reference, and CMS type conventions for the Go server.

## Folder Structure

| Folder | Description |
|---|---|
| `lobbyd/` | Main game server |
| `pushd/` | Chat / push notification server |
| `gatewayd/` | Endpoint discovery server |
| `realmd/` | Realm maintenance daemon (eviction, scheduled cleanup) |
| `cms/` | CMS (design data) runtime |
| `cmstool/` | CMS Excel→CSV tool |
| `codegen/` | Code auto-generation |
| `common/` | Common library |
| `proto/` | Protocol definitions (codegen output) |
| `serr/` | Error codes (codegen output) |
| `mig/` | SQL migration CLI |
| `runner/` | Ops desktop tool (process / AWS / git) |
| `botm/kaiju/` | Test-bot client library (used by lobbyd tests + integration tests) |
| `integration/` | Multi-process E2E test harness |
| `cmd/portdist/` | Port-distance tool |
| `cmd/serverparity/` | CI link-checker for the `// SERVER-PARITY:` comment-anchor contract between go server files and their localbackend twins |

`realmd`'s scheduler model: `realmd/schedule/scheduler.go` (`FScheduler` — cron v3 cadence, panic
recovery, overlap guard, per-fire Redis lease so only one instance runs each fire), `stagger.go`
(`StaggeredRun` — timezone/load stagger primitive), `price_percent_rng.go` (`IRng`/`fRng` —
deterministic seeded RNG for 시세 mean reversion). Read each file's header comment before adding a
new scheduled job.

## Folder Status

Carried over from the previous project (japchae) with module rename `japchae` → `fs1`. The tree holds only active code — commented-out legacy blocks and dead packages were removed. Unimplemented japchae subsystems (guild, checkin, shop, summon, adventure, ranking, GM tools, …) exist only in `reference/old_japchae_go/`; restore by copying from there (see Legacy Code Restoration Guidelines). Deliberate stubs in active code carry a one-line `// FS1: <기능> 미구현` marker.

## Import Layering (lobbyd) — Cycle Prevention

`go/lobbyd/` enforces a single-direction dependency hierarchy. Higher layers may import lower layers; the reverse is forbidden.

```
L6  route (API)       route, route/{auth,item,facility,fleet,crew,cheat,mail,
                                    track,user,rtutil,port,town,trade}
L5  social            social, social/{server,friend}
L4  world (domain)    world, world/{witem,wfacility,wfleet,wcrew,wmail,wtrack}
L3  session/subsys    session, subsys, subsys/{admob,apple,galaxystore,google,
                                              notifier,onestore,selfjwt}
L2  data access       wdb, aid
L1  global state      genv
L0  foundation        gconf, plog
```

route (L6) sits above social (L5): route handlers import `social/server` —
`route/track` uses `server.GetAge` for the status server-age field; `route/auth` /
`route/cheat` likewise. The established one-way convention; social never
imports route.

### External shared modules (any lobbyd layer may import freely)

| Tier | Packages | Notes |
|---|---|---|
| protocols | `fs1/proto/{c2l,l2c,co,l2p,p2l}` | codegen, packet structs |
| CMS data | `fs1/cms` | codegen, design data / enums / types |
| error codes | `fs1/serr` | codegen, error enum |
| utilities | `fs1/common/*`, `fs1/codegen/schema/util` | pure libraries, no domain |

Reverse direction (`common` / `proto` / `cms` / `serr` → `lobbyd`) is forbidden and structurally impossible: these are codegen output or domain-free libraries that never import lobbyd.

### Test-only

`fs1/botm/kaiju` is imported only by `lobbyd/*_test.go` and `integration/`. kaiju itself depends downward into `lobbyd/genv` (L1) — never into upper layers.

### Rules

1. **Within lobbyd**: imports go from higher layer to lower layer only. Same-layer imports are allowed (e.g. `route/auth → route/rtutil`).
2. **lobbyd → external shared**: free.
3. **External shared → lobbyd**: forbidden.
4. **Adding a new package**: place it in the lowest layer that satisfies its dependencies. If it would need to import a higher layer, the design is wrong — refactor instead.

### Quick check before adding an import

> "Is the package I'm importing in a lower (or same) layer than the one I'm in?" If no → restructure.

## CMS `_no` vs DB `_id` — Key Distinction

| Suffix | Meaning | Source | Example |
|---|---|---|---|
| `_no` | CMS type number (what kind of thing) | `cmstype_gen.go` (server) / `CmsType.cs` (client) | `FacilityNo`, `CrewNo`, `ItemNo` |
| `_id` | DB unique instance ID (which specific row) | `id.yml` → codegen | `FacilityId`, `ItemId` |

- `id.yml` is **only** for DB instance IDs — never add `_no` types there
- Some entities have both (e.g. facility: `facility_no` = kind, `facility_id` = instance)
- Some entities have only `_no` and no `_id` — e.g. **crew**: `crew_no` only, no per-row unique ID

## Legacy Reference

`reference/old_japchae_go/` (git-ignored) — previous project (japchae) Go source. Identical structure to `go/` with old module name `japchae`. The single source for restoring japchae subsystems that were removed from `go/`.

Key reference files:
- `reference/old_japchae_go/cms/support_item.go` — `IsUniqueType`, `IsVaultType`, `IsSimpleUniqueItemOpt`, `GetTimeContractDurationSec`, `GetItemMaxAmount`, `CanIncItemAmount`, `CanDecItemAmount`, equip slot helpers
- `reference/old_japchae_go/cms/support.go` — general CMS helpers
- `reference/old_japchae_go/cms/support_adv.go`, `support_hunt.go`, `support_track.go` — domain helpers

When copying: change module import `japchae/` → `fs1/`, remove `.go` extension from imports if present.

## player → user Rename

The previous project (japchae) used "player" naming. FS1 renamed all occurrences to "user" for consistency with the DB schema (`user_id`, `FUserId`).

| Category | Old (japchae) | New (FS1) |
|---|---|---|
| Package | `route/player/` | `route/user/` |
| API routes | `/player/registerNickname` | `/user/registerNickname` |
| Config keys | `player.bindAddr`, `player.sessionTimeoutSec` | `user.bindAddr`, `user.sessionTimeoutSec` |
| Service name | `PlayerSvcName = "Player"` | `UserSvcName = "User"` |
| Config vars | `PlayerBindAddr`, `PlayerIntentionalDelay` | `UserBindAddr`, `UserIntentionalDelay` |
| Types | `FPlayerSvcConfig`, `FPlayerRank`, `FPlayerStageRank` | `FUserSvcConfig`, `FUserRank`, `FUserStageRank` |
| Lookup | `FPlayer`, `GetBasicPlayer`, `GetPlayer` | `FUser`, `GetBasicUser`, `GetUser` |
| Ranking | `FBasePlayerRank`, `newPlayer()` | `FBaseUserRank`, `newUser()` |
| Prometheus | `ObservePlayerRequest`, `"player store cache"` | `ObserveUserRequest`, `"user store cache"` |
| Config struct | `AllocPlayersPerServer` | `AllocUsersPerServer` |
| WDB file | `wdb/player.go` | `wdb/user.go` |

NOT changed: `cms.AccountTypePlayer` (auto-generated, change via CMS schema), S3 bucket name `fs1-dev-player-settings` (AWS infra), gameplay comments like "killed by the player".

## FStore.Hero + FStore.UserProfile → FStore.User Merge

The previous project stored game character data in `FStore.Hero` (`genv.FHero`) and account data in `FStore.UserProfile` (`genv.FUserProfile`) as separate fields. FS1 merged both into a single `FStore.User` (`genv.FUser`).

| Category | Old (japchae) | New (FS1) |
|---|---|---|
| Type | `genv.FHero` | `genv.FUser` |
| Store field | `FStore.Hero *FHero` | `FStore.User *FUser` |
| Store field | `FStore.UserProfile *FUserProfile` | Merged into `FStore.User` |
| Constructor | `NewHero()` | `NewUser()` |
| WDB function | `GetHero()` | `GetUser()` (in wdb context) |
| Stat flags | `HeroStatFlagBase`, `HeroStatFlagAll` | `UserStatFlagBase`, `UserStatFlagAll` |
| gconf | `HeroStatMinUpdateInterval`, `HeroStatDebug` | `UserStatMinUpdateInterval`, `UserStatDebug` |
| gconf | `HeroInitialItems`, `loadHeroInitialItems` | `UserInitialItems`, `loadUserInitialItems` |
| Test helpers | `DisableHeroInitialItems`, `RestoreHeroInitialItems` | `DisableUserInitialItems`, `RestoreUserInitialItems` |
| Error var | `GErrNoHero` | `GErrNoUser` |
| Session | `store.UserProfile.Name` | `store.User.Name` |
| Session | `store.UserProfile.NameChangeCount` | `store.User.NameChangeCount` |

`FUserProfile` still exists as a lightweight DTO for `wdb.GetProfile()`, but is NOT a field on FStore.

## Legacy Code Restoration Guidelines

When restoring a japchae subsystem, copy its source from `reference/old_japchae_go/` (same folder layout as `go/`), then adapt:

1. Module imports `japchae/` → `fs1/`
2. Naming renames per the player → user and Hero → User tables above
3. Re-add the packet/enum/id entries the subsystem needs to `codegen/protopro/desc/*.yml` / `codegen/schema/*.yml` (they were pruned along with the code) and re-run codegen
4. Apply the dependency-handling rules below for parts whose CMS/proto types are still missing

### Core Principle

**Restore call sites as-is; handle missing dependencies at the implementation (callee) side.** Keep the function signature and structure from the reference source; stub out only the parts whose dependencies are unimplemented. Avoid no-op structs or nil-check wrappers at call sites when a cleaner alternative exists.

### Handling Missing Dependencies

1. **Struct fields**: Include only fields that exist
2. **Function body**: Drop the lines that reference missing symbols; leave a single one-line `// FS1: <기능> 미구현` note where the resulting stub would otherwise be confusing — do not keep the dropped code as comments (it lives in `reference/old_japchae_go/`)
3. **Return value**: Use `return nil` or zero-value returns to satisfy the interface
4. **Factory functions**: Initialize only the fields that exist

Example:
```go
func (this *FMyListener) OnAction(action IAction) error {
    // FS1: SomeFieldRow 기반 플래그 갱신 미구현.
    return nil
}
```

### Test Code Same Principle

Test code calling legacy functions also follows the same rule: **do not change the call site; restore the callee and comment internals there.**

Bad (changing the call site):
```go
// lobbyd_test.go
k.ItemStatus()  // changed from ReqStatus() to ItemStatus()
```

Good (call site preserved, callee handles internally):
```go
// lobbyd_test.go — call site unchanged
k.ReqStatus()

// kaiju.go — restore callee, stub unimplementable parts
func (this *FKaiju) ReqStatus() {
    this.ItemStatus()
    if this.GetLastErr() != nil {
        return
    }
    // FS1: HeroStatus 미구현.
}
```

### Prefer To Avoid

- Creating no-op wrapper types (e.g., `fNoOpXxx struct{}`) — prefer the real implementation with unimplementable internals stubbed
- Adding nil-check guards at call sites for callbacks that should always be registered
- Rewriting function signatures to differ from the reference source without good reason

### Standard Library Preference

Use Go standard library functions when available (e.g., `slices.ContainsFunc`) rather than writing custom helpers. Matches old_go patterns and reduces unnecessary code.
