---
name: Unity Client Rules
description: FS1/ Unity client architecture, conventions, and work rules
type: feedback
---

# Unity Client Rules (FS1/)

## Basic Info

- **Engine:** Unity 6 (C#)
- **Architecture:** MVVM (Model - View - ViewModel)
- **DI:** VContainer
- **UI:** UI Toolkit (Screen UI) + UGUI (World Space UI)
- **Async:** UniTask
- **Coding Convention:** `FS1/CSHARP_CONVENTION.md`
- **Architecture Doc:** `FS1/CLIENT_ARCHITECTURE.md`
- **UI Guide:** `FS1/UI_GUIDE.md`

## Network Framework (2026-03-30)

- Details: [project_client_network.md](project_client_network.md)
- Files: `FS1/Assets/Scripts/Network/Core/` (HttpTransport, NetworkSession, NetworkConfig) + `ClientNetwork.cs`
- Pattern: HTTP POST + JSON via Newtonsoft.Json, C# Action events for responses
- Currently communicates with lobbyd (localhost:9001), future: etcd, pushd

## Tile & Sprite Rules

- Tile size: **64x64 px**, PPU=64 (1 tile = 1 Unity unit)
- All facilities/objects: **NxM tile** units, pixel width = tile count x 64px
- Footprint (collision) and sprite size are separate: sprite extends above footprint for height
- Rendering: **Y-sort** (characters walk behind upper portion of buildings)
- Character: sprite sheet per character, PPU=100 (Mari: 150x162 px)

## References

- [EDITOR_TESTING.md](../EDITOR_TESTING.md) — Editor smoke test guide (Bootstrap → Login → MainScene → Movement)

## Work Rules

- **Before writing or modifying any C# file: read `FS1/CSHARP_CONVENTION.md` first. No exceptions.**
- **Before any client work: read `FS1/CLIENT_ARCHITECTURE.md` first.** Follow MVVM patterns and implementation pipeline described there.
- **Before client testing or editing test flows: read `.claude/EDITOR_TESTING.md` first.**
- **If client work changes architecture** (folder structure, DI registration, new patterns, navigation, etc.), **update `CLIENT_ARCHITECTURE.md` and its `.kr.md` translation** to match. The doc must always reflect the actual codebase.
- Architecture: MVVM + VContainer + UI Toolkit combination confirmed (2026-03-27)
