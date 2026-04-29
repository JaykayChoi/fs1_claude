# TODO

Completed items are deleted from this file, not checked off.

## Active Tasks

- **캐릭터 시작 위치를 PlayerStart 존 좌표로 설정**
- **feature map 영역 커버리지 보완**: 물/육지 경계 오브젝트 스폰 이슈
- **시설물 뒤 캐릭터 투명 처리**: Stardew Valley 방식. 참조: `reference/stardew_valley/translucent.png`
- **시설물 기획 데이터 CMS 분리**: 나무/돌/덤불 HP, 도구, 드롭을 CMS CSV로 분리


## Future Tasks

- **Ocean TOD (시간대) 변형 활성화**: `OceanTilemap.shader`의 `_TodOffset`과 `ShaderRenderer`에서 0으로 하드코딩 중. 타일셋에 TOD 행을 추가한 뒤 `getTilesetOffset(time)` 공식(참조 `reference/github_uncharted-waters-2/src/map.ts:67-101`)을 포팅해 연결
- **Ocean 블록 웨이포인트 국소 재계획**: `OceanPathfinder`는 `IsNavigable` (4-corner 2×2 clearance) + `reachableMask` (선박 도달 가능한 2×2 컴포넌트) 로 선박 footprint 를 반영해 경로 생성. 다만 `ShipController.blockedTimer` 가 물리 정지 시 다음 웨이포인트로 스킵하는 fallback 은 edge-case(강 하구 turning maneuver 등) 에서 부자연스러움. 국소 재계획(짧은 구간만 재탐색) 으로 교체하는 것이 이상적
- **Sprite Atlas 도입**: Draw Call 이슈 발생 시 적용
- **graphify 리마인더 훅**: 세션 내 `GRAPH_REPORT.md` 를 아직 읽지 않은 상태에서 brownfield 작업 신호(3+ 파일 편집 패턴, 미확인 서브시스템 Grep 연쇄 등)가 감지될 때 1회만 리마인더 주입. 세션당 1회 조건을 준수 (이미 읽었으면 재알림 금지). 결정 체크리스트는 `.claude/CLAUDE.md` "Knowledge Graphs" 섹션 참조
- **graphify currency 자동 체크**: 마지막 `graphify --update` 이후 해당 target 경로에 대한 커밋 수가 임계치(예: 20커밋)를 넘으면 `graphify --update` 제안. 구현: git log 파싱 + `graphify-out_*/manifest.json` 의 업데이트 타임스탬프 비교. SessionStart 훅 또는 `/graphify` 슬래시 명령 앞단
- **UI 팝업 애니메이션 생명주기**: `PopupViewBase`에 `OnOpening/OnOpened/OnClosing/OnClosed` 콜백 추가 + USS transition 종료 대기 (`TransitionEndEvent`). 팝업 열기/닫기 애니메이션 도입 시점에 구현
- **팝업 입력 차단**: 애니메이션 재생 중 backdrop/panel 클릭 무시. 위 애니메이션 생명주기 콜백과 함께 구현
- **Countable/Non-countable 팝업 구분**: 토스트 알림 구현 시 `PopupManager.IsCountablePopupOpened()` 추가. 토스트는 백버튼 대상 및 게임플레이 차단 제외
- **UI 상태 관찰 이벤트**: `HudManager.IsAtRoot` ReactiveProperty, `PopupManager.PopupCountChanged` 이벤트 — 게임 일시정지/BGM 덕킹 시스템 연동 시점에 추가

## Architecture / DI

상세 사유와 단계는 `~/.claude/plans/parsed-launching-shannon.md` 의 "보류 / 별도 plan — 상세 사유" 섹션 참조.

- **`IGameSceneService` 도입**: `MainView.OnOceanButtonClicked`/`OnIslandButtonClicked` 의 `SceneManager.LoadScene` 직접 호출을 ViewModel → Service 위임으로 교체. 트리거: 씬 전환 로딩 화면 / 페이드 트랜지션 / 세 번째 게임플레이 씬 도입 시
- **Build Catalog presentation 분리**: `MainView` 의 ~200줄 (`PopulateBuildCatalog`/`RebuildItems`/`BuildCatalogItem` + `Resources.Load<Texture2D>`) 을 `BuildCatalogPresentationBuilder` 또는 별도 ViewModel 로 추출. `BuildCatalogCategoryModel`/`BuildCatalogItemModel` 신설. 트리거: 카탈로그가 두 번째 소비자(툴팁/검색/필터/정렬)로 확장될 때
- **`TopBarView.ViewModel` public getter 제거**: `topBarView.ViewModel.Gold.Value = ...` 외부 set 경로 차단. 선행: 사용처 grep. 0건이면 1줄 제거, N건이면 `ICurrencyState`/`IReadOnlyCurrencyState` 신설 후 `TopBarViewModel` 이 구독
- **`LoginViewModel` ClientNetwork 정리 + LoginScene DI 정비**: `LoginLifetimeScope` 신규 + `LoginView` `[Inject]` 전환 + `LoginViewModel` 생성자 주입으로 `ClientNetwork.Instance` 제거 (CLIENT_RULE §3 Network access 규칙 준수). `IGameSceneService` 작업과 함께 처리 권장

## Network Security (프로덕션 전 필수)

- **HTTPS 전환**: 현재 `http://127.0.0.1:9001` (로컬 개발용). 프로덕션 배포 시 HTTPS 필수 — `X-Secret-Session` 헤더 스니핑 방지
- **Rate Limiting 도입**: 서버(`go/lobbyd`)에 rate limiting 구현 없음. `/login/*` 엔드포인트 브루트포스 공격 가능. gin middleware로 추가 필요 (예: `ulule/limiter`)
- **인증서 피닝 (Certificate Pinning)**: HTTPS만으로는 루팅 디바이스에서 프록시 감청 가능. IAP 있으므로 권장. Unity 클라이언트에서 `UnityWebRequest` 인증서 검증 커스텀 필요. AppSealing 루팅 탐지 스펙 확인 후 중복 여부 판단
- **AppSealing 도입**: 모바일 빌드(iOS/AOS) 프로덕션 시 앱 위변조 방지. `default.yml`의 `appSealing.enabled: true` + 서버 credential 설정 필요. Unity 클라이언트 측 대응 불필요 (서버-AppSealing 서버 간 검증)
- **selfjwt 검토**: 서버에 RSA RS256 JWT 지원 구현되어 있음 (`enabled: false`). 프로덕션 서버 간 인증 필요 시 활성화 검토

