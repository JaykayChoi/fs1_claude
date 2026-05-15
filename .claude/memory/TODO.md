# TODO

Completed items are deleted from this file, not checked off.


## Future Tasks

- **Ocean TOD (시간대) 변형 활성화**: `OceanTilemap.shader`의 `_TodOffset`과 `ShaderRenderer`에서 0으로 하드코딩 중. 타일셋에 TOD 행을 추가한 뒤 `getTilesetOffset(time)` 공식(참조 `reference/github_uncharted-waters-2/src/map.ts:67-101`)을 포팅해 연결
- **Ocean 블록 웨이포인트 국소 재계획**: `OceanPathfinder`는 `IsNavigable` (4-corner 2×2 clearance) + `reachableMask` (선박 도달 가능한 2×2 컴포넌트) 로 선박 footprint 를 반영해 경로 생성. 다만 `ShipController.blockedTimer` 가 물리 정지 시 다음 웨이포인트로 스킵하는 fallback 은 edge-case(강 하구 turning maneuver 등) 에서 부자연스러움. 국소 재계획(짧은 구간만 재탐색) 으로 교체하는 것이 이상적
- **Sprite Atlas 도입**: Draw Call 이슈 발생 시 적용
- **UI 팝업 애니메이션 생명주기**: `PopupViewBase`에 `OnOpening/OnOpened/OnClosing/OnClosed` 콜백 추가 + USS transition 종료 대기 (`TransitionEndEvent`). 팝업 열기/닫기 애니메이션 도입 시점에 구현
- **팝업 입력 차단**: 애니메이션 재생 중 backdrop/panel 클릭 무시. 위 애니메이션 생명주기 콜백과 함께 구현
- **Countable/Non-countable 팝업 구분**: 토스트 알림 구현 시 `PopupManager.IsCountablePopupOpened()` 추가. 토스트는 백버튼 대상 및 게임플레이 차단 제외
- **UI 상태 관찰 이벤트**: `HudManager.IsAtRoot` ReactiveProperty, `PopupManager.PopupCountChanged` 이벤트 — 게임 일시정지/BGM 덕킹 시스템 연동 시점에 추가

## Font Policy

- **출시 전 Static SDF subset 전환 (Pre-release optimization)**

  Trigger: 마스터 빌드 직전. 개발/QA 단계는 Dynamic 유지.

  현재 상태: 모든 폰트 자산이 **Dynamic SDF** (`Content/Shared/Art/Fonts/TMP/NotoSansKR_TMP_Dynamic.asset`, `Content/Shared/Art/Fonts/UITK/NotoSansKR_UITK_Dynamic.asset`). 빌드에 `NotoSansKR-VF.ttf` 원본(~10.4MB)이 포함되고, 글자가 화면에 처음 등장할 때마다 atlas에 등록 + GPU 업로드 (1프레임 hitch 가능).

  Dynamic-only 유지 시 단점:

  1. **빌드 사이즈 증가**: 폰트 원본 ttf가 그대로 빌드에 포함. 모바일 APK/IPA에 부담. JP/SC/TC 폰트 추가 시 누적.
  2. **첫 등장 글자 hitch**: 신규 글자 N개가 한 프레임에 등장 시 SDF 계산 + atlas 업로드 비용. 전투 메시지 폭주 / 다수 마커 동시 표시 같은 케이스에서 체감.
  3. **메모리 예측 불가**: Dynamic atlas는 게임 진행 중 점점 커짐(multi-atlas 페이지 추가). 디바이스별 한계 도달 가능성.
  4. **재현성/QA 어려움**: "어떤 글자를 어떤 순서로 봤는가"에 따라 atlas 구성이 달라져 비결정적 버그(특정 PC에서만 끊김 등) 가능.
  5. **빌드 시점 검증 불가**: 폰트가 지원 안 하는 한자/특수문자가 CMS에 들어와도 빌드 단계에서 못 잡고 런타임에야 발견.
  6. **라이선스 노출**: 빌드에 폰트 원본이 포함되어 사용자가 추출 가능. Noto OFL은 재배포 허용이라 문제 없지만, 향후 상용 폰트 도입 시 중요.

  Hybrid 전환 작업:

  **Step 0 — skip-worktree 해제 (필수 선행 작업):**

  현재 Dynamic SDF atlas의 런타임 자동 확장(Play 모드에서 글리프 누적)이 매번 .asset을 dirty로 만들기 때문에, 다음 14개 파일은 `git update-index --skip-worktree`로 로컬에서 추적이 잠겨 있음:

  - `FS1/Assets/Content/Shared/Art/Fonts/TMP/NotoSansKR_TMP_{Thin,Light,DemiLight,Regular,Medium,Bold,Black}.asset` (7개)
  - `FS1/Assets/Content/Shared/Art/Fonts/UITK/NotoSansKR_UITK_{Thin,Light,DemiLight,Regular,Medium,Bold,Black}.asset` (7개)
  - 부가: `FS1/Assets/Content/Ocean/Art/OceanTilemap.mat` (Play 중 셰이더 uniform 직렬화로 같은 이유로 잠금 처리됨)

  Static 전환 시 Step 2/3에서 이 자산들을 의도적으로 교체하므로 잠금을 먼저 풀어야 함:

  ```bash
  git update-index --no-skip-worktree \
    FS1/Assets/Content/Shared/Art/Fonts/TMP/NotoSansKR_TMP_*.asset \
    FS1/Assets/Content/Shared/Art/Fonts/UITK/NotoSansKR_UITK_*.asset
  ```

  현재 잠금 상태 확인: `git ls-files -v | grep '^S '` (대문자 `S`로 시작하는 항목이 skip-worktree).

  Static 전환 작업 종료 후, **Static asset만 사용하고 Dynamic을 fallback에서도 빼는 완전 Static화**가 가능해지면 `--skip-worktree` 자체가 불필요해짐. Dynamic fallback을 유지하는 하이브리드라면, 작업 종료 후 Dynamic asset에 한해 다시 잠가야 같은 런타임 dirty 문제가 재발하지 않음.

  **Step 1 — 사용 문자 집합 추출 (코드 작성 필요, Editor 도구):**
  ```
  Assets/Scripts/Editor/Fonts/FontCharacterSetBuilder.cs
    → Localization String Tables 전체 순회 (en, ko)
    → CMS 테이블 전체 순회: NameSource, Texts, 모든 text/text.array 필드
    → unique char set 수집 + 정렬
    → Assets/Localization/Generated/FontCharacterSets/characters_koen.txt 출력
  ```
  포함 대상: 영문 ASCII + 한글 음절 + 게임에 등장하는 모든 특수문자 (★, %, ·, …, 숫자/기호 일체).
  CMS는 사용자 직접 관리 영역이므로 메뉴 트리거 방식 (`Tools/Font/Rebuild Character Set`) 으로 만들어 운영자가 CMS 변경 후 재실행.

  **Step 2 — Static Font Asset 생성:**
  - Source: `Content/Shared/Art/Fonts/Source/Noto/NotoSansKR-Regular.otf` (Primary weight; Weight Pairs는 Regular의 fontWeightTable로 이미 연결되어 있어 별도 처리 불필요)
  - Unity Editor: `Window → TextMeshPro → Font Asset Creator`
    - Character Set: Characters from File → `characters_koen.txt`
    - Atlas Resolution: 2048×2048 (글자 수 보고 1024로 줄여도 됨)
    - Render Mode: SDFAA
    - Multi Atlas Texture: 체크
  - 저장: `Assets/Content/Shared/Art/Fonts/TMP/NotoSansKR_TMP_Static_KOEN.asset`
  - UI Toolkit용: 동일 source font로 `Content/Shared/Art/Fonts/UITK/NotoSansKR_UITK_Static_KOEN.asset` 생성 (TextCore FontAsset).

  **Step 3 — Wiring 교체:**
  - `TMP Settings.asset → Default Font Asset = NotoSansKR_TMP_Static_KOEN`
  - `TMP Settings → Fallback list = [NotoSansKR_TMP_Dynamic]` (Static에서 누락된 글자 안전망)
  - `Game_UITK_TextSettings → defaultFontAsset = NotoSansKR_UITK_Static_KOEN`
  - `Game_UITK_TextSettings → fallbackFontAssetList = [NotoSansKR_UITK_Dynamic]`
  - `PortMarker.prefab` Label TMP.font도 Static으로 교체

  **Step 4 — 빌드 검증:**
  - Build Report로 폰트 원본 ttf가 빌드에 포함되었는지 확인. Static-only로 가면 ttf 제외 가능.
  - Dynamic fallback을 유지하는 경우 ttf는 여전히 포함됨 (fallback에서 누락 글자 처리하려면 필요).
  - 완전 Static화하려면 fallback 폰트도 Static으로 전환 후 ttf 제외.

  **Step 5 — 운영 워크플로 정착:**
  - CMS 텍스트 추가/수정 후: `Tools/Font/Rebuild Character Set` → Font Asset Creator 재실행 → Static asset 재생성
  - 또는 빌드 파이프라인에 자동화: PreBuildProcessor에서 character set 추출 + atlas 재생성
  - QA에서 "tofu(빈 박스) 발견" 보고 시: Dynamic fallback이 동작했는지(폰트는 OK, atlas만 미포함) vs 폰트 자체 미지원(글리프 없음)인지 구분

  **체크리스트:**
  - [ ] FontCharacterSetBuilder.cs 작성
  - [ ] characters_koen.txt 생성 + 라인 카운트 확인 (예상: 한글 600~1500자 + ASCII)
  - [ ] NotoSansKR_TMP_Static_KOEN.asset 생성 (모든 문자 등록 성공 확인)
  - [ ] NotoSansKR_UITK_Static_KOEN.asset 생성
  - [ ] TMP Settings / PanelTextSettings 교체
  - [ ] PortMarker.prefab + 다른 모든 TMP prefab 점검
  - [ ] 빌드 사이즈 비교 (Dynamic-only vs Static + Dynamic fallback)
  - [ ] Play Mode에서 1시간 이상 플레이 후 tofu 발견 시 character set에 추가하고 재생성
  - [ ] JP/SC/TC 추가 시 동일 절차 (`characters_ja.txt`, `characters_zh_hans.txt`, ...)

  관련: `.claude/rules/LOCALIZATION.md` Font Policy 섹션, weight-split 폰트 교체 항목.

## Architecture / DI

- **`TopBarView.ViewModel` public getter 제거**: `topBarView.ViewModel.Gold.Value = ...` 외부 set 경로 차단. 선행: 사용처 grep. 0건이면 1줄 제거, N건이면 `ICurrencyState`/`IReadOnlyCurrencyState` 신설 후 `TopBarViewModel` 이 구독

## Network Security (프로덕션 전 필수)

- **Fleet 이동 서버 권위화**: `/fleet/target` 이 클라가 보낸 `PosX/PosY` 를 검증 없이 DB+메모리에 그대로 저장 → 변조 클라가 임의 좌표로 텔레포트 가능. `/fleet/arrive` 는 `FleetIdx` 만 받고 즉시 target 으로 snap → 먼 target 설정 직후 arrive 호출하면 영구 텔레포트. 서버가 `(stored Pos, Target, MoveStartTime, speed)` 로 expected position 직접 계산해야 함. 계획서: `.omc/plans/fleet-server-authority.md`
- **HTTPS 전환**: 현재 `http://127.0.0.1:9001` (로컬 개발용). 프로덕션 배포 시 HTTPS 필수 — `X-Secret-Session` 헤더 스니핑 방지
- **Rate Limiting 도입**: 서버(`go/lobbyd`)에 rate limiting 구현 없음. `/login/*` 엔드포인트 브루트포스 공격 가능. gin middleware로 추가 필요 (예: `ulule/limiter`)
- **인증서 피닝 (Certificate Pinning)**: HTTPS만으로는 루팅 디바이스에서 프록시 감청 가능. IAP 있으므로 권장. Unity 클라이언트에서 `UnityWebRequest` 인증서 검증 커스텀 필요. AppSealing 루팅 탐지 스펙 확인 후 중복 여부 판단
- **AppSealing 도입**: 모바일 빌드(iOS/AOS) 프로덕션 시 앱 위변조 방지. `default.yml`의 `appSealing.enabled: true` + 서버 credential 설정 필요. Unity 클라이언트 측 대응 불필요 (서버-AppSealing 서버 간 검증)
- **selfjwt 검토**: 서버에 RSA RS256 JWT 지원 구현되어 있음 (`enabled: false`). 프로덕션 서버 간 인증 필요 시 활성화 검토
