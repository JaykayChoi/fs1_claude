package wredis

import (
	"testing"
)

// PickP2C 의 단위 테스트.
// intn 을 결정적으로 inject → 정책의 corner case 검증:
//   - 단일 entry 면 그대로 반환.
//   - 두 entry 면 ccu 비교로 lower 선택.
//   - 3+ entry 에서 두 인덱스가 distinct 한지 (i==j 회피).
//   - 동률일 때 첫 sampled (i 위치) 선택 — 안정 동작.

func mkNode(id int, ccu int32) FNodeInfo {
	return FNodeInfo{NodeId: id, Ccu: ccu}
}

func TestPickP2C_SingleNode_ReturnsThatNode(t *testing.T) {
	nodes := []FNodeInfo{mkNode(1, 100)}
	got := PickP2C(nodes, func(n int) int {
		t.Fatalf("intn must not be called for single-node list")
		return 0
	})
	if got.NodeId != 1 {
		t.Errorf("got NodeId=%d, want 1", got.NodeId)
	}
}

func TestPickP2C_TwoNodes_PicksLowerCcu(t *testing.T) {
	// i=0 (ccu=100), j 는 [0,1) 에서 0 → +1 = 1 (ccu=50). 50 이 작아 NodeId=2.
	nodes := []FNodeInfo{mkNode(1, 100), mkNode(2, 50)}
	calls := 0
	intn := func(n int) int {
		calls++
		return 0 // 결정적
	}
	got := PickP2C(nodes, intn)
	if got.NodeId != 2 {
		t.Errorf("got NodeId=%d, want 2 (ccu=50 wins)", got.NodeId)
	}
	if calls != 2 {
		t.Errorf("intn calls = %d, want 2 (one per index)", calls)
	}
}

func TestPickP2C_TwoNodes_PicksLowerCcu_ReverseSamples(t *testing.T) {
	// i=1 (ccu=50), j=0 (ccu=100). 50 이 작아 NodeId=2.
	nodes := []FNodeInfo{mkNode(1, 100), mkNode(2, 50)}
	intnSeq := []int{1, 0}
	idx := 0
	intn := func(n int) int {
		v := intnSeq[idx]
		idx++
		return v
	}
	got := PickP2C(nodes, intn)
	if got.NodeId != 2 {
		t.Errorf("got NodeId=%d, want 2 (ccu=50 wins regardless of sample order)", got.NodeId)
	}
}

func TestPickP2C_ThreeNodes_DistinctIndicesAndLowerWins(t *testing.T) {
	// i=1 (ccu=30), j sampled in [0,2). j=1 이면 +1 → 2. 즉 i=1, effective j=2.
	// nodes[1].Ccu=30 < nodes[2].Ccu=80 → NodeId=2.
	nodes := []FNodeInfo{mkNode(1, 100), mkNode(2, 30), mkNode(3, 80)}
	intnSeq := []int{1, 1}
	idx := 0
	intn := func(n int) int {
		v := intnSeq[idx]
		idx++
		return v
	}
	got := PickP2C(nodes, intn)
	if got.NodeId != 2 {
		t.Errorf("got NodeId=%d, want 2 (i=1 ccu=30 vs j=2 ccu=80)", got.NodeId)
	}
}

func TestPickP2C_ThreeNodes_JBelowI_NoShift(t *testing.T) {
	// i=2 (ccu=80), j=0 — j<i 라 보정 없음. 0 vs 2 → ccu 100 vs 80 → NodeId=3.
	nodes := []FNodeInfo{mkNode(1, 100), mkNode(2, 30), mkNode(3, 80)}
	intnSeq := []int{2, 0}
	idx := 0
	intn := func(n int) int {
		v := intnSeq[idx]
		idx++
		return v
	}
	got := PickP2C(nodes, intn)
	if got.NodeId != 3 {
		t.Errorf("got NodeId=%d, want 3 (i=2 ccu=80 vs j=0 ccu=100)", got.NodeId)
	}
}

func TestPickP2C_TieGoesToFirstSampled(t *testing.T) {
	// 동률 (ccu 둘 다 50). a.Ccu <= b.Ccu 라 a (= nodes[i]) 가 우승.
	// intn=0,0 → i=0, j 보정 후 1.
	nodes := []FNodeInfo{mkNode(1, 50), mkNode(2, 50)}
	intn := func(n int) int { return 0 }
	got := PickP2C(nodes, intn)
	if got.NodeId != 1 {
		t.Errorf("got NodeId=%d, want 1 (tie goes to first sampled)", got.NodeId)
	}
}

func TestPickP2C_NilIntn_FallsBackToDefaultRand(t *testing.T) {
	// nil intn 이 panic 안 하고 nodes 중 하나를 반환하는지만 검증.
	nodes := []FNodeInfo{mkNode(1, 10), mkNode(2, 20), mkNode(3, 30)}
	got := PickP2C(nodes, nil)
	if got.NodeId != 1 && got.NodeId != 2 && got.NodeId != 3 {
		t.Errorf("got NodeId=%d, must be one of registered nodes", got.NodeId)
	}
}
