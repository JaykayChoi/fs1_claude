package wdb

import (
	"strings"
	"testing"
)

// user_node.go 의 명시적 0-reject 가드 단위 테스트.
//
// CAS 계열 (ClearUserLastLobbydIdIfOwner / ClearUserLastPushdIdIfOwner) 와
// node-broad cleanup (ClearLastLobbydIdForNode / ClearLastPushdIdForNode) 가
// `expectedNodeId == 0` / `nodeId == 0` 호출을 의도적으로 거부한다 — 0 은
// "owner 없음" 의미라 그 값을 expected/target 으로 받으면 호출 자체가 잘못됨.
//
// 이 reject 는 gDbe 호출 전 short-circuit 이라 실 DB 없이 단위 테스트 가능.
// SQL semantic 자체의 검증 (atomic CAS UPDATE 등) 은 Phase J 통합 테스트.

func TestClearUserLastLobbydIdIfOwner_ExpectedZero_Rejects(t *testing.T) {
	cleared, err := ClearUserLastLobbydIdIfOwner(1, 1, 0)
	if err == nil {
		t.Fatal("expected error for expectedNodeId=0, got nil")
	}
	if cleared {
		t.Errorf("cleared=true on rejection, want false")
	}
	if !strings.Contains(err.Error(), "expectedNodeId 0 not allowed") {
		t.Errorf("err message = %q, want substring 'expectedNodeId 0 not allowed'", err.Error())
	}
}

func TestClearUserLastPushdIdIfOwner_ExpectedZero_Rejects(t *testing.T) {
	cleared, err := ClearUserLastPushdIdIfOwner(1, 1, 0)
	if err == nil {
		t.Fatal("expected error for expectedNodeId=0, got nil")
	}
	if cleared {
		t.Errorf("cleared=true on rejection, want false")
	}
	if !strings.Contains(err.Error(), "expectedNodeId 0 not allowed") {
		t.Errorf("err message = %q, want substring 'expectedNodeId 0 not allowed'", err.Error())
	}
}

func TestClearLastLobbydIdForNode_Zero_Rejects(t *testing.T) {
	rows, err := ClearLastLobbydIdForNode(0)
	if err == nil {
		t.Fatal("expected error for nodeId=0, got nil")
	}
	if rows != 0 {
		t.Errorf("rowsAffected=%d, want 0 on rejection", rows)
	}
	if !strings.Contains(err.Error(), "nodeId 0 not allowed") {
		t.Errorf("err message = %q, want substring 'nodeId 0 not allowed'", err.Error())
	}
}

func TestClearLastPushdIdForNode_Zero_Rejects(t *testing.T) {
	rows, err := ClearLastPushdIdForNode(0)
	if err == nil {
		t.Fatal("expected error for nodeId=0, got nil")
	}
	if rows != 0 {
		t.Errorf("rowsAffected=%d, want 0 on rejection", rows)
	}
	if !strings.Contains(err.Error(), "nodeId 0 not allowed") {
		t.Errorf("err message = %q, want substring 'nodeId 0 not allowed'", err.Error())
	}
}
