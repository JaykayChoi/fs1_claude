# Platform Build Guide (Windows / Android)

How the Unity client is built for Windows (Standalone) and Android from this repo, via the
`go/runner` GUI, plus the platform-specific gotchas and troubleshooting that bite if you
don't know them. Builds run in Unity batch mode and are orchestrated entirely from data
(runner YAML + one editor build script) — there is no CI yet.

## Pieces

| Piece | Path | Role |
|---|---|---|
| Build script | `FS1/Assets/Scripts/Editor/Build/PlayerBuilder.cs` | Batch-mode `-executeMethod` entry points; namespace `FS1.Editor.Build` |
| Runner buttons | `go/runner/cmd/04_package.yml` | One YAML entry per build = one button |
| Runner paths | `go/runner/config/default.yml` | `paths.buildpath = C:\work\fs1_claude\build` (local build dir), `paths.downloadsbasepath` (dated distribution archive root) (+ `unitypath`, `unityenginepath`) |
| Local output | `C:\work\fs1_claude\build\<platform>\` | Full player build, latest only (no date folder), git-ignored (`/build/` in root `.gitignore`) |
| Distribution archive | `downloadsbasepath\<platform>\<YYMMDD-NN>\` | Ship deliverable only — Windows `FS1-<ver>.zip` / Android `FS1.apk`; PlayerBuilder copies it via `-downloadsPath` |
| Per-run log | `go/runner/log/run/{PID}.log` | stdout/stderr of each runner command (Unity `-logFile -` streams here) |

## How to build (runner)

Runner buttons (each shells `Unity.exe -batchmode -nographics -quit -buildTarget <T> -logFile -
-executeMethod FS1.Editor.Build.PlayerBuilder.<Method> -buildOutputPath {buildpath}\<sub>
-downloadsPath {downloadsbasepath}\<sub>\<YYMMDD-NN>`):

| Button | Method | Local output | Copied to archive |
|---|---|---|---|
| 유니티 윈도우 빌드 | `BuildWindows` | `build\windows\FS1\FS1.exe` + `build\windows\FS1-<bundleVersion>.zip` | zip only |
| 유니티 윈도우 데브 빌드 | `BuildWindowsDev` | `build\windows-dev\FS1\FS1.exe` + `FS1-<bundleVersion>-dev.zip` | zip only |
| 유니티 안드로이드 빌드 | `BuildAndroid` | `build\android\FS1.apk` (+ symbol folders) | apk only |
| 유니티 안드로이드 데브 빌드 | `BuildAndroidDev` | `build\android-dev\FS1-dev.apk` (+ symbol folders) | apk only |
| 빌드 폴더 열기 | (explorer) | opens `downloadsbasepath` | — |

Bats `Release Builds` chains Android → Windows; `Dev Builds` chains Android-dev → Windows-dev.
All commands in one bat share a single `YYMMDD-NN` archive tag (computed once per run as the next
sequence across all platform subdirs of `downloadsbasepath`).

Builds land in the local `build\<platform>\` (latest only, no date folder). Only the ship
deliverable is then copied into the dated distribution archive
`downloadsbasepath\<platform>\<YYMMDD-NN>\`: the Windows `FS1-<ver>.zip` and the Android `FS1.apk`.
Unity's `*_BurstDebugInformation_DoNotShip` / `*_BackUpThisFolder_ButDontShipItWithYourGame` symbol
folders stay in the local build dir (kept for crash symbolication) and are never copied. The Windows
zip itself excludes those symbol folders and copies `steam_appid.txt` next to the exe; entry names
are rooted at `FS1/` so extraction yields a single folder.

## PlayerBuilder behavior (all builds)

`Run()` does, in order: guard batch mode + active target → `AddressablesAutoRegistrarBuildSync.ResyncAllRules()`
→ force `BuildAddressablesWithPlayerBuild = DoNotBuildWithPlayer` (in-memory) → `AddressableAssetSettings.BuildPlayerContent`
→ `BuildPipeline.BuildPlayer` → log a `[PlayerBuilder] result=...` summary → `EditorApplication.Exit(1)`
on any failure (so the runner marks the command failed). Output path comes from the
`-buildOutputPath` CLI arg (default `<repoRoot>/build/<sub>`).

Settings applied in-memory per build (never persisted — `-quit` ends the session; this is the
established pattern, see "Never persist build-only settings" below):
- **Windows**: windowed mode, resizable, default 1600×900.
- **Android**: `applicationIdentifier = com.jaykay.fs1` (dev placeholder; ProjectSettings has no
  Android id), debug signing (no keystore), APK not AAB, `targetArchitectures = ARM64`.
- **Release Windows** adds `FS1_STEAM_RELEASE` via `BuildPlayerOptions.extraScriptingDefines`
  (build-time only). **Dev** builds pass `BuildOptions.Development` (defines `DEVELOPMENT_BUILD`).

## Build modes — what differs

- **Release** (`BuildWindows`/`BuildAndroid`): no `DEVELOPMENT_BUILD`. The in-game debug console
  (backtick / 4-finger tap) and cheat commands are stripped (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`).
  Windows release additionally compiles with `FS1_STEAM_RELEASE` → fixed `Local*` backends, NoOp
  credential store, dev resolvers stripped.
- **Dev** (`*Dev`): `DEVELOPMENT_BUILD` defined → console + cheats included; profiler/script-debug
  possible. No `FS1_STEAM_RELEASE`.

## Scripting defines (persisted in `ProjectSettings.asset`)

- **Standalone**: `STEAMWORKS_NET;FS1_INCLUDE_LOCALBACKEND`
- **Android**: `FS1_INCLUDE_LOCALBACKEND`

Both platforms define `FS1_INCLUDE_LOCALBACKEND` so the offline/LocalBackend ("Steam") path
compiles on Android too (Android offline = device-local save, no real Steam). `STEAMWORKS_NET`
is Standalone-only. `FS1_STEAM_RELEASE` is **not** persisted — it is added per-build by the
release pipeline only.

## Steamworks is PC-only — platform gating

Steamworks.NET (`com.rlabrecque.steamworks.net`) has no Android/iOS types, so `FS1.Steam` gates
its SDK use behind `#if !UNITY_ANDROID && !UNITY_IOS`:
- `SteamRuntime.Init()` calls `SteamAPI.Init()` only off-mobile; on mobile sets `IsInitialized = false`.
- `SteamIdProvider` takes the real Steam-id path only off-mobile (gated on `SteamRuntime.IsInitialized`);
  everywhere else it returns a device-derived **mock id** (SHA-256 of `deviceUniqueIdentifier`).
- `SteamCallbacksDriver` whole file is `#if FS1_INCLUDE_LOCALBACKEND && !UNITY_ANDROID && !UNITY_IOS`,
  matching its DI registration.

The save DB filename is `Application.persistentDataPath/LocalBackend_{steamId}.db` — so the steamId
(real on PC-with-Steam, mock otherwise) selects which save file is used.

## Protocol version (client ↔ server)

Source of truth is the codegen descriptor YAML (`go/codegen/protopro/desc/c2l.yml`, `l2c.yml`,
`version:` field). Codegen emits it into the server (`ProtocolVersion`) and the client
(`C2lProtocol.Version` / `L2cProtocol.Version` constants). The client login packet sources its
version from those **generated constants** (`LobbyClient.CreateLoginClient`), never a hand-kept
config value, so a codegen bump can't silently drift. The server **skips** the protocol-version
check when `config.IsDevelopment()` (lobbyd dev env), so dev login is never blocked by a transient
client/server skew. Do not bump the descriptor `version:` during development.

## Critical operational rules (특이사항)

1. **Close the Unity editor before any runner build.** Batch mode cannot open a project the editor
   has open (project lock) — the build fails fast with "another Unity instance is running".
2. **Android builds switch the project to Android and do NOT switch back.** `-buildTarget Android`
   persists the active target. The Windows button (`-buildTarget StandaloneWindows64`) switches it
   back. After an Android build the editor opens on Android — see troubleshooting #1/#2.
3. **Switching the editor's active platform loses `#if`-gated SerializeField values.** A field inside
   `#if FS1_INCLUDE_LOCALBACKEND` (e.g. `ProjectLifetimeScope.saveListPopupPrefab`,
   `confirmDeleteSavePopupPrefab`) only exists when the define is on; switching to a platform that
   lacks it drops the serialized reference, leaving it null on return. Mitigated by keeping
   `FS1_INCLUDE_LOCALBACKEND` on **both** Standalone and Android (so these fields always exist).
4. **Never persist build-only settings to `ProjectSettings.asset`.** `PlayerSettings.SetScriptingDefineSymbols`
   persists; `BuildPlayerOptions.extraScriptingDefines` does not. `FS1_STEAM_RELEASE` must be the
   latter — persisting it makes the editor compile the Steam-release path (fixed `LocalAuthBackend`,
   no dev resolvers) and breaks dev login (see troubleshooting #3).
5. **`PlayerSettings` changes via unity-cli don't always flush to disk.** `AssetDatabase.SaveAssets()`
   did **not** persist `targetArchitectures`; `EditorApplication.ExecuteMenuItem("File/Save Project")`
   does. Also a concurrent batch build / second editor can write its stale in-memory value back over
   yours. Because of this, PlayerBuilder pins `targetArchitectures` **per build** rather than relying
   on the persisted value.
6. **Android is ARM64-only** (`AndroidTargetArchitectures` ARM64; IL2CPP). Unity 6 has **no general
   x86_64 Android target** — the `AndroidArchitecture.X86_64` enum is the deprecated "x86-64 (Magic
   Leap)" variant and **fails the build** (`UnityException: x86-64 (Magic Leap) support is now limited`).

## Prerequisites (manual, one-time)

- **Android Build Support** installed for Unity `6000.3.8f1` (OpenJDK + Android SDK & NDK). Without
  it, `-buildTarget Android` silently leaves the active target unchanged; PlayerBuilder's
  `IsActiveTarget(BuildTarget.Android)` guard then fails fast instead of emitting a wrong-platform build.
- Unity editor at `C:\Program Files\Unity\Hub\Editor\6000.3.8f1\Editor` (runner `unityenginepath`).

## Troubleshooting

**Symptom → cause → fix.** Most "it broke after building Android" issues trace back to the editor
being left on the Android target (operational rule #2).

1. **In editor: Apple/iOS login button missing, Steam "New Game" does nothing (no log).**
   The editor is on the **Android** build target. `#if UNITY_ANDROID` hides the Apple button, and
   `LoginView.Steam.cs` (the New Game handler) is `#if FS1_INCLUDE_LOCALBACKEND` — if Android lacked
   the define the whole Steam menu compiled out. Fix: switch the editor back to **Standalone (Windows)**
   (Build Settings → Windows → Switch Platform, or run the Windows build button). Android also carries
   `FS1_INCLUDE_LOCALBACKEND` now, so the Steam path compiles there too.

2. **In editor: `VContainerException: No such registration of type: FS1.Views.Login.SaveListView`
   when entering play.** A `#if FS1_INCLUDE_LOCALBACKEND` SerializeField on `ProjectLifetimeScope`
   in `BootstrapScene` (`saveListPopupPrefab` / `confirmDeleteSavePopupPrefab`) is null — its value was
   dropped by a platform switch (operational rule #3). Re-assign in the Inspector:
   `saveListPopupPrefab` ← `Assets/Prefabs/UI/SaveListView.prefab`,
   `confirmDeleteSavePopupPrefab` ← `Assets/Prefabs/UI/ConfirmDeleteSavePopupView.prefab`.

3. **Dev login throws `ArgumentException: LocalAuthBackend cannot handle request type DevAuthRequest`.**
   `FS1_STEAM_RELEASE` is active in the editor (Standalone), so `IAuthBackend` is fixed to
   `LocalAuthBackend` instead of `AuthBackendResolverForDev`. Cause: the define got persisted into
   `ProjectSettings.asset` (operational rule #4). Fix: remove it from the Standalone defines on the
   running editor (`PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Standalone,
   "STEAMWORKS_NET;FS1_INCLUDE_LOCALBACKEND")` — editing the .asset text alone won't update the live
   editor, and a save can re-write the stale in-memory value back).

4. **Windows release build: black screen after splash, boot exception
   `Failed to resolve ... IAuthCredentialStore`.** The build lacked `FS1_STEAM_RELEASE`, so neither
   the dev `MemoryAuthCredentialStore` (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`) nor the release
   `NoOpAuthCredentialStore` (`#if !UNITY_EDITOR && !DEVELOPMENT_BUILD`) bound correctly. Release
   Windows builds add `FS1_STEAM_RELEASE` via `extraScriptingDefines` — confirm that path runs.

5. **Build (Steam) New Game crashes / does nothing; log shows `InvalidOperationException: Steamworks
   is not initialized` from `SteamUser.GetSteamID()`.** `SteamAPI.IsSteamRunning()` is true (Steam
   client present) but `SteamAPI.Init()` failed for the app (no `steam_appid.txt`). `SteamIdProvider`
   gates the real path on `SteamRuntime.IsInitialized` and falls back to the mock id; the Windows
   pipeline copies `steam_appid.txt` (dev appid 480) next to the exe so Init succeeds.

6. **"Save files all disappeared."** Not deleted — the steamId changed, so the game reads a different
   `LocalBackend_{steamId}.db`. Real Steam id vs device-mock id (or company/product name change in
   `persistentDataPath`) selects a different file. The old `LocalBackend_*.db` is still on disk.

7. **APK closes instantly on BlueStacks (or any x86 emulator), no Unity splash.** ARM64-only native
   `libil2cpp.so` can't load on an x86 instance. There is no x86_64 build option in Unity 6 (rule #6).
   Options: (a) test on a **real ARM device** (arm64-v8a) — the default and recommended path; (b) a
   **BlueStacks 5 ARM-ABI instance** (Multi-instance Manager → ABI: ARM) with an APK that also includes
   `armeabi-v7a` (`AndroidArchitecture.ARMv7 | ARM64`) — ARMv7 is the only extra arch Unity 6 allows;
   reliability for IL2CPP is hit-or-miss. The default build is ARM64-only (smaller/faster).

8. **A runner build log looks full of stack traces but the APK/exe exists.** Unity logs a call stack
   for every `Debug.Log` in batch mode; those are not errors. The real verdict is the
   `[PlayerBuilder] result=Succeeded|Failed ...` line and whether the output file exists.

## Verifying a build without launching it

- Windows zip / player: check `build\windows\FS1\FS1.exe` exists; launch headless-ish with screen args.
- APK architecture: `unzip -l build\android\FS1.apk | grep "lib/"` — should show `lib/arm64-v8a/`
  (and `lib/armeabi-v7a/` only if ARMv7 was added for emulator testing).
- Real-device crash diagnosis: connect via USB and `adb logcat` (real devices have clean adb; BlueStacks
  needs its bundled adb + ADB enabled in settings).
