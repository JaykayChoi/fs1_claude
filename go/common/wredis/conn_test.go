package wredis

import (
	"testing"

	"github.com/alicebob/miniredis/v2"
)

// conn.go 의 Init / Close / Client 동작 가드. miniredis 를 이용해 실제 Redis
// 없이 검증. wredis 의 다른 test 들도 이 패턴을 공유한다 (sequential, gClient
// 글로벌이라 t.Parallel() 사용 금지).

func newMr(t *testing.T) *miniredis.Miniredis {
	t.Helper()
	mr := miniredis.RunT(t) // t.Cleanup 으로 자동 종료
	return mr
}

func TestInit_Success(t *testing.T) {
	mr := newMr(t)
	defer Close()

	err := Init(&FConfig{Addr: mr.Addr()})
	if err != nil {
		t.Fatalf("Init(%q) unexpected err: %v", mr.Addr(), err)
	}
	if Client() == nil {
		t.Error("Client() returned nil after successful Init")
	}
}

func TestInit_BadAddr(t *testing.T) {
	defer Close()
	// 99 번 octet 으로 끝나는 사용 가능성 0 의 주소 — 즉시 PING 실패.
	err := Init(&FConfig{Addr: "127.0.0.1:1"})
	if err == nil {
		t.Error("Init with bad addr expected error, got nil")
	}
}

func TestInit_NilConfig(t *testing.T) {
	defer Close()
	if err := Init(nil); err == nil {
		t.Error("Init(nil) expected error, got nil")
	}
}

func TestInit_EmptyAddr(t *testing.T) {
	defer Close()
	if err := Init(&FConfig{Addr: ""}); err == nil {
		t.Error("Init with empty Addr expected error, got nil")
	}
}

func TestClient_BeforeInit(t *testing.T) {
	// 이전 test 의 Close 가 정상 동작했다면 nil.
	Close()
	if c := Client(); c != nil {
		t.Errorf("Client() before Init expected nil, got %v", c)
	}
}

func TestClose_Idempotent(t *testing.T) {
	mr := newMr(t)
	if err := Init(&FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("Init: %v", err)
	}
	if err := Close(); err != nil {
		t.Errorf("Close 1st call: %v", err)
	}
	if err := Close(); err != nil {
		t.Errorf("Close 2nd call (idempotent): %v", err)
	}
	if c := Client(); c != nil {
		t.Errorf("Client() after Close expected nil, got %v", c)
	}
}

func TestClose_BeforeInit(t *testing.T) {
	// Client 가 nil 이라 Close 가 noop. 에러 없어야 함.
	if err := Close(); err != nil {
		t.Errorf("Close before Init expected nil err, got %v", err)
	}
}
