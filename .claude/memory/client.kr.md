---
name: Unity 클라이언트 규칙
description: FS1/ Unity 클라이언트 아키텍처, 컨벤션, 작업 규칙
type: feedback
---

# Unity 클라이언트 규칙 (FS1/)

## 기본 정보

- **엔진:** Unity 6 (C#)
- **아키텍처:** MVVM (Model - View - ViewModel)
- **DI:** VContainer
- **UI:** UI Toolkit (Screen UI) + UGUI (월드 스페이스 UI)
- **비동기:** UniTask
- **코딩 컨벤션:** `FS1/CSHARP_CONVENTION.md`
- **아키텍처 문서:** `FS1/CLIENT_ARCHITECTURE.md`
- **UI 가이드:** `FS1/UI_GUIDE.md`

## 네트워크 프레임워크 (2026-03-30)

- 상세: [project_client_network.md](project_client_network.md)
- 파일: `FS1/Assets/Scripts/Network/Core/` (HttpTransport, NetworkSession, NetworkConfig) + `ClientNetwork.cs`
- 패턴: Newtonsoft.Json 기반 HTTP POST + JSON, C# Action 이벤트로 응답 처리
- 현재 lobbyd (localhost:9001)와 통신, 향후: etcd, pushd 추가 예정

## 타일 & 스프라이트 규칙

- 타일 크기: **64x64 px**, PPU=64 (1타일 = 1 Unity 유닛)
- 모든 시설물/오브젝트: **NxM 타일** 단위로 제작, 픽셀 가로 = 타일 수 x 64px
- 바닥 점유(충돌)와 스프라이트 크기 분리: 스프라이트는 높이만큼 바닥 점유 위로 확장
- 렌더링: **Y-sort** (캐릭터가 건물 윗부분 뒤를 지나감)
- 캐릭터: 캐릭터별 스프라이트 시트 1장, PPU=100 (Mari: 150x162 px)

## 작업 규칙

- 클라이언트 작업 시 `FS1/CLIENT_ARCHITECTURE.md`를 참조하여 MVVM 패턴과 구현 파이프라인을 따를 것
- **클라이언트 테스트 또는 테스트 흐름 수정 전: `.claude/EDITOR_TESTING.md`를 먼저 읽을 것**
- 아키텍처: MVVM + VContainer + UI Toolkit 조합으로 확정 (2026-03-27)
