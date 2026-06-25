---
paths:
  - "FS1/Assets/Scripts/**/*Steam*.cs"
  - "FS1/steam_appid.txt"
---

# Steamworks & Third-Party Attribution

Steam **platform** reference: the third-party libraries and their licenses, the
Steam App ID configuration, the Steamworks SDK runtime, and the list of features
excluded from the Steam build.

For the **LocalBackend architecture** — build modes, backend abstraction,
persistence model, and the cheat-defense design — see `LOCALBACKEND.md`.

## Third-Party Attributions

### Steamworks.NET

- **License:** MIT.
- **Role:** Managed C# wrapper around the Steamworks SDK. Used for Steam login
  and Steam platform integration in the client.
- **Redistribution caveat:** Steamworks.NET itself is MIT-licensed and freely
  redistributable, but it wraps the **Steamworks SDK, which is proprietary to
  Valve and is NOT redistributable**. The Valve SDK is obtained through the
  Steamworks Partner program under Valve's own license terms; it is not covered
  by the MIT license and must not be redistributed.

### com.gilzoide.sqlite-net / sqlite-net

- **License:** MIT.
- **Role:** Lightweight SQLite ORM for C#. Backs the on-device persistence layer
  used by the LocalBackend (local save / profile storage).
- `com.gilzoide.sqlite-net` is the Unity Package Manager distribution that bundles
  the `sqlite-net` library together with the native database binaries for use inside
  Unity.
- **Bundled native engine:** **SQLite3 Multiple Ciphers** (utelle) — SQLite plus
  transparent page-level encryption (SQLCipher-compatible scheme); MIT. This native
  library is what provides the Steam save-file encryption.

## Steam App ID

- **Editor / local testing:** Spacewar **appid 480** — Valve's public test App ID.
  Used in the Unity Editor and for local development so Steamworks initializes
  without a real product entry.
- **Release builds:** the real App ID issued from the Steam Partner portal.
  Release builds must be configured with the product's actual App ID, never
  appid 480.
- **`steam_appid.txt`** (repo root) holds the dev appid (480) so `SteamAPI.Init()`
  succeeds in the Unity Editor / standalone dev builds without launching through
  Steam. Release builds use the real App ID, not this file.

## In-Game Credits / Attribution Panel

An in-game credits / attribution panel (**Settings -> Credits**) is a deferred
follow-up and is not yet implemented. Until it ships, the third-party attributions
above are the authoritative attribution record.

## LocalBackend Architecture → `LOCALBACKEND.md`

The build-mode model (`Dev` / `Release` / `Steam`), the backend abstraction
(`IAuthBackend` / `ISaveBackend` / `IPostLoginGameStateLoader` with `Remote*` vs
`Local*` impls + the build-gated composition-root branch), the localbackend
persistence model, the localbackend identity (`LocalAuthBackend`), and the save-file /
RAM cheat-defense design all live in **`LOCALBACKEND.md`**. The scripting defines
`FS1_INCLUDE_LOCALBACKEND` and `FS1_STEAM_RELEASE` are documented there too.

## Steam Runtime (SDK)

`SteamRuntime.Init()` (in `FS1.Steam`, wrapping `SteamAPI.Init()`) runs once at
startup in `BootstrapController` (gated to desktop builds that include
LocalBackend); failure is non-fatal. `SteamAPI.RunCallbacks()` is pumped every
frame by `SteamCallbacksDriver` (`DontDestroyOnLoad`) — both live in `FS1.Steam`,
the only module that touches the Steamworks SDK directly. The local
SteamID comes from `ISteamIdProvider.GetSteamIdAsync` — the real Steam id when
available, otherwise a mock id derived from the device, so Steam login flows run
in the editor / CI without a running Steam client.

## Steam Build Mode — Excluded Features

The list of features excluded from the Steam build — and the "ask before
implementing for Steam" rule — lives in **`.claude/rules/STEAM_BUILD_MODE.md`**
(a cross-cutting policy attached to all feature code). It is intentionally not
duplicated here.
