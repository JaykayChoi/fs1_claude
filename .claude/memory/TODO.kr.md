# TODO (한국어)

완료된 항목은 체크 표시 없이 파일에서 삭제됩니다.

## 진행 중 작업

- **캐릭터 시작 위치를 PlayerStart 존 좌표로 설정**: PlayerController가 feature map의 PlayerStart 존 좌표에서 스폰하도록 수정.
- **시설물 뒤 캐릭터 투명 처리**: 캐릭터가 큰 시설물(나무 등) 뒤로 가면 시설물을 반투명 처리. Stardew Valley 방식. 참조: `reference/stardew_valley/translucent.png`
- **시설물 기획 데이터 CMS 분리**: 나무/돌/덤불 등 제거 가능 오브젝트의 종류, HP, 도구, 드롭 정보를 CMS 기획 데이터(CSV)로 분리. 현재 IslandObjectSpawner에 하드코딩됨.

## 미래 작업

- **Sprite Atlas 도입**: 아이템 아이콘/UI 스프라이트가 30~50개 이상 늘어나거나 Draw Call 이슈 발생 시, Unity Sprite Atlas를 폴더 단위(`Art/UI/Icons/`, `Art/UI/Common/`)로 적용. 캐릭터는 시트 방식 유지.
- **MD ↔ .kr.md 번역 동기화 훅**: Claude가 `.md` 수정 시 `.kr.md` 업데이트를 누락하지 않도록 PostToolUse/Stop 훅 추가. 상세: [hook_md_translation_sync_plan.kr.md](hook_md_translation_sync_plan.kr.md)
