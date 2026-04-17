# TODO

Completed items are deleted from this file, not checked off.

## Active Tasks

- **캐릭터 시작 위치를 PlayerStart 존 좌표로 설정**
- **feature map 영역 커버리지 보완**: 물/육지 경계 오브젝트 스폰 이슈
- **시설물 뒤 캐릭터 투명 처리**: Stardew Valley 방식. 참조: `reference/stardew_valley/translucent.png`
- **시설물 기획 데이터 CMS 분리**: 나무/돌/덤불 HP, 도구, 드롭을 CMS CSV로 분리


## Future Tasks

- **Sprite Atlas 도입**: Draw Call 이슈 발생 시 적용
- **MD ↔ .kr.md 번역 동기화 훅**: Claude가 `.md` 수정 시 `.kr.md` 업데이트를 누락하지 않도록 PostToolUse/Stop 훅 추가. 상세: [hook_md_translation_sync_plan.md](hook_md_translation_sync_plan.md)

## Network Security (프로덕션 전 필수)

- **HTTPS 전환**: 현재 `http://127.0.0.1:9001` (로컬 개발용). 프로덕션 배포 시 HTTPS 필수 — `X-Secret-Session` 헤더 스니핑 방지
- **Rate Limiting 도입**: 서버(`go/lobbyd`)에 rate limiting 구현 없음. `/login/*` 엔드포인트 브루트포스 공격 가능. gin middleware로 추가 필요 (예: `ulule/limiter`)
- **인증서 피닝 (Certificate Pinning)**: HTTPS만으로는 루팅 디바이스에서 프록시 감청 가능. IAP 있으므로 권장. Unity 클라이언트에서 `UnityWebRequest` 인증서 검증 커스텀 필요. AppSealing 루팅 탐지 스펙 확인 후 중복 여부 판단
- **AppSealing 도입**: 모바일 빌드(iOS/AOS) 프로덕션 시 앱 위변조 방지. `default.yml`의 `appSealing.enabled: true` + 서버 credential 설정 필요. Unity 클라이언트 측 대응 불필요 (서버-AppSealing 서버 간 검증)
- **selfjwt 검토**: 서버에 RSA RS256 JWT 지원 구현되어 있음 (`enabled: false`). 프로덕션 서버 간 인증 필요 시 활성화 검토

