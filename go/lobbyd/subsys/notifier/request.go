package notifier

import (
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"fs1/proto/l2p"
	"sync"
)

// Phase G 의 notifier 재구조화:
//   - RPC 라우팅이 단일 PushdBindAddr 에서 wredis registry 의 live entry 로 변경.
//   - per-user 호출 (Register/Unregister/...) 은 users.last_pushd_id 또는 caller
//     가 명시한 pushdNodeId 로 정확한 pushd 를 타겟.
//   - per-process 호출 (CheckForbiddenName / broadcasts) 은 walking-skeleton 에서
//     첫 live pushd 를 선택. Phase A-full 에서 Pub/Sub 으로 자연 broadcast.
//
// 테스트 seam:
//   request, fnGetNodeInfo, fnListLive, fnGetUserLastPushdId, fnClearUserLastPushdId
//   가 package-level var 로 노출 — auth.go 패턴과 동일. 통합테스트 (Phase J) 는
//   실제 wredis/wdb 를 사용.

// Walking-skeleton 에러 — caller 가 의미를 분기할 수 있도록 sentinel 로 노출.
var (
	ErrPushdUnavailable = errors.New("notifier: pushd unavailable (not in registry)")
	ErrNoPushdAvailable = errors.New("notifier: no live pushd in registry")
)

// 테스트 seam — wdb/wredis 호출을 package var 로 추출.
// 운영 환경에서는 실제 구현에 binding; 테스트는 fake 주입.
var (
	fnGetNodeInfo                 = wredis.GetNodeInfo
	fnListLive                    = wredis.ListLive
	fnGetUserLastPushdId          = wdb.GetUserLastPushdId
	fnGetUserLastPushdIdByUserId  = wdb.GetUserLastPushdIdByUserId
	fnClearUserLastPushdIdIfOwner = wdb.ClearUserLastPushdIdIfOwner
	// fnPublish — broadcast (system:server / chat:global:server) 전용. per-user
	// push (notify/game) 는 펍섭이 아니라 owning pushd 로 직접 RPC (sendToUserPushd).
	fnPublish = wredis.Publish
)

// resolvePushdAddrByNodeId 가 nodeId → notify addr 조회. lobbyd→pushd 내부 RPC
// (/register, /unregister, /changeProfile 등) 가 가야 할 포트는 notify (default
// :9021) — pushd 가 "pushd-notify" service type 으로 등록한 addr 를 사용한다.
// "pushd" service type (chat addr, default :9022) 는 gatewayd 가 client URL 반환
// 용도로만 쓰고, 여기 internal RPC 경로에서는 절대 사용하면 안 된다.
func resolvePushdAddrByNodeId(nodeId int) (string, bool) {
	if nodeId == 0 {
		return "", false
	}
	info, ok, err := fnGetNodeInfo(wredis.ServiceTypePushdNotify, nodeId)
	if err != nil {
		zapper.Warn("resolvePushdAddrByNodeId: GetNodeInfo error",
			"NodeId", nodeId, "Error", err)
		return "", false
	}
	if !ok {
		return "", false
	}
	return info.Addr, true
}

// multiPushdWarnOnce — pickFirstLivePushd 가 multi-pushd 환경을 감지했을 때 한
// 번만 경고하기 위한 guard. log spam 방지. Phase A-full Pub/Sub 도입 후에는
// 이 가드 자체가 제거 가능.
var multiPushdWarnOnce sync.Once

// pickFirstLivePushd 가 walking-skeleton 의 "단일 pushd" 가정에서 첫 live entry
// 를 선택. multi-pushd 운영 시 broadcasts/CheckForbiddenName 은 Phase A-full 의
// Pub/Sub 로 자연스럽게 분산됨. CheckForbiddenName 만 재시도 정책을 가지므로
// helper 는 단일 선택만 책임 — 재시도는 caller.
//
// multi-pushd 가드: len(nodes) > 1 면 운영자가 multi-pushd 배포한 것 — 이 헬퍼
// 를 쓰는 경로 (broadcasts + dormant 콜러) 는 multi-pushd 환경에서 silently
// 깨진다 (첫 노드에만 도달, 다른 노드 구독자는 메시지 누락). 따라서 첫 감지
// 시 한 번 경고 — 운영자가 알림으로 인지하고 Phase A-full 활성화하도록.
func pickFirstLivePushd() (addr string, nodeId int, err error) {
	nodes, err := fnListLive("pushd")
	if err != nil {
		return "", 0, fmt.Errorf("notifier: ListLive pushd: %w", err)
	}
	if len(nodes) == 0 {
		return "", 0, ErrNoPushdAvailable
	}
	if len(nodes) > 1 {
		multiPushdWarnOnce.Do(func() {
			zapper.Warn("Multi-pushd detected — broadcasts/dormant routes hit only first live pushd, messages on other pushds dropped silently. Phase A-full Pub/Sub required for correct fan-out.",
				"LivePushdCount", len(nodes))
		})
	}
	return nodes[0].Addr, nodes[0].NodeId, nil
}

// FS1-G1: signature changed in Phase G1 — 6th arg `pushdNodeId int` 추가됨.
// Pre-G1 의 5-arg form (pushdNodeId 없음, 단일 정적 pushd addr 사용) 은 multi-
// pushd 라우팅 못 함. dormant caller (route/user/profile.go, social/guild/*) 복원
// 시 P2C 선택한 pushdNodeId 를 호출처에서 결정해 넘겨야 한다.
//
// RegisterUser — Phase G G2 의 register_chat 핸들러가 P2C 선택한 pushdNodeId 를
// 전달. notifier 는 addr 변환 후 RPC. 성공/실패는 caller 가 처리하고, 성공 시
// 후속으로 wdb.SetUserLastPushdId 가 호출되어 ownership 이 DB 에 기록된다.
func RegisterUser(userId cms.FUserId, name string, sessionId uint64,
	regServer *co.FRegServer, guildId cms.FGuildId, pushdNodeId int,
) error {
	addr, ok := resolvePushdAddrByNodeId(pushdNodeId)
	if !ok {
		return fmt.Errorf("%w: nodeId=%d", ErrPushdUnavailable, pushdNodeId)
	}
	packet := l2p.FRegisterUser{
		UserId:    userId,
		UserName:  name,
		SessionId: sessionId,
		RegServer: *regServer,
		GuildId:   guildId,
	}
	return request(addr, "/register", packet, onRegisterUser)
}

// FS1-G1: signature changed in Phase G1 — `userId` 단일 인자 → `(accountId,
// serverId, sessionId)` 3-tuple. DB-routed lookup (last_pushd_id) 가 (accountId,
// serverId) 키 기반이라 caller 가 두 식별자를 모두 알아야 한다. dormant caller
// 복원 시 s.AccountId() + s.ServerId() + s.NumId() 전달.
//
// UnregisterUser — graceful logout 경로. DB 의 users.last_pushd_id 로 user 가
// 어느 pushd 에 등록돼 있었는지 확인 → 그 pushd 에 /unregister RPC → 성공 시 DB
// last_pushd_id 0 으로 reset.
//
// 반환은 항상 nil — best-effort 의미. orphan pushd 세션이 남아도 idle timeout
// (5분, Phase D5) 이 bounded fallback. RPC 실패조차 caller 에게 surface 하지
// 않고 본 함수 내부에서 Warn log 로 가시화. caller 가 retry 정책 결정할 필요
// 없도록 단순화 (logout 흐름 차단 회피).
//
// 실패 모드:
//   - sql.ErrNoRows: user row 자체 없음 (e.g. account 삭제 직후). 정상 — Debug log.
//   - 그 외 DB err: transient (connection / timeout / deadlock). orphan 위험 →
//     operator 가 인지하도록 Error log + best-effort 진행 (return nil).
//   - addr resolution fail: pushd 가 down/evicted. realmd 가 ClearLastPushdId
//     ForNode 로 일괄 정리하므로 DB clear 만 try 후 nil.
//   - RPC fail: orphan 남음, idle timeout 이 정리. Warn log + return nil.
//
// G2 의 compensation rollback 에서는 UnregisterUserDirect 를 써야 한다 — DB 에
// 아직 last_pushd_id 가 쓰여있지 않은 (RegisterUser 성공 후 SetUserLastPushdId
// 실패) 상황을 정상 처리 못 하기 때문.
func UnregisterUser(accountId cms.FAccountId, serverId cms.FServerId, sessionId uint64) error {
	pushdNodeId, err := fnGetUserLastPushdId(accountId, serverId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			// user row 자체 없음 — 등록 안 됨과 동등. 조용히 진행.
			return nil
		}
		// transient DB error — orphan pushd 세션 위험 신호. Error 로 격상.
		zapper.Error("UnregisterUser: GetUserLastPushdId transient DB error — best-effort skip, orphan bounded by pushd idle timeout",
			"AccountId", int(accountId), "ServerId", int(serverId), "Error", err)
		return nil
	}
	if pushdNodeId == 0 {
		return nil
	}

	addr, ok := resolvePushdAddrByNodeId(pushdNodeId)
	if !ok {
		// pushd 가 dead — realmd cleanup 이 처리. DB 만이라도 reset 시도.
		// IfOwner CAS: 그 사이 registerChat 으로 다른 pushd 로 take-over 됐으면
		// no-op (새 owner 의 last_pushd_id 보호).
		_, _ = fnClearUserLastPushdIdIfOwner(accountId, serverId, pushdNodeId)
		return nil
	}

	packet := l2p.FUnregisterUser{SessionId: sessionId}
	if rpcErr := request(addr, "/unregister", packet, onUnegisterUser); rpcErr != nil {
		return rpcErr
	}
	// RPC 성공 — DB clear. IfOwner CAS 로 take-over race 보호. 실패해도 realmd
	// 가 evict 시 정리하므로 best-effort.
	if _, clearErr := fnClearUserLastPushdIdIfOwner(accountId, serverId, pushdNodeId); clearErr != nil {
		zapper.Warn("UnregisterUser: ClearUserLastPushdIdIfOwner failed",
			"AccountId", int(accountId), "ServerId", int(serverId),
			"PushdNodeId", pushdNodeId, "Error", clearErr)
	}
	return nil
}

// UnregisterUserDirect — G2 compensation rollback 전용. nodeId 를 직접 받아
// DB lookup 우회 + DB clear 없음.
//
// 사용 시점: register_chat 핸들러에서 notifier.RegisterUser 가 성공한 직후
// wdb.SetUserLastPushdId 가 실패한 경우. DB 의 last_pushd_id 는 아직 0/stale
// 이라 DB-routed UnregisterUser 는 잘못된 노드를 unregister 하거나 no-op.
// Direct overload 가 정확한 pushd 의 orphan FPushSession 을 cleanup.
//
// addr resolution 실패 시 ErrPushdUnavailable — bounded by pushd idle timeout
// (5분, D5) 이라 orphan 은 자동 해소.
func UnregisterUserDirect(pushdNodeId int, sessionId uint64) error {
	addr, ok := resolvePushdAddrByNodeId(pushdNodeId)
	if !ok {
		return fmt.Errorf("%w: nodeId=%d", ErrPushdUnavailable, pushdNodeId)
	}
	packet := l2p.FUnregisterUser{SessionId: sessionId}
	return request(addr, "/unregister", packet, onUnegisterUser)
}

// ChangeProfile — walking-skeleton 에서 first live pushd 만 타겟. 운영에서
// pushd 가 여러 개면 사용자별 라우팅이 깨지지만, 현재 callsite 없음 (profile
// 변경 API 미복원) 이라 회귀 위험 없음. guild/profile 복원 시 wdb.GetLast-
// PushdIdByUserId 로 user-routed 변경.
func ChangeProfile(userId cms.FUserId, name string, sessionId uint64) error {
	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FChangeProfile{
		UserId:    userId,
		UserName:  name,
		SessionId: sessionId,
	}
	return request(addr, "/changeProfile", packet, onChangeProfile)
}

// JoinGuildChannel / LeaveGuildChannel — guild_chat.go dormant. 동일 메모.
func JoinGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FJoinGuildChannel{
		UserId:  userId,
		GuildId: guildId,
	}
	return request(addr, "/joinGuildChannel", packet, onJoinGuildChannel)
}

func LeaveGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FLeaveGuildChannel{
		UserId:  userId,
		GuildId: guildId,
	}
	return request(addr, "/leaveGuildChannel", packet, onLeaveGuildChannel)
}

// CheckForbiddenName — global 검증 (사용자 무관) → first live pushd 에 시도하고
// 실패 시 다음 live entry 로 한 번 재시도. Phase A-full 에서 multi-pushd 부하
// 분산을 더 정교화하거나 cache-based 검증으로 대체할 수 있다.
//
// Walking-skeleton: at most 2 attempts.
func CheckForbiddenName(nickname string) error {
	nodes, err := fnListLive("pushd")
	if err != nil {
		return fmt.Errorf("notifier: ListLive pushd: %w", err)
	}
	if len(nodes) == 0 {
		return ErrNoPushdAvailable
	}
	packet := l2p.FCheckForbiddenName{Nickname: nickname}
	var lastErr error
	for i, node := range nodes {
		if i >= 2 {
			break
		}
		if rpcErr := request(node.Addr, "/checkForbiddenName", packet, onForbidden); rpcErr == nil {
			return nil
		} else {
			// onForbidden 이 GErrForbiddenName 을 반환하면 retry 무의미 — 그대로 반환.
			if errors.Is(rpcErr, GErrForbiddenName) {
				return rpcErr
			}
			lastErr = rpcErr
		}
	}
	return lastErr
}

// SendItemBroadcasting — 서버 단위 item 획득 시스템 메시지를 해당 서버의 모든
// 접속 pushd 에 fan-out.
//
// 채널: `system:server:{serverId}` (= `wredis.ChannelSystem(serverId)`).
// pushd 의 FPubSubDispatcher 가 boot time 에 정적 구독 — 메시지 수신 시
// BroadcastSystemMsg(payload) 로 local fanout.
//
// payload format: `getSystemMsgPayload(SystemMsgTypeItem, json)` — 기존 RPC
// path 의 FSystemMsg.Msg field 와 동일한 형식이라 pushd 의 onSystemMsg 핸들러
// 로직과 dispatcher.routeSystem (= BroadcastSystemMsg) 모두 같은 string 을
// 해석한다.
//
// multi-pushd 에서 첫 노드에만 도달하던 RPC pickFirstLivePushd 한계를 해결.
func SendItemBroadcasting(userName string, itemNo cms.FItemNo, itemAmount int,
	serverId cms.FServerId) error {

	msgItem := co.FSystemItemMsg{
		UserName:   userName,
		ItemNo:     itemNo,
		ItemAmount: cms.FI64Id(itemAmount),
		ServerId:   serverId,
	}

	jsonData, err := json.Marshal(msgItem)
	if err != nil {
		return err
	}

	payload := getSystemMsgPayload(cms.SystemMsgTypeItem, string(jsonData))
	return fnPublish(wredis.ChannelSystem(int(serverId)), payload)
}

// SendGmBroadcasting — caller (gm_handler) 미복원 (reference/old_japchae 참조).
// GM broadcast 가 어느 서버 범위인지 (특정 서버 vs all-servers) 는 caller restore
// 시점에 g2l.FSystemGmMsg packet 정의로 확정. 전환 옵션:
//   - per-server: SendItemBroadcasting 처럼 serverId 받아 `system:server:{N}`.
//   - all-servers: 새 `system:all` 채널 도입 후 모든 pushd 가 정적 구독.
//
// 결정 전까지 RPC 경로 유지 (multi-pushd 환경에서 첫 노드만 도달하는 한계 있음 —
// pickFirstLivePushd 의 Warn 가드가 운영자에게 알림).
// FS1: gm_handler.go 복원 시 채널 전략 결정 + Publish 전환.
func SendGmBroadcasting(gmMsg co.FL10NMsg) error {
	jsonData, err := json.Marshal(gmMsg)
	if err != nil {
		return err
	}

	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FSystemMsg{
		Msg: getSystemMsgPayload(cms.SystemMsgTypeGm, string(jsonData)),
	}
	return request(addr, "/systemMsg", packet, onSystemMsg)
}

func getSystemMsgPayload(msgType cms.ESystemMsgType, jsonStr string) string {
	return msgType.String() + ":" + jsonStr
}

// getGameEventPayload builds a game event payload string.
// Format mirrors getSystemMsgPayload: "<EGameEventType>:<JSON>".
func getGameEventPayload(eventType cms.EGameEventType, jsonStr string) string {
	return eventType.String() + ":" + jsonStr
}

// sendToUserPushd — per-user push (개인 시스템 메시지 / 게임 이벤트) 를 그 유저가
// 접속한 pushd 로 직접 RPC. japchae 방식: 펍섭 채널 키에 userId 를 넣지 않고,
// owning pushd (user_id → last_pushd_id) 로 RPC 하면 pushd 가 in-memory
// userId→session 맵으로 전달한다 (per-user 펍섭 구독 O(유저) 회피).
//
// best-effort: 유저가 등록된 pushd 가 없거나(offline) addr/RPC 실패 시 메시지 drop
// + return nil (offline 유저용 buffering 없음 — 기존 펍섭 경로와 동일 의미). caller
// 가 retry 정책 결정할 필요 없음.
func sendToUserPushd(userId cms.FUserId, path, payload string) error {
	pushdNodeId, err := fnGetUserLastPushdIdByUserId(userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil // user row 없음 — offline 과 동등.
		}
		zapper.Warn("sendToUserPushd: GetUserLastPushdIdByUserId failed (best-effort skip)",
			"UserId", int(userId), "Path", path, "Error", err)
		return nil
	}
	if pushdNodeId == 0 {
		return nil // 등록된 pushd 없음 (offline) — drop.
	}
	addr, ok := resolvePushdAddrByNodeId(pushdNodeId)
	if !ok {
		// pushd dead — realmd cleanup 이 last_pushd_id 정리. 메시지 drop.
		zapper.Warn("sendToUserPushd: pushd addr unresolved (offline/dead, drop)",
			"UserId", int(userId), "PushdNodeId", pushdNodeId, "Path", path)
		return nil
	}
	packet := l2p.FPersonalMsg{UserId: userId, Msg: payload}
	if err := request(addr, path, packet, onPersonalMsg); err != nil {
		zapper.Warn("sendToUserPushd: RPC failed (best-effort)",
			"UserId", int(userId), "PushdNodeId", pushdNodeId, "Path", path, "Error", err)
		return nil
	}
	return nil
}

// SendAssumeGuildMaster — 길드 마스터 위임 시 신규 마스터에게 보내는 개인 시스템
// 메시지. 그 유저가 접속한 pushd 로 `/personalMsg` RPC (sendToUserPushd) → pushd 의
// BroadcastPersonalSystemMsg 로 전달. caller (guild_status) 미복원.
func SendAssumeGuildMaster(userId, oldMasterId cms.FUserId, oldMasterName string) error {
	msgAssume := co.FAssumeGuildMasterMsg{
		OldMasterId:   oldMasterId,
		OldMasterName: oldMasterName,
	}
	jsonData, err := json.Marshal(msgAssume)
	if err != nil {
		return err
	}
	payload := getSystemMsgPayload(cms.SystemMsgTypeAssumeGuildMaster, string(jsonData))
	return sendToUserPushd(userId, "/personalMsg", payload)
}

// SendNewMailNotification — 새 메일 도착 시 사용자에게 보내는 game event 알림. 그
// 유저가 접속한 pushd 로 `/gameEvent` RPC (sendToUserPushd) → pushd 의
// BroadcastPersonalGameEvent (SystemMsg 와 분리된 game 이벤트 경로) 로 전달.
func SendNewMailNotification(userId cms.FUserId, mailCount int32) error {
	msg := co.FNewMailMsg{MailCount: mailCount}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeNewMail, string(jsonData))
	return sendToUserPushd(userId, "/gameEvent", payload)
}

// SendNewFriendRequestNotification — 새 친구 요청을 받은 대상 유저(수신자)에게 보내는 game event.
// SendNewMailNotification 과 동일 경로: 수신자가 접속한 pushd 로 `/gameEvent` RPC (sendToUserPushd) →
// pushd 의 BroadcastPersonalGameEvent. 접속 중이면 클라의 FriendStore 가 NewFriendRequest 를 받고
// friend/list 를 재요청해 친구 red-dot 을 갱신한다(NewMail red-dot 과 동일 메커니즘). 요청 red-dot 은
// 이벤트 타입만 필요하고 payload 는 소비하지 않으므로 co 메시지 struct 없이 빈 JSON 을 싣는다(NewMail
// 의 MailCount 를 클라가 무시하는 것과 동일). best-effort — sendToUserPushd 가 offline/실패를 조용히
// drop 하고 nil 을 반환하므로 push 실패가 요청 트랜잭션을 되돌리지 않는다. pushd 는 Steam(localbackend)
// 제외 기능이라 online 전용.
func SendNewFriendRequestNotification(targetUserId cms.FUserId) error {
	payload := getGameEventPayload(cms.GameEventTypeNewFriendRequest, "{}")
	return sendToUserPushd(targetUserId, "/gameEvent", payload)
}

// SendFriendHelpedNotification — 친구 도움(friend_helpFacility) 성공 후 도움을 받은 시설 소유자
// (friendUserId) 본인에게 발송하는 game event. 접속 중이면 클라가 해당 facility 의 가속 만료(expire)
// 시각을 즉시 반영해 ETA 를 갱신한다. best-effort — sendToUserPushd 가 오프라인/실패를 조용히 drop 하고
// 항상 nil 을 반환하므로 push 실패가 help 트랜잭션을 되돌리지 않는다.
//
// localbackend-excluded: pushd 는 Steam(localbackend) 빌드 제외 기능이라 twin 이 없다(온라인 전용) —
// 나머지 notifier 함수들처럼 SERVER-PARITY 앵커를 두지 않는다.
func SendFriendHelpedNotification(friendUserId cms.FUserId, facilityId cms.FFacilityId, expireUnixSec int64) error {
	msg := co.FFriendHelpedMsg{FacilityId: facilityId, ExpireUnixSec: expireUnixSec}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeFriendHelped, string(jsonData))
	return sendToUserPushd(friendUserId, "/gameEvent", payload)
}

// SendGuildApplicationNotification — N1. guild_join(승인제) 신청 시 대상 길드의
// 모든 매니저(마스터+부마스터)에게 발송. 매니저 목록은 caller(guild_join 핸들러)가
// 이미 로드한 guild_members 에서 넘겨준다 — 여기서는 다시 조회하지 않는다.
// 매니저 중 오프라인인 사람은 sendToUserPushd 의 best-effort drop 으로 조용히
// 스킵된다 (전체 실패 처리하지 않음).
func SendGuildApplicationNotification(managerIds []cms.FUserId, guildId cms.FGuildId, applicantId cms.FUserId) error {
	msg := co.FGuildApplicationMsg{GuildId: guildId, ApplicantId: applicantId}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildApplication, string(jsonData))
	for _, managerId := range managerIds {
		// best-effort per recipient: 한 매니저 발송 실패가 나머지 매니저 발송을 막지 않는다.
		_ = sendToUserPushd(managerId, "/gameEvent", payload)
	}
	return nil
}

// SendGuildApprovedNotification — N2. guild_approve 로 승인된 신청자 본인에게 발송.
func SendGuildApprovedNotification(userId cms.FUserId, guildId cms.FGuildId) error {
	msg := co.FGuildApprovedMsg{GuildId: guildId}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildApproved, string(jsonData))
	return sendToUserPushd(userId, "/gameEvent", payload)
}

// SendGuildRejectedNotification — N3. guild_reject 로 거절된 신청자 본인에게 발송.
func SendGuildRejectedNotification(userId cms.FUserId, guildId cms.FGuildId) error {
	msg := co.FGuildRejectedMsg{GuildId: guildId}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildRejected, string(jsonData))
	return sendToUserPushd(userId, "/gameEvent", payload)
}

// SendGuildKickedNotification — N4. guild_kick 으로 추방된 대상 본인에게 발송.
func SendGuildKickedNotification(userId cms.FUserId, guildId cms.FGuildId) error {
	msg := co.FGuildKickedMsg{GuildId: guildId}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildKicked, string(jsonData))
	return sendToUserPushd(userId, "/gameEvent", payload)
}

// SendGuildMasterChangedNotification — N5. guild_transfer_master 로 위임된 신규
// 마스터 본인에게만 발송 (D-3 / §9.7: 구 마스터에게는 미발송, recipient = new master only).
func SendGuildMasterChangedNotification(newMasterId cms.FUserId, guildId cms.FGuildId, oldMasterId cms.FUserId) error {
	msg := co.FGuildMasterChangedMsg{GuildId: guildId, OldMasterId: oldMasterId}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildMasterChanged, string(jsonData))
	return sendToUserPushd(newMasterId, "/gameEvent", payload)
}

// SendGuildRoleChangedNotification — N6. guild_appoint_vice / guild_remove_vice 모두
// 이 함수를 재사용 — role 변경 대상 본인에게 발송 (부마스터 임명과 해임 둘 다 N6).
func SendGuildRoleChangedNotification(userId cms.FUserId, guildId cms.FGuildId, newRole cms.EGuildRole) error {
	msg := co.FGuildRoleChangedMsg{GuildId: guildId, NewRole: newRole}
	jsonData, err := json.Marshal(msg)
	if err != nil {
		return err
	}
	payload := getGameEventPayload(cms.GameEventTypeGuildRoleChanged, string(jsonData))
	return sendToUserPushd(userId, "/gameEvent", payload)
}
