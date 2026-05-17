package session

import (
	"context"
	"encoding/json"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"time"
)

// kickWaitTimeout — ack 응답 대기 한도. login latency 와의 trade-off:
//
//	너무 짧으면 정상 ack 도 놓침 → "skip 한 dup-kick" 으로 prev 세션 정리 지연.
//	너무 길면 login latency 가 그만큼 증가. 3s 는 plan F3 의 기본값.
//
// var 로 노출 — 단위 테스트가 짧게 줄여 timeout 시나리오를 빠르게 검증.
var kickWaitTimeout = 3 * time.Second

// Phase A-full / Phase F3 cross-lobbyd dup-login kick 협력 프로토콜.
//
// 흐름:
//  1. Lobbyd A 에 사용자 X 가 로그인. last_lobbyd_id = A.
//  2. Lobbyd B 에 같은 사용자가 로그인 — CAS 가 prev=A 를 발견.
//  3. Lobbyd B 가 SubscribeKickConfirmed(accountId) 로 ack 채널 사전 구독.
//  4. Lobbyd B 가 ChannelLobbydKick 으로 publish {accountId, fromNode=B, reason="duplicate"}.
//  5. *모든* 라이브 lobbyd (구독 중) 가 받아본다 → fromNode 가 자기 자신이면 skip.
//  6. Lobbyd A 가 자기 세션 manager 에 accountId 가 있으면 Kickout(Duplicate) +
//     ChannelKickConfirmed(accountId) 로 ack publish.
//  7. Lobbyd B 의 SubscribeKickConfirmed channel 이 fire → 진행.
//  8. Lobbyd B 가 timeout (3s) 안에 ack 없으면 Warn 만 남기고 그래도 진행 (login
//     완결성을 ack 대기로 막지 않음 — prev 의 세션은 idle timer 가 정리).

// FKickReq 가 ChannelLobbydKick 의 payload 스키마.
type FKickReq struct {
	AccountId int64  `json:"accountId"`
	FromNode  int    `json:"fromNode"`
	Reason    string `json:"reason"`
}

// 진행 흐름 식별용 — fmt.Sprintf 회피 + lint-friendly.
const (
	KickReasonDuplicate = "duplicate"
	KickReasonGm        = "gm"
)

// RunKickSubscriber 가 ChannelLobbydKick 의 메시지 수신 루프 — lobbyd boot 단계
// 에서 단일 goroutine 으로 실행. wredis 가 미초기화면 즉시 return 하여
// optional wiring 을 깨끗하게 유지.
//
// 종료 조건: caller 가 ctx 를 cancel 하거나 PubSub 가 끊겼을 때.
// graceful shutdown 시 호출자 측에서 ctx.Cancel + Close → 자연 종료.
func RunKickSubscriber(ctx context.Context) {
	if wredis.Client() == nil {
		zapper.Info("RunKickSubscriber: wredis not initialized, kick subscriber disabled")
		return
	}

	ps, err := wredis.Subscribe(wredis.ChannelLobbydKick)
	if err != nil {
		zapper.Error("RunKickSubscriber: Subscribe failed", "Error", err)
		return
	}
	defer ps.Close()

	zapper.Info("RunKickSubscriber: started", "Channel", wredis.ChannelLobbydKick)

	ch := ps.Channel()
	for {
		select {
		case <-ctx.Done():
			zapper.Info("RunKickSubscriber: stopping (ctx done)")
			return
		case msg, ok := <-ch:
			if !ok {
				zapper.Warn("RunKickSubscriber: PubSub channel closed")
				return
			}
			handleKickMessage(msg.Payload)
		}
	}
}

// KickPrevLobbydAndWait — Phase F3 의 cross-lobbyd dup-kick 클라이언트 측.
//
//	1. ChannelKickConfirmed(accountId) 에 사전 구독 (publish 후 ack 까지 race 방지).
//	2. ChannelLobbydKick 에 FKickReq publish.
//	3. ack 또는 KickWaitTimeout 대기.
//	4. PubSub 정리.
//
// caller 는 prev 가 live 인지 사전에 검사하고 호출. wredis 미초기화 / publish
// 실패 시 false 반환 — caller 가 best-effort 진행 (prev 세션은 idle timer 가
// 결국 정리).
//
// fnXxx 가 package var 로 노출돼 있어 단위 테스트가 wredis 우회 가능.
func KickPrevLobbydAndWait(accountId cms.FAccountId, prevNodeId int) (acked bool) {
	if fnSubscribe == nil || fnPublish == nil {
		return false
	}
	confirmCh := wredis.ChannelKickConfirmed(int64(accountId))
	ps, err := fnSubscribe(confirmCh)
	if err != nil {
		zapper.Warn("KickPrevLobbydAndWait: Subscribe failed (best-effort skip)",
			"AccountId", int(accountId), "Error", err)
		return false
	}
	defer ps.Close()

	payload, _ := json.Marshal(FKickReq{
		AccountId: int64(accountId),
		FromNode:  gconf.SqflakeNodeId,
		Reason:    KickReasonDuplicate,
	})
	if err := fnPublish(wredis.ChannelLobbydKick, string(payload)); err != nil {
		zapper.Warn("KickPrevLobbydAndWait: Publish failed",
			"AccountId", int(accountId), "Error", err)
		return false
	}

	// go-redis 의 PubSub.ReceiveMessage(ctx) 가 ctx-deadline 을 항상 지키지 않아
	// (특히 miniredis 환경) Channel() + time.After 패턴으로 timeout 처리.
	select {
	case <-ps.Channel():
		return true
	case <-time.After(kickWaitTimeout):
		zapper.Warn("KickPrevLobbydAndWait: ack timeout — prev session may persist briefly",
			"AccountId", int(accountId), "PrevNodeId", prevNodeId)
		return false
	}
}

// Test seam — KickPrevLobbydAndWait + handleKickMessage 의 외부 호출을 fake 로
// 교체 가능. 단위 테스트가 wredis / gManager 없이 동작 검증.
var (
	fnSubscribe = wredis.Subscribe
	fnPublish   = wredis.Publish
	fnIsOnline  = IsOnline
	fnKickout   = Kickout
)

// handleKickMessage 가 단일 kick 요청을 처리. 외부에서 호출 가능 — 단위
// 테스트가 PubSub 우회하고 payload 직접 주입.
func handleKickMessage(payload string) {
	var req FKickReq
	if err := json.Unmarshal([]byte(payload), &req); err != nil {
		zapper.Warn("Kick payload unmarshal failed", "Payload", payload, "Error", err)
		return
	}
	// 자기 자신이 publish 한 메시지 (모든 subscriber 가 받음) → skip.
	if req.FromNode == gconf.SqflakeNodeId {
		return
	}
	accountId := cms.FAccountId(req.AccountId)
	if !fnIsOnline(accountId) {
		// 이 lobbyd 가 해당 세션을 가지고 있지 않음. ack 보낼 의무 없음 —
		// 다른 lobbyd 가 보낼 것이거나 이미 logout 된 상태.
		return
	}
	if err := fnKickout(accountId, LogoutReasonDuplicate); err != nil {
		zapper.Warn("Kick: Kickout failed", "AccountId", req.AccountId, "Error", err)
		// ack 를 보내지 않음 — 요청자는 timeout 으로 처리.
		return
	}
	if err := fnPublish(wredis.ChannelKickConfirmed(req.AccountId), `{"ok":true}`); err != nil {
		zapper.Warn("Kick: ack publish failed (best-effort)",
			"AccountId", req.AccountId, "Error", err)
	}
}
