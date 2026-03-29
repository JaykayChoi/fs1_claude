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

## Work Rules

- When working on client, follow MVVM patterns and implementation pipeline per `FS1/CLIENT_ARCHITECTURE.md`
- Architecture: MVVM + VContainer + UI Toolkit combination confirmed (2026-03-27)
