---
name: Unity 클라이언트
description: FS1/ Unity 클라이언트 아키텍처 정보 — MVVM, VContainer, UI Toolkit
type: project
---

# Unity 클라이언트 (FS1/)

## 기본 정보

- **엔진:** Unity 6 (C#)
- **아키텍처:** MVVM (Model - View - ViewModel)
- **DI:** VContainer
- **UI:** UI Toolkit (Screen UI) + UGUI (월드 스페이스 UI)
- **비동기:** UniTask
- **코딩 컨벤션:** `FS1/CSHARP_CONVENTION.md`
- **아키텍처 문서:** `FS1/CLIENT_ARCHITECTURE.md`

**Why:** 아키텍처 리뷰를 거쳐 MVVM + VContainer + UI Toolkit 조합으로 확정 (2026-03-27)
**How to apply:** 클라이언트 작업 시 CLIENT_ARCHITECTURE.md를 참조하여 MVVM 패턴과 구현 파이프라인을 따를 것
