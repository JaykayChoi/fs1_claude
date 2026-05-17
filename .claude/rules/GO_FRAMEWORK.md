---
paths:
  - "go/**/*.go"
---

# Go Server Framework

Project structure, legacy reference, and CMS type conventions for the Go server. Coding patterns (locking order, error handling, DB write flow, etc.) live in `GO_RULE.md`.

## Folder Structure

| Folder | Description |
|---|---|
| `lobbyd/` | Main game server |
| `cms/` | CMS (design data) |
| `cmstool/` | CMS Excel→CSV tool |
| `codegen/` | Code auto-generation |
| `common/` | Common library |
| `proto/` | Protocol definitions |
| `runner/` | Server launcher |
| `botm/`, `botv/` | Bots |
| `excel/` | Excel processing |

## Folder Status

Most files were carried over from the previous project (japchae). Module name change `japchae` → `fs1` completed.

**Adapted (clean)**: `cms/`, `cmstool/`, `codegen/`, `proto/`, `runner/`

**lobbyd compilation: Success** — ~200 files with old project CMS/Proto references block-commented with `/* */`. Targets: `genv/`, `wdb/`, `route/`, `world/`, `social/`, `session/`, `wredis/`, `aid/`, `prom/`, `gm/`, `hack/`, etc. Searchable via `// FS1:` marker. Reference when implementing new features to restore/rewrite.

**Needs cleanup**: `botm/`, `botv/`, `common/`, `config/`, `gatewayd/`, `excel/`, `jcvm/`, `log/`, `metrics/`, `mig/`, `pushd/`, `rif/`, `serr/`

## Import Layering (lobbyd) — Cycle Prevention

`go/lobbyd/` enforces a single-direction dependency hierarchy. Higher layers may import lower layers; the reverse is forbidden.

```
L7  utilities         prom, hack, gm
L6  social            social, social/{server,ranking,guild,friend,lookup,ranking/provider}
L5  route (API)       route, route/{auth,item,facility,fleet,crew,cheat,checkin,mail,
                                    shop,social,track,user,rtutil}
L4  world (domain)    world, world/{witem,wfacility,wmail,wticket,wtrack,wunlock,
                                    wjob,wpvp,wdg,wmon}
L3  session/subsys    session, subsys, subsys/{admob,apple,galaxystore,gemini,google,
                                              notifier,onestore,selfjwt}
L2  data access       wdb, wredis, aid
L1  global state      genv
L0  foundation        gconf, plog
```

### External shared modules (any lobbyd layer may import freely)

| Tier | Packages | Notes |
|---|---|---|
| protocols | `fs1/proto/{c2l,l2c,co,g2l,l2g,l2p,p2l,gm}` | codegen, packet structs |
| CMS data | `fs1/cms` | codegen, design data / enums / types |
| error codes | `fs1/serr` | codegen, error enum |
| utilities | `fs1/common/*`, `fs1/codegen/schema/util` | pure libraries, no domain |

Reverse direction (`common` / `proto` / `cms` / `serr` → `lobbyd`) is forbidden and structurally impossible: these are codegen output or domain-free libraries that never import lobbyd.

### Test-only

`fs1/botm/kaiju` is imported only by `lobbyd/*_test.go`. kaiju itself depends downward into `lobbyd/genv` (L1) — never into upper layers.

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

`reference/old_japchae_go/` (git-ignored) — previous project (japchae) Go source. Identical structure to `go/` with old module name `japchae`. Reference when restoring commented-out code.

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

When restoring commented-out legacy code (`/* */`, `//`, or `// FS1:` markers), prefer the following approaches.

### Core Principle

**Restore call sites as-is; handle missing dependencies at the implementation (callee) side.** Uncomment function signature and structure, but comment out only the specific lines inside the function body that reference unimplemented dependencies. Avoid no-op structs or nil-check wrappers at call sites when a cleaner alternative exists.

### Diff Minimization

- When uncommenting from a `/* */` block, **remove only the `/*` and `*/` markers** rather than deleting the block and rewriting
- Keep code in its original position within the file
- For partially-implementable functions, comment out individual lines with `//` inside the function body
- When `/* */` contains multiple functions and only some can be restored, convert the block to individual `//` line comments for the unimplementable ones

### Handling Missing Dependencies

1. **Struct fields**: Include only fields that exist. Comment out missing fields with `// FS1:` explanation
2. **Function body**: Comment out lines that reference missing symbols. Add a single `// FS1:` comment at the top explaining what's missing
3. **Return value**: Use `return nil` or zero-value returns to satisfy the interface
4. **Factory functions**: Initialize only the fields that exist

Example:
```go
func (this *FMyListener) OnAction(action IAction) error {
    // FS1: CMS에 SomeFieldRow 미구현. 구현 시 아래 로직 복원.
    // if action.Row().SomeFieldRow != nil {
    //     this.flag |= FlagSomething
    // }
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

// kaiju.go — restore callee, comment unimplementable parts
func (this *FKaiju) ReqStatus() {
    this.ItemStatus()
    if this.GetLastErr() != nil {
        return
    }
    // FS1: 아래 Status 함수들 미구현. 구현 시 주석 해제.
    // this.HeroStatus()
}
```

### Prefer To Avoid

- Creating no-op wrapper types (e.g., `fNoOpXxx struct{}`) — prefer real implementation with internal logic commented out
- Adding nil-check guards at call sites for callbacks that should always be registered
- Deleting code from `/* */` blocks and rewriting elsewhere
- Rewriting function signatures to differ from old_go without good reason

### Standard Library Preference

Use Go standard library functions when available (e.g., `slices.ContainsFunc`) rather than writing custom helpers. Matches old_go patterns and reduces unnecessary code.

## Reference Documents

- `go/ADAPTED_FOLDERS.md` — Structure docs for 5 adapted folders (cms, cmstool, codegen, proto, runner)
- `go/mysql_schema.md` — Final MySQL schema. Reference for DB work
- `CODEGEN.md` (rules/) — Codegen pipeline details
- `GO_RULE.md` (rules/) — Go coding conventions, locking order, time handling, error patterns
