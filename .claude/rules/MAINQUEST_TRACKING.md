---
paths:
  - "go/lobbyd/world/wtrack/**/*.go"
  - "go/lobbyd/route/track/**/*.go"
  - "go/cms/support_track.go"
  - "go/botm/kaiju/track.go"
  - "FS1/Assets/Scripts/Models/TrackStore.cs"
  - "FS1/Assets/Scripts/Models/ITrackStore.cs"
  - "FS1/Assets/Scripts/Models/Application/MainQuestAutoFinishService.cs"
  - "FS1/Assets/Scripts/Models/Application/EUiView.cs"
  - "FS1/Assets/Scripts/Models/Application/PopupVisibilityState.cs"
  - "FS1/Assets/Scripts/Models/Application/UiViewVisibilityState.cs"
  - "FS1/Assets/Scripts/Backend/**/*Track*.cs"
---

## Gotchas (can't be seen from any single file)
- **Three mirrors**, keep consistent: server `wtrack/main_quest.go` + `route/track/*.go`, online
  `Models/TrackStore.cs`, localbackend `Backend/Local/World/LocalTrackWorld.cs` (the localbackend `wtrack`
  mirror; method names map 1:1 against go `wtrack`). The localbackend completion judgment is SPLIT into
  the go pair `LocalTrackWorld.IsMainQuestCompleted` (outer dispatch) + `GetNonAccumulatingValue`
  (per-type value), so one name greps across all three mirrors. `LocalTrackBackend` is the route
  (tx/lock/publish/freshness); the domain logic lives in `LocalTrackWorld`.
- **`GetNonAccumulatingValue` is mirrored across THREE files** — server `wtrack/track.go`, online
  `TrackStore.cs`, localbackend `LocalTrackWorld.cs` — with the same name + switch shape; nothing links
  them, so change a type's value in ALL THREE. **Location divergence (intentional, temporary):** go moved
  it out of `main_quest.go` into `track.go` (the package-top file) because it is a shared track-domain
  primitive — today only `IsMainQuestCompleted` calls it, but 업적/other quest systems are intended future
  callers. The two C# mirrors still co-locate it with main-quest completion (each has no 2nd caller yet);
  each moves to a neutral spot when its own tree gains one. `serverparity` CI is file-pair level and does
  NOT flag this, so it is documented at the go `track.go` function header + the `LocalTrackWorld.cs` anchor.
- **Reclassifying a tracking type** (`support_track.go` `IsAccumulatingTrackingType`) hits every
  caller — audit all its call sites + `support_track_test.go` + `TrackStore.ComputeActiveProgress`.
- **UI-view open-state**: read the facade `UiViewVisibilityState` (→ `*HudState` /
  `PopupVisibilityState`), never `HudManager` / `PopupManager`.
- **Auto-finish completion judgment** lives in `TrackStore.IsActiveMainQuestAutoFinishCompletable`,
  not in `MainQuestAutoFinishService` (CLIENT_RULE §3).

## Pointers, per task
- complete vs reward + guards (`quest_auto_finish_only` / `quest_not_auto_finish`):
  `route/track/main_quest_complete.go`, `main_quest_reward.go` `validateMainQuestReward`.
- A tracking type's completion value: `GetNonAccumulatingValue` in `wtrack/track.go` (go — shared primitive) + `TrackStore.cs` + `LocalTrackWorld.cs` (C# mirrors still beside main-quest completion; see the location-divergence note in Gotchas).
- Add a tracked view: `EUiView.cs`; HUD → `UiViewVisibilityState` `hudSources`; popup → `PopupViewBase.ViewKey`.
- CMS auto-finish data rules: `cms/cms_test.go` `testMainQuest`.
- New track packet: `codegen/protopro/desc/{c2l,l2c}.yml` + codegen; `botm/kaiju/track.go` for tests.
- New `handle:toast` code: `error.yml` (end) + codegen + client `ServerError` table (LOCALIZATION.md §B2).

## Tests
`wtrack/main_quest_test.go`, `lobbyd/track_test.go` (kaiju, dev DB), `cms/cms_test.go`; Unity menu
`Run {TrackStore, MainQuest Sequencing, LocalTrack, Boot DI Smoke} Tests` (run caveats: `UNITY_CLI.md`).
