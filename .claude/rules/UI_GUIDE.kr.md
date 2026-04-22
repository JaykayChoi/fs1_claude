# FS1 클라이언트 UI 가이드 (한국어 참고용)

> 이 파일은 `UI_GUIDE.md` 의 추가된 섹션에 대한 한국어 참고 번역입니다.
> Claude 는 이 파일을 읽지 않습니다 (사용자 참고용).

## 9. 네비게이션 및 화면 전환 — 추가 섹션

### 팝업 패턴

모든 팝업은 `PopupViewBase` 를 상속하며 아래 UXML 구조를 따릅니다:

```xml
<!-- backdrop 은 항상 UXML 루트의 첫 자식 -->
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <!-- panel 은 항상 backdrop 의 첫 자식 -->
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

`PopupViewBase` 는 `root.ElementAt(0)` 과 `backdrop.ElementAt(0)` 으로 backdrop/panel 을 찾습니다. 베이스 클래스는 이름에 의존하지 않습니다.

**USS 요구사항**: `.popup__backdrop` 는 `position: absolute; left: 0; right: 0; top: 0; bottom: 0;` 로 화면 전체를 채워야 합니다.

### HUD 뷰 패턴

씬 내 전체 화면 뷰는 `HudViewBase` 를 상속합니다:
- 상태 보존을 위해 `OnEnterHud(object shortcut)` 과 `OnLeaveHud()` 구현
- 내부적으로 뒤로 가기 가능한 서브 상태가 있으면 `OnBackRequested()` 오버라이드
- 가시성은 `rootVisualElement.style.display` 로 관리 (SetActive 아님)
