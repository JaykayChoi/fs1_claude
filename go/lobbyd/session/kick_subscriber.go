package session

import (
	"context"
	"encoding/json"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"sync"
	"time"
)

// kickWaitTimeout — ack 응답 대기 한도. login latency 와의 trade-off:
//
//	너무 짧으면 정상 ack 도 놓침 → "skip 한 dup-kick" 으로 prev 세션 정리 지연.
//	너무 길면 login latency 가 그만큼 증가.
//
// var 로 노출 — 단위 테스트가 짧게 줄여 timeout 시나리오를 빠르게 검증.
var kickWaitTimeout = 3 * time.Second

// cross-lobbyd dup-login kick 협력 프로토콜 (per-node 채널 + in-memory 맵, UWO 방식).
//
// 핵심 원칙: 펍섭 채널 키엔 노드 id 만 (`lobbyd:kick:{nodeId}`). accountId 는 payload
// 에 넣는다. 각 노드는 자기 채널 하나만 구독하고, "어느 account 의 ack 인지" 는
// in-memory pendingKicks 맵(accountId 키) 으로 노드 안에서 라우팅한다 — 구독 수는
// O(노드) 이지 O(account) 가 아니다.
//
// 흐름 (B 가 A 의 세션을 kick):
//  1. A 에 사용자 X 로그인 → last_lobbyd_id = A. (A 는 `lobbyd:kick:{A}` 구독 중)
//  2. B 에 같은 사용자 로그인 → CAS prev=A 발견.
//  3. B 가 pendingKicks[accountId] 에 대기 채널 등록 (publish 전에 — ack race 방지).
//  4. B 가 A 의 채널 `lobbyd:kick:{A}` 로 req publish (PublishCount). 구독자 0
//     (A 죽음/미구독) 이면 즉시 단락 (대기 없음).
//  5. A 만 수신 (point-to-point) → 세션 있으면 Kickout, 없으면(이미 떠남 / nodeId
//     재사용) 즉시 — 둘 다 요청자 B 채널 `lobbyd:kick:{B}` 로 ack publish. (Kickout
//     실패만 ack 생략 → 요청자가 timeout 으로 보수 처리.)
//  6. B 가 자기 채널에서 ack 수신 → pendingKicks[accountId] 로 대기자 깨움.
//  7. ack 가 안 오는 경우(prev 죽어 4번에서 단락 / Kickout 실패)만 timeout (3s) →
//     prev 세션은 idle timer 가 정리.

// 메시지 type — 한 노드의 채널엔 자신이 대상인 req 와 자신이 요청한 kick 의 ack 가
// 모두 오므로 Type 으로 구분한다.
const (
	kickTypeReq = "req"
	kickTypeAck = "ack"
)

// FKickMsg 가 per-node kick 채널 (ChannelLobbydKickNode) 의 통합 payload. 채널 키엔
// 노드 id 만, accountId 는 여기 payload 에 (노드 안 라우팅은 in-memory 맵).
type FKickMsg struct {
	Type      string `json:"type"`             // kickTypeReq | kickTypeAck
	AccountId int64  `json:"accountId"`        // 대상 account
	FromNode  int    `json:"fromNode"`         // req: 요청자(=ack 보낼 곳) / ack: 처리자(로깅)
	Reason    string `json:"reason,omitempty"` // req 만
}

// 진행 흐름 식별용.
const (
	KickReasonDuplicate = "duplicate"
	KickReasonGm        = "gm"
)

// pendingKicks — 이 노드가 발행한 kick 의 ack 대기자. accountId → 신호 채널.
//
// LOAD-BEARING INVARIANT — accountId 키가 옳은 이유:
//
//	"한 account 는 동시에 ≤1 개의 온라인 게임 세션을 갖는다."
//
// FS1·UWO 모두 한 계정은 (여러 서버에 캐릭터를 둘 수 있어도) 한 번에 한 서버만
// 플레이한다 = 동시 온라인 세션 1개. FS1 에서 이 단일-세션 불변식은 이렇게 성립한다:
//   - 로그인이 항상 account 레벨 핀 accounts.last_login_server_id 가 가리키는 단일
//     서버로만 들어간다 (getOrCreateUser). → 활성 (account, server) 행이 유일.
//   - 그 단일 행의 dup-login CAS 가 prev owner 노드로 kick 발행 (accountId 로).
//   - 세션매니저가 account 당 2세션 거부 + 직전 세션 kick.
//
// 그래서 "이 account 의 온라인 세션" 의 자연스러운 키는 accountId 다. (UWO 가 kick 을
// userId 로 키잉하는 건 멀티서버라서가 *아니다* — UWO lobbyd 의 런타임 세션 핸들이
// 캐릭터=userId 일 뿐이고, "동시 1세션" 강제는 UWO 도 account 레벨 슬롯
// a_accounts.lastUserId/lastLobby 에서 한다. UWO 도 단일-서버 모델이다.)
//
// 같은 invariant 가 handleKickReq 의 ack 경로 안전성도 뒷받침한다. 정밀하게는: timeout
// 으로 빠진 직전 시도의 *지연된* ack 가 같은 account 의 *현재* 대기자를 깨울 수는 있다
// (nonce 가 없어 구분 불가). 단 무해하다 — KickPrevLobbydAndWait 의 acked 반환값은
// dev.go 에서 로그만 게이트하고 login 제어엔 안 쓰이며(s.Login 은 무조건 진행), 단일-
// 세션 보장은 DB CAS + 대상 노드의 Kickout 이 한다. (UWO 도 nonce 없이 동일한 benign
// race 를 그대로 운영. acked 를 login 제어에 쓰게 되면 그때 correlation token 을 도입.)
//
// ⚠ CAVEAT — 이 invariant 는 "account 가 항상 같은 서버(last_login_server_id)로만
// 로그인" 에 의존한다 (changeServer / 서버 전환 진입점이 전부 dormant). 서버 전환을
// 켤 때 주의할 점은 kick 키(accountId)가 아니라 **소유권 granularity** 다: FS1 의
// 소유권은 (account, server) *행 단위*(users.last_lobbyd_id) 라, 새 서버 행의
// dup-login CAS 는 그 account 가 *다른* 서버에 들고 있는 라이브 세션을 못 본다(그
// 행의 prev 만 보므로) → account 가 두 서버에 동시 온라인이 되어 invariant 가 깨진다.
// 따라서 서버 전환 구현 시 직전 서버의 세션을 **account 레벨 lookup 으로 명시적으로**
// kick 해야 한다 (UWO 가 account 레벨 단일 슬롯 lastUserId/lastLobby 로 어느 서버든
// 현재 세션을 kick 하는 것처럼). 이때도 kick *키* 는 accountId 그대로 — 바뀌는 건
// "현재 세션을 어디서 찾느냐"(행 단위 → account 레벨)이지 키가 아니다.
var (
	pendingKicksMu sync.Mutex
	pendingKicks   = make(map[int64]chan struct{})
)

func registerPendingKick(accountId int64) chan struct{} {
	ch := make(chan struct{}, 1)
	pendingKicksMu.Lock()
	pendingKicks[accountId] = ch
	pendingKicksMu.Unlock()
	return ch
}

func unregisterPendingKick(accountId int64) {
	pendingKicksMu.Lock()
	delete(pendingKicks, accountId)
	pendingKicksMu.Unlock()
}

// signalPendingKick 가 accountId 의 대기자에게 (있으면) non-blocking 신호.
func signalPendingKick(accountId int64) {
	pendingKicksMu.Lock()
	ch, ok := pendingKicks[accountId]
	pendingKicksMu.Unlock()
	if !ok {
		// 대기자 없음 — 이미 timeout 으로 빠졌거나 우리 노드가 보낸 kick 이 아님.
		return
	}
	select {
	case ch <- struct{}{}:
	default: // 이미 신호됨 (중복 ack) — 무시.
	}
}

// RunKickSubscriber 가 자기 노드의 kick 채널 ChannelLobbydKickNode(SqflakeNodeId)
// 메시지 수신 루프 — lobbyd boot 단계에서 단일 goroutine 으로 실행. wredis 가
// 미초기화면 즉시 return 하여 optional wiring 을 깨끗하게 유지.
//
// 종료 조건: caller 가 ctx 를 cancel 하거나 PubSub 가 끊겼을 때.
func RunKickSubscriber(ctx context.Context) {
	if wredis.Client() == nil {
		zapper.Info("RunKickSubscriber: wredis not initialized, kick subscriber disabled")
		return
	}

	kickChannel := wredis.ChannelLobbydKickNode(gconf.SqflakeNodeId)
	ps, err := wredis.Subscribe(kickChannel)
	if err != nil {
		zapper.Error("RunKickSubscriber: Subscribe failed", "Error", err)
		return
	}
	defer ps.Close()

	zapper.Info("RunKickSubscriber: started", "Channel", kickChannel)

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

// KickPrevLobbydAndWait — B 측. prev 노드 채널로 req 발행 후 ack(또는 timeout) 대기.
//
// 대기는 per-account 채널 구독이 아니라 in-memory pendingKicks 맵 + RunKickSubscriber
// 가 받아주는 ack 로 처리한다 (UWO 방식). caller 는 prev 가 live 인지 사전 검사하고
// 호출하지만, PublishCount==0 은 그보다 정밀한 "지금 실제로 누군가 듣고 있나" 신호다.
func KickPrevLobbydAndWait(accountId cms.FAccountId, prevNodeId int) (acked bool) {
	// publish 전에 대기자 등록 — ack 가 publish 직후 도착하는 race 방지.
	ackCh := registerPendingKick(int64(accountId))
	defer unregisterPendingKick(int64(accountId))

	payload, _ := json.Marshal(FKickMsg{
		Type:      kickTypeReq,
		AccountId: int64(accountId),
		FromNode:  gconf.SqflakeNodeId,
		Reason:    KickReasonDuplicate,
	})
	count, err := fnPublishCount(wredis.ChannelLobbydKickNode(prevNodeId), string(payload))
	if err != nil {
		zapper.Warn("KickPrevLobbydAndWait: Publish failed",
			"AccountId", int(accountId), "PrevNodeId", prevNodeId, "Error", err)
		return false
	}
	if count == 0 {
		// prev 노드가 자기 채널을 구독하고 있지 않음 (죽음 / 이미 떠남). kick 받을
		// 세션이 없으니 ack 를 기다릴 필요 없이 즉시 통과.
		zapper.Info("KickPrevLobbydAndWait: prev node not subscribed, skipping wait",
			"AccountId", int(accountId), "PrevNodeId", prevNodeId)
		return false
	}

	select {
	case <-ackCh:
		return true
	case <-time.After(kickWaitTimeout):
		zapper.Warn("KickPrevLobbydAndWait: ack timeout — prev session may persist briefly",
			"AccountId", int(accountId), "PrevNodeId", prevNodeId)
		return false
	}
}

// Test seam — handleKick* 의 외부 호출을 fake 로 교체 가능.
var (
	fnPublish      = wredis.Publish
	fnPublishCount = wredis.PublishCount
	fnIsOnline     = IsOnline
	fnKickout      = Kickout
)

// handleKickMessage 가 자기 채널 메시지를 type 별로 분기. 외부 호출 가능 — 단위
// 테스트가 PubSub 우회하고 payload 직접 주입.
func handleKickMessage(payload string) {
	var msg FKickMsg
	if err := json.Unmarshal([]byte(payload), &msg); err != nil {
		zapper.Warn("Kick payload unmarshal failed", "Payload", payload, "Error", err)
		return
	}
	switch msg.Type {
	case kickTypeReq:
		handleKickReq(msg)
	case kickTypeAck:
		signalPendingKick(msg.AccountId)
	default:
		zapper.Warn("Kick: unknown message type", "Type", msg.Type, "Payload", payload)
	}
}

// handleKickReq — 내가 대상인 kick 요청 처리. 세션 있으면 Kickout, 없으면 즉시 —
// 둘 다 요청자에게 ack (UWO userManager.ts:152 의 offline 즉시 ack 와 동일). ack 는
// "이 노드엔 그 account 의 세션이 더 이상 없다 = 너 진행해도 된다" 의 의미라, 세션이
// 원래 없었든(재시작 / 이미 logout / 다른 노드가 처리) Kickout 으로 막 끊었든 동일하게
// 안전하다. **유일한 예외는 Kickout 실패** — 세션이 실제로 안 끊겼는데 ack 하면 요청자가
// 진행해 double-session 이 되므로 ack 를 생략하고 요청자가 보수적으로 timeout 하게 둔다.
//
// 안전성은 pendingKicks 의 단일-대기자 invariant + acked 가 login 제어에 쓰이지 않는
// 다는 점에 기댄다 (순차 재시도 시 지연 ack 의 경계 케이스는 파일 상단 pendingKicks
// 주석 참조).
func handleKickReq(msg FKickMsg) {
	// self-publish 가드 — per-node 채널 + auth 게이트 (prev != self) 상 정상 경로엔
	// 없지만, 자기 kick 이 자기 채널에 오면 방금 로그인한 자기 세션을 끊는 footgun
	// 이라 막는다.
	if msg.FromNode == gconf.SqflakeNodeId {
		return
	}
	accountId := cms.FAccountId(msg.AccountId)

	if fnIsOnline(accountId) {
		if err := fnKickout(accountId, LogoutReasonDuplicate); err != nil {
			// Kickout 실패 = 세션이 실제로 안 끊김 → ack 보내면 안 됨. 요청자는
			// timeout 으로 보수 처리하고, prev 세션은 idle timer 가 결국 정리.
			zapper.Warn("Kick: Kickout failed (no ack — requester will timeout)",
				"AccountId", msg.AccountId, "Error", err)
			return
		}
		zapper.Info("Kick: processed", "AccountId", msg.AccountId, "FromNode", msg.FromNode)
	} else {
		// 이 lobbyd 가 그 세션을 안 갖고 있음 (이미 logout / 다른 노드가 처리 /
		// nodeId 재사용 재시작 등). 끊을 게 없으니 즉시 ack 로 요청자가 timeout 까지
		// 안 기다리게 한다.
		zapper.Info("Kick: no local session — acking clear",
			"AccountId", msg.AccountId, "FromNode", msg.FromNode)
	}

	// 세션 없음 또는 Kickout 성공 — 둘 다 "이 노드엔 그 세션 없음" 이므로 요청자 채널로 ack.
	sendKickAck(msg.FromNode, msg.AccountId)
}

// sendKickAck 가 요청자(toNode)의 per-node 채널로 ack 를 best-effort publish.
func sendKickAck(toNode int, accountId int64) {
	ackPayload, _ := json.Marshal(FKickMsg{
		Type:      kickTypeAck,
		AccountId: accountId,
		FromNode:  gconf.SqflakeNodeId,
	})
	if err := fnPublish(wredis.ChannelLobbydKickNode(toNode), string(ackPayload)); err != nil {
		zapper.Warn("Kick: ack publish failed (best-effort)",
			"AccountId", accountId, "ToNode", toNode, "Error", err)
	}
}
