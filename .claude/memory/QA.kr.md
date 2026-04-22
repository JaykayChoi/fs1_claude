# QA 체크리스트

아직 수행되지 않은 테스트 케이스 목록. 통과하면 항목 삭제, 기능 추가 시 항목 추가.

---

## ManufactoryPopup

**실행 시점:** `PopupViewBase`, `PopupManager`, `HudManager`, `FacilityClickHandler`, `ManufactoryPopupView`, `MainView` 중 하나라도 변경 후.

**사전 조건:** 서버 실행 중, 로그인 완료, MainScene 로드됨, FacilityStore에 `State >= Producing`인 Manufactory 시설물 1개 이상 존재.

| ID | 설명 | 기대값 |
|----|------|--------|
| TC-01 | Manufactory 시설물 클릭 (State ≥ Producing) | 팝업 표시; 타이틀 = 시설물 이름; 레시피 1개 이상; 캐릭터 카드 3개 (Mari, Kai, Lena); 빨간 에러 없음 |
| TC-02 | × 닫기 버튼 클릭 | 팝업 닫힘; 빨간 에러 없음 |
| TC-03 | 패널 외부 어두운 백드롭 클릭 | 팝업 닫힘 |
| TC-04 | 패널 콘텐츠 영역 내부 클릭 | 팝업 유지 (StopPropagation 동작 확인) |
| TC-05 | 팝업 열린 상태에서 Escape | 팝업 닫힘; 빌드 카탈로그 토글 안됨 |
| TC-06 | Escape — 팝업 없음, 카탈로그 닫힘 | `ToggleMenu()` 실행 (기존 동작) |
| TC-07 | Escape — 팝업 없음, 카탈로그 열림 | 카탈로그 닫힘; 메뉴 토글 안됨 |
| TC-08 | Manufactory가 아닌 시설물 클릭 | 팝업 열리지 않음 |
| TC-09 | State < Producing인 Manufactory 클릭 | 팝업 열리지 않음 (스폰 시 FacilityClickHandler 미부착) |
| TC-10 | `PopupManager.ForceCloseAll()` unity-cli 호출 | `ok` 반환; Console 예외 없음 |

```bash
# TC-10 명령어
unity-cli exec "
var pm = UnityEngine.Object.FindAnyObjectByType<FS1.Core.Popup.PopupManager>();
pm.ForceCloseAll();
return \"ok\";
" --usings "FS1.Core.Popup"

# 각 케이스 후 에러 확인
unity-cli console --type error --lines 20
```
