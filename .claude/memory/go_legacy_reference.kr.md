---
name: Go 레거시 참조 가이드
description: 레거시 코드(japchae/old_go)와 현재 FS1 프로젝트의 차이점. old_go나 레거시 주석 코드 작업 전 필독.
type: reference
---

# Go 레거시 참조 가이드

이전 프로젝트(japchae)에서 "player"로 사용하던 웹 서비스/라우트/설정 이름을 FS1에서 "user"로 변경했습니다. `old_go/` 참조나 레거시 주석 코드 복원 시 반드시 이 가이드를 따라야 합니다.

## 변경 맵

| 분류 | 기존 (japchae/레거시) | 현재 (FS1) |
|------|---------------------|-----------|
| 패키지 | `route/player/` | `route/user/` |
| API 경로 | `/player/registerNickname` | `/user/registerNickname` |
| 설정 키 | `player.bindAddr` 등 | `user.bindAddr` 등 |
| 서비스명 | `PlayerSvcName = "Player"` | `UserSvcName = "User"` |
| 설정 변수 | `PlayerBindAddr`, `PlayerIntentionalDelay` | `UserBindAddr`, `UserIntentionalDelay` |
| 타입 | `FPlayerSvcConfig`, `FPlayerRank` | `FUserSvcConfig`, `FUserRank` |
| Lookup | `FPlayer`, `GetBasicPlayer` | `FUser`, `GetBasicUser` |
| Prometheus | `ObservePlayerRequest` | `ObserveUserRequest` |
| WDB 파일 | `wdb/player.go` | `wdb/user.go` |

## 변경하지 않은 것

| 항목 | 이유 |
|------|------|
| `cms.AccountTypePlayer` | `enum_gen.go` 자동생성. CMS 스키마에서 변경 필요 |
| S3 버킷 `fs1-dev-player-settings` | AWS 인프라 변경 필요. 별도 작업 |
| "killed by the player" 등 주석 | 게임플레이 맥락이므로 유지 |

## FStore.Hero + FStore.UserProfile → FStore.User 통합

이전 프로젝트에서 게임 캐릭터 데이터를 `FStore.Hero`(`genv.FHero`)에, 계정 데이터를 `FStore.UserProfile`(`genv.FUserProfile`)에 별도로 저장했습니다. FS1에서는 `FStore.User`(`genv.FUser`) 하나로 통합했습니다.

| 분류 | 기존 (japchae/레거시) | 현재 (FS1) |
|------|---------------------|-----------|
| 타입 | `genv.FHero` | `genv.FUser` |
| Store 필드 | `FStore.Hero *FHero` | `FStore.User *FUser` |
| Store 필드 | `FStore.UserProfile *FUserProfile` | `FStore.User`에 통합 |
| 생성자 | `NewHero()` | `NewUser()` |
| Stat 플래그 | `HeroStatFlagBase` 등 | `UserStatFlagBase` 등 |
| gconf | `HeroStatMinUpdateInterval` | `UserStatMinUpdateInterval` |
| 세션 접근 | `store.UserProfile.Name` | `store.User.Name` |
| 에러 변수 | `GErrNoHero` | `GErrNoUser` |

### 핵심 구조 변경

`FUserProfile`(Name, NameChangeCount)이 `FUser`에 통합됨:
```go
// 기존: store.Hero.RegServer / store.UserProfile.Name
// 현재: store.User.RegServer / store.User.Name
```

## 레거시 코드 복원 시 적용 방법

1. import 경로: `japchae/` → `fs1/`
2. player 식별자 → 위 변경 맵 참조
3. 설정 키: `"player.*"` → `"user.*"`
4. API 경로: `"/player/"` → `"/user/"`
5. 타입명: `FPlayer*` → `FUser*`
6. `FHero` → `FUser`, `NewHero()` → `NewUser()`
7. `store.Hero` → `store.User`, `store.UserProfile.Name` → `store.User.Name`
8. `HeroStatFlag*` → `UserStatFlag*`
