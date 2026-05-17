//go:build integration

package integration

import "testing"

// TestF1_BriefRedisOutageCacheAbsorbs / TestF2_LobbydSelfShutdownOnSustainedOutage /
// TestF3_PushdSelfShutdownOptOut — **deferred until wredis client adds
// per-call read/write timeouts**.
//
// 본 시리즈의 의도된 검증 (Redis 일시 차단 → last-known-good cache 흡수,
// 또는 sustained outage → lobbyd self-shutdown vs pushd opt-out) 은
// 운영적으로 가장 중요한 안전 메커니즘이지만 walking-skeleton 의 wredis client
// (`go/common/wredis/conn.go`) 가 per-command ReadTimeout/WriteTimeout 미설정.
// 결과:
//   - `docker pause redis` (process freeze) 시 ListLive/HGet 등 명령이 응답
//     없음 상태로 무한 block (TCP connection 은 살아있어 ECONNREFUSED 안 남)
//   - `cacheGetListLive` 의 fallback 로직은 Redis call 이 err 반환한 뒤에만
//     실행 — block 상태에선 fallback 자체에 도달 못함
//   - gatewayd 의 `/endpoint/status` 가 HTTP client timeout (5s) 까지 hang
//     → caller (봇) 입장에선 cache 가 동작 안 한 것과 동일
//
// 이걸 통합 테스트로 잡으려면:
//   (a) wredis FConfig 에 ReadTimeout/WriteTimeout 추가 (go-redis Options 에
//       이미 존재 — wredis FConfig→Options 변환에서 누락)
//   (b) ListLive / GetNodeInfo 내부 ctx 에 timeout 적용
//   (c) 또는 docker stop redis (process kill — TCP RST 즉시) 사용. 단 같은
//       dev Redis 가 다른 test process 와 공유라 격리 불가.
//
// 본 stub 은 placeholder. (a) + (b) 가 walking-skeleton 보강으로 land 하면
// 본 파일을 삭제하고 f1/f2/f3 별도 파일로 실 구현 추가.
//
// 관련: `.claude/memory/TODO.md` 의 "Server Scalability (Pre-Launch Required)"
// Redis HA & registry resilience 영역.

func TestF1_BriefRedisOutageCacheAbsorbs(t *testing.T) {
	t.Skip("F1 — last-known-good cache 흡수 검증: wredis client per-call read/write timeout 미구현으로 docker pause 시 ListLive 가 무한 block, cache fallback 도달 못함. wredis FConfig 에 ReadTimeout 추가 후 land.")
}

func TestF2_LobbydSelfShutdownOnSustainedOutage(t *testing.T) {
	t.Skip("F2 — lobbyd self-shutdown 검증: heartbeat write 가 timeout 없이 hang 하면 fail tracker 카운트 못 올림. wredis client WriteTimeout 추가 후 land.")
}

func TestF3_PushdSelfShutdownOptOut(t *testing.T) {
	t.Skip("F3 — pushd opt-out (HeartbeatFailThreshold=0 default) 검증: F2 와 동일 제약. wredis client timeout 후 land.")
}
