---
name: Go Legacy Reference
description: Differences between legacy code (japchae/old_go) and current FS1 project. Must read before working with old_go or restoring commented legacy code.
type: reference
---

# Go Legacy Reference

**MUST READ** before working with `reference/old_japchae_go/` or restoring commented-out legacy code in `go/`.

## player → user Rename

The previous project (japchae) used "player" as the web service and route naming convention. FS1 renamed all occurrences to "user" for consistency with existing DB schema (`user_id`, `FUserId`).

## Rename Map

| Category | Old (japchae/legacy) | New (FS1) |
|----------|---------------------|-----------|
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

## What Was NOT Changed

| Item | Reason |
|------|--------|
| `cms.AccountTypePlayer` | In `enum_gen.go` (auto-generated). Change via CMS schema if needed. |
| S3 bucket `fs1-dev-player-settings` | AWS infrastructure. Separate task. |
| Comments like "killed by the player" | Gameplay context, not service naming. |

## How to Apply When Restoring Legacy Code

When copying code from `reference/old_japchae_go/` or uncommenting `/* */` blocks in `go/`:

1. Replace import paths: `japchae/` → `fs1/`
2. Replace `player` identifiers per the rename map above
3. Replace config key strings: `"player.*"` → `"user.*"`
4. Replace API route paths: `"/player/"` → `"/user/"`
5. Replace type names: `FPlayer*` → `FUser*`

## FStore.Hero + FStore.UserProfile → FStore.User Merge

The previous project stored game character data in `FStore.Hero` (`genv.FHero`) and account data in `FStore.UserProfile` (`genv.FUserProfile`) as separate fields. FS1 merged both into a single `FStore.User` (`genv.FUser`).

### Rename Map

| Category | Old (japchae/legacy) | New (FS1) |
|----------|---------------------|-----------|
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

### Key Structural Change

`FUserProfile` (Name, NameChangeCount) was merged INTO `FUser`:
```go
// OLD:
store.Hero.RegServer     // game data
store.UserProfile.Name   // account data (separate struct)

// NEW:
store.User.RegServer     // game data
store.User.Name          // account data (merged into FUser)
```

`FUserProfile` still exists as a lightweight data-transfer struct for `wdb.GetProfile()`, but is NOT a field on FStore.

## Example

```go
// OLD (from old_go or commented code):
import "japchae/lobbyd/route/player"
player.Route(secure)
config.GetString("player.bindAddr")
hero := s.Store().Hero
nickname := s.Store().UserProfile.Name

// NEW (FS1):
import "fs1/lobbyd/route/user"
user.Route(secure)
config.GetString("user.bindAddr")
user := s.Store().User
nickname := s.Store().User.Name
```
