package wredis

import (
	"math/rand/v2"
)

// PickP2C 가 Power-of-Two-Choices 로 nodes 중 한 entry 를 선택.
//
// 정책: 무작위로 두 entry 를 sample, 그 중 ccu 가 더 작은 쪽 반환. 단일 entry 면
// 그것을 그대로 반환. 빈 슬라이스는 caller 가 사전 0-check 해야 한다 (현재 호출자
// gatewayd/resolveDynamicUrl, lobbyd/pickPushdForUser 모두 사전 처리).
//
// 왜 P2C 인가:
//   - random first-pick (= 항상 nodes[0]) 는 ListLive 의 자연 순서 의존 — 부하
//     편향 가능.
//   - 전체 sort by ccu 는 "측정 ↔ 할당 사이 race" 로 oscillation (hot 노드
//     fixed-flip-flop) + 모든 노드의 ccu 를 동시에 보는 비용 + 일관 결과로 인한
//     herd 위험.
//   - P2C: small randomness + ccu 비교 — Mitzenmacher 2001 결과로 N 노드의
//     최대 부하가 ln ln N / ln 2 + O(1) 로 bounded. multi-pushd / multi-lobbyd
//     수평 확장 시 부하 평탄화에 충분.
//
// intn 은 [0, n) 의 균일 정수 — 단위 테스트 결정성. nil 이면 운영 기본 (math/rand/v2).
// 같은 entry 가 두 번 sampled 되지 않도록 두 번째 인덱스는 첫 인덱스 보정.
func PickP2C(nodes []FNodeInfo, intn func(int) int) FNodeInfo {
	if len(nodes) <= 1 {
		return nodes[0]
	}
	if intn == nil {
		intn = rand.IntN
	}
	i := intn(len(nodes))
	// j 를 [0, n-1) 에서 뽑고, i 이상이면 +1 하여 [0, n) \ {i} 의 균일 분포.
	j := intn(len(nodes) - 1)
	if j >= i {
		j++
	}
	a, b := nodes[i], nodes[j]
	if a.Ccu <= b.Ccu {
		return a
	}
	return b
}
