package session

import (
	"context"
	"encoding/json"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"strconv"
	"sync/atomic"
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
//
// Nonce 는 발신자가 생성한 correlation-id. 동시에 여러 lobbyd 가 같은 accountId
// 에 대해 kick 요청을 보내면 `ChannelKickConfirmed(accountId)` 가 모든 발신자에
// 의해 공유 구독되어 ack cross-talk 가 발생한다 (다른 발신자의 kick 에 대한 ack
// 를 자기 것으로 오인). Nonce 가 "내 kick 의 ack 만 받아들임" 보장.
//
// TargetNode 는 발신자가 CAS prev 로 알아낸 "kick 받아야 할 lobbyd" 의 nodeId.
// receiver 가 자기 SqflakeNodeId 와 일치할 때만 처리 — N lobbyd 중 stale 한
// 노드가 (IsOnline=true 라서) false ack 보내는 race 방지. 0 (zero value /
// 미설정) 은 legacy 호환 — receiver 가 무조건 처리.
type FKickReq struct {
	AccountId  int64  `json:"accountId"`
	FromNode   int    `json:"fromNode"`
	TargetNode int    `json:"targetNode"`
	Reason     string `json:"reason"`
	Nonce      string `json:"nonce"`
}

// FKickAck 가 ChannelKickConfirmed 의 payload 스키마. 처리자가 받은 FKickReq 의
// Nonce 를 그대로 echo — 발신자가 자기 nonce 와 비교하여 매칭 ack 만 accept.
//
// 롤링 deploy 호환: 구버전 lobbyd 가 `{"ok":true}` (Nonce 미포함) 으로 ack 하면
// 신버전 발신자의 Unmarshal 은 성공하지만 ack.Nonce == "" 라 발신자 nonce 와
// 불일치 → 발신자는 timeout 처리. 신버전 처리자가 구버전 FKickReq (Nonce="")
// 받으면 ack 의 Nonce 도 "" — 구버전 발신자는 message-arrived 만 보고 success
// 판단 (기존 동작). 즉 신→구 방향은 timeout, 구→신 방향은 정상.
type FKickAck struct {
	Ok    bool   `json:"ok"`
	Nonce string `json:"nonce"`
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
// fnXxx 가 package var 로 노출돼 있어 단위 테스트가 wredis 우회 가능. 운영
// 환경에서 fnSubscribe / fnPublish 가 nil 인 경우는 없음 (package init 시 wredis
// 함수 binding) — guard 는 dead-code 라 제거.
func KickPrevLobbydAndWait(accountId cms.FAccountId, prevNodeId int) (acked bool) {
	confirmCh := wredis.ChannelKickConfirmed(int64(accountId))
	ps, err := fnSubscribe(confirmCh)
	if err != nil {
		zapper.Warn("KickPrevLobbydAndWait: Subscribe failed (best-effort skip)",
			"AccountId", int(accountId), "Error", err)
		return false
	}
	defer ps.Close()

	nonce := fnGenerateNonce()
	payload, _ := json.Marshal(FKickReq{
		AccountId:  int64(accountId),
		FromNode:   gconf.SqflakeNodeId,
		TargetNode: prevNodeId,
		Reason:     KickReasonDuplicate,
		Nonce:      nonce,
	})
	if err := fnPublish(wredis.ChannelLobbydKick, string(payload)); err != nil {
		zapper.Warn("KickPrevLobbydAndWait: Publish failed",
			"AccountId", int(accountId), "Error", err)
		return false
	}

	// ack loop: 매칭 nonce 가 올 때까지 받음. timeout 은 loop 밖에서 한 번만 set —
	// 매칭 안 되는 ack 가 들어와도 timer reset 되지 않아 전체 대기 한도는 그대로.
	// go-redis 의 PubSub.ReceiveMessage(ctx) 가 ctx-deadline 을 항상 지키지 않아
	// (특히 miniredis 환경) Channel() + Timer 패턴으로 timeout 처리.
	// time.NewTimer + defer Stop — 매칭 ack 로 빨리 빠질 때 leftover timer goroutine
	// 즉시 회수 (login hot path 라 leak 방지).
	deadlineTimer := time.NewTimer(kickWaitTimeout)
	defer deadlineTimer.Stop()
	for {
		select {
		case msg, ok := <-ps.Channel():
			if !ok {
				return false
			}
			var ack FKickAck
			if err := json.Unmarshal([]byte(msg.Payload), &ack); err != nil {
				zapper.Warn("KickPrevLobbydAndWait: ack unmarshal failed",
					"AccountId", int(accountId), "Payload", msg.Payload, "Error", err)
				continue
			}
			if ack.Nonce != nonce {
				// 다른 발신자의 kick 에 대한 ack (cross-talk). 계속 대기.
				continue
			}
			return true
		case <-deadlineTimer.C:
			zapper.Warn("KickPrevLobbydAndWait: ack timeout — prev session may persist briefly",
				"AccountId", int(accountId), "PrevNodeId", prevNodeId)
			return false
		}
	}
}

// generateKickNonce — 프로세스 내에서 충돌 없는 correlation-id 생성. 형식:
// `{nodeId}-{nano}-{seq}` 로 노드 간 + 프로세스 재시작 충돌도 회피. 같은 ns 에 두
// goroutine 의 atomic.Int64 seq 가 distinct 값을 보장. SqflakeNodeId 가 0 (미설정)
// 이어도 nano+seq 만으로 단일 프로세스 안에서는 unique — 운영 환경 노드 ID 충돌 시
// 무한 같은 ns 재시작 같은 극단 케이스에서만 잠재적 충돌.
var kickNonceSeq atomic.Int64

func generateKickNonce() string {
	return strconv.Itoa(gconf.SqflakeNodeId) + "-" +
		strconv.FormatInt(time.Now().UnixNano(), 10) + "-" +
		strconv.FormatInt(kickNonceSeq.Add(1), 10)
}

// Test seam — KickPrevLobbydAndWait + handleKickMessage 의 외부 호출을 fake 로
// 교체 가능. 단위 테스트가 wredis / gManager 없이 동작 검증.
var (
	fnSubscribe     = wredis.Subscribe
	fnPublish       = wredis.Publish
	fnIsOnline      = IsOnline
	fnKickout       = Kickout
	fnGenerateNonce = generateKickNonce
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
	// TargetNode 매치 검사 — 발신자가 CAS prev 로 알아낸 "kick 받아야 할" 노드만
	// 처리. TargetNode==0 (legacy publisher) 면 모든 IsOnline 가 처리하여 이전
	// 호환 유지. TargetNode>0 인데 self 아니면 skip — stale 한 다른 lobbyd 가
	// (IsOnline=true 라도) false ack 보내는 race 방지.
	if req.TargetNode != 0 && req.TargetNode != gconf.SqflakeNodeId {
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
	// ack 에 request 의 Nonce 를 echo — cross-talk 방지. 구버전 발신자 (Nonce="")
	// 가 보낸 요청은 ack 의 Nonce 도 "" 가 되어 구버전 발신자 호환 유지.
	ackPayload, _ := json.Marshal(FKickAck{Ok: true, Nonce: req.Nonce})
	if err := fnPublish(wredis.ChannelKickConfirmed(req.AccountId), string(ackPayload)); err != nil {
		zapper.Warn("Kick: ack publish failed (best-effort)",
			"AccountId", req.AccountId, "Error", err)
	}
	// 운영 가시성 + 통합 테스트 검증 surface — dup-kick 이 본 노드에서 처리됐음을
	// 명시 로그. 운영자가 dup-kick 빈도 / 어느 노드에서 처리했는지 추적 + C2
	// (cross-lobbyd dup-login kick) 시나리오가 stderr tail 로 처리 노드 확인.
	zapper.Info("Kick: processed",
		"AccountId", req.AccountId,
		"FromNode", req.FromNode,
		"TargetNode", req.TargetNode,
		"Nonce", req.Nonce)
}
