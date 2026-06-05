package main

import (
	"fs1/common/color"
	"fs1/lobbyd/wdb"
	"testing"
)

// TestPrologueCompleted — login(신규 계정) → IsPrologueSeen=false →
// /user/prologueCompleted → 멱등 재호출 → DB users.is_prologue_seen=1 검증.
// 클라 게이팅(LoginViewModel)의 서버측 계약 전체를 커버한다:
// 신규 유저는 프롤로그를 보고, 완료 ACK 는 멱등이며, 플래그는 영속된다.
func TestPrologueCompleted(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 신규 계정의 로그인 패킷은 is_prologue_seen=0 (컬럼 DEFAULT) — 프롤로그 재생 대상.
	if k.Store().User.IsPrologueSeen {
		t.Fatal(color.Red("fresh account must have IsPrologueSeen=false in the login packet"))
	}

	// 완료 ACK — 성공 + bot store 미러.
	k.ReqPrologueCompleted()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("prologueCompleted failed: %v"), k.GetLastErr())
	}
	if !k.Store().User.IsPrologueSeen {
		t.Fatal(color.Red("bot store IsPrologueSeen must mirror true after the ACK"))
	}

	// 멱등성 — 두 번째 호출도 OK (fire-and-forget 재시도/유실 재호출 시나리오).
	k.ReqPrologueCompleted()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("second (idempotent) prologueCompleted failed: %v"), k.GetLastErr())
	}

	// DB 영속 검증 — users.is_prologue_seen=1 이어야 다음 로그인(wdb.GetUser →
	// 로그인 패킷)의 게이팅(스킵)이 성립한다. user_id 직접 조회 (bot store 의
	// RegServer 는 HeroStatus 미복원으로 미채움이라 GetUser(account,server) 경유 불가).
	var seenRaw int8
	err = wdb.GetDbe().QueryRow(
		"SELECT is_prologue_seen FROM users WHERE user_id = ?", k.UserId()).Scan(&seenRaw)
	if err != nil {
		t.Fatalf(color.Red("is_prologue_seen query failed: %v"), err)
	}
	if seenRaw != 1 {
		t.Fatalf(color.Red("users.is_prologue_seen=%d, want 1 after prologueCompleted"), seenRaw)
	}
}
