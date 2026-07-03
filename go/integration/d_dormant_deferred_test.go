//go:build integration

package integration

import "testing"

// TestD2_DynamicChannelRefCount / TestD3_CrossPushdBroadcastFanOut —
// **deferred to caller-restore cycle**.
//
// D2 와 D3 의 핵심 invariant 는 lobbyd → pushd 의 user-join/user-leave-guild
// flow + lobbyd 의 `notifier.SendItemBroadcasting` / `SendAssumeGuildMaster`
// publish 가 walking-skeleton 단계에서 caller (gm_handler / guild_status) 가
// `/* */` dormant 상태라 wired 안 됨. 따라서 본 통합 테스트로는 invariant 를
// trigger 시킬 surface 가 없음:
//
//   D2: 2 user 가 같은 guild 가입 시 `chat:guild:G` ref-count 증가, leave 시
//        decrement — `OnUserJoinGuild` / `OnUserLeaveGuild` caller 가 dormant
//   D3: lobbyd 의 `SendItemBroadcasting` 이 `system:server:N` 으로 publish,
//        2 pushd 모두 받음 — caller (gm_handler 의 broadcast 트리거) dormant
//
// caller restore 사이클에서 함께 land 해야 하는 항목은
// `.claude/memory/TODO.md` 의 "When dormant lobbyd callers come back online" 섹션에
// 등록됨. 본 stub 은 catalog 추적용 placeholder — caller 가 살아나면 본 파일을
// 삭제하고 d2/d3 별도 파일로 실 구현 추가.

func TestD2_DynamicChannelRefCount(t *testing.T) {
	t.Skip("D2 — pushd dynamic ref-count: caller (OnUserJoinGuild/OnUserLeaveGuild) dormant — deferred to caller-restore cycle. See .claude/memory/TODO.md")
}

func TestD3_CrossPushdBroadcastFanOut(t *testing.T) {
	t.Skip("D3 — cross-pushd broadcast fan-out: caller (notifier.SendItemBroadcasting trigger) dormant — deferred to caller-restore cycle. See .claude/memory/TODO.md")
}
