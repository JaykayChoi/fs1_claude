# TODO

Completed items are deleted from this file, not checked off.

## Active Tasks

- **타일 전환 어색함 수정** *(partially done)*: TerrainTransitionProcessor added, but boundary blending needs tuning. 서로 다른 지형(초원↔흙↔밀림↔암석) 경계 전환 완성 필요. 참조: `reference/260405/`
- **캐릭터 시작 위치를 PlayerStart 존 좌표로 설정**: PlayerController가 feature map의 PlayerStart 존 좌표에서 스폰하도록 수정.
- **feature map 영역 커버리지 보완**: 물/육지 경계에서 오브젝트 스폰 이슈 발생. island-feature-map.json 영역 추가/조정 필요.
- **시설물 뒤 캐릭터 투명 처리**: 캐릭터가 큰 시설물(나무 등) 뒤로 가면 시설물을 반투명 처리. Stardew Valley 방식. 참조: `reference/stardew_valley/translucent.png`
- **시설물 기획 데이터 CMS 분리**: 나무/돌/덤불 등 제거 가능 오브젝트의 종류, HP, 도구, 드롭 정보를 CMS 기획 데이터(CSV)로 분리. 현재 IslandObjectSpawner에 하드코딩됨.

## Future Tasks

- **Sprite Atlas 도입**: 아이템 아이콘/UI 스프라이트가 30~50개 이상 늘어나거나 Draw Call 이슈 발생 시, Unity Sprite Atlas를 폴더 단위(`Art/UI/Icons/`, `Art/UI/Common/`)로 적용. 캐릭터는 시트 방식 유지.
