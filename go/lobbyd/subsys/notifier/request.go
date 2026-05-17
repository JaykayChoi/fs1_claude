package notifier

import (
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
	ErrPushdUnavailable  = errors.New("notifier: pushd unavailable (not in registry)")
	ErrNoPushdAvailable  = errors.New("notifier: no live pushd in registry")
)

// 테스트 seam — wdb/wredis 호출을 package var 로 추출.
// 운영 환경에서는 실제 구현에 binding; 테스트는 fake 주입.
var (
	fnGetNodeInfo                 = wredis.GetNodeInfo
	fnListLive                    = wredis.ListLive
	fnGetUserLastPushdId          = wdb.GetUserLastPushdId
	fnClearUserLastPushdIdIfOwner = wdb.ClearUserLastPushdIdIfOwner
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

// RegisterUser — Phase G G2 의 register_chat 핸들러가 P2C 선택한 pushdNodeId 를
// 전달. notifier 는 addr 변환 후 RPC. 성공/실패는 caller 가 처리하고, 성공 시
// 후속으로 wdb.SetUserLastPushdId 가 호출되어 ownership 이 DB 에 기록된다.
//
// Pre-G state 는 5-arg (pushdNodeId 없음, gconf.PushdBindAddr 사용). G1 의
// signature breaking change.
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

// UnregisterUser — graceful logout 경로. DB 의 users.last_pushd_id 로 user 가
// 어느 pushd 에 등록돼 있었는지 확인 → 그 pushd 에 /unregister RPC → 성공 시 DB
// last_pushd_id 0 으로 reset.
//
// 실패 모드:
//   - DB lookup err / pushdNodeId=0: 등록 자체가 없음. no-op + nil.
//   - addr resolution fail: pushd 가 down 또는 evicted. realmd 가 ClearLast-
//     PushdIdForNode 로 일괄 정리하므로 best-effort DB clear 후 nil.
//   - request fail: RPC 자체 실패. DB clear 하지 않음 (caller 가 retry / 운영
//     모니터로 인지).
//
// G2 의 compensation rollback 에서는 UnregisterUserDirect 를 써야 한다 — DB 에
// 아직 last_pushd_id 가 쓰여있지 않은 (RegisterUser 성공 후 SetUserLastPushdId
// 실패) 상황을 정상 처리 못 하기 때문.
func UnregisterUser(accountId cms.FAccountId, serverId cms.FServerId, sessionId uint64) error {
	pushdNodeId, err := fnGetUserLastPushdId(accountId, serverId)
	if err != nil {
		// errors.Is(err, sql.ErrNoRows) 등 — 결국 "등록 안 됨" 으로 취급.
		zapper.Warn("UnregisterUser: GetUserLastPushdId failed",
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
// pushd 가 여러 개면 사용자별 라우팅이 깨지지만, 현재 callsite (route/user/
// profile.go) 가 dormant 라 회귀 위험 없음. guild/profile 복원 시 wdb.GetLast-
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

// SendItemBroadcasting / SendGmBroadcasting / SendAssumeGuildMaster —
// Walking-skeleton: first live pushd 에 RPC. Phase A-full 에서 Pub/Sub 으로
// 변환 (서버별 broadcast 채널 + per-user channel). 그 전까지는 단일 pushd 운영
// 또는 multi-pushd 에서 (의도하지 않은) 첫 노드에만 broadcast 되는 한계를 감수.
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

	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FSystemMsg{
		Msg: getSystemMsgPayload(cms.SystemMsgTypeItem, string(jsonData)),
	}
	return request(addr, "/systemMsg", packet, onSystemMsg)
}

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

// FS1: BattleField CMS 미구현으로 주석 처리
// func SendLostBattleField(userId cms.FUserId, zoneNo cms.FBattlefieldZoneNo) error { ... }

func SendAssumeGuildMaster(userId, oldMasterId cms.FUserId, oldMasterName string) error {

	msgAssume := co.FAssumeGuildMasterMsg{
		OldMasterId:   oldMasterId,
		OldMasterName: oldMasterName,
	}

	jsonData, err := json.Marshal(msgAssume)
	if err != nil {
		return err
	}

	addr, _, err := pickFirstLivePushd()
	if err != nil {
		return err
	}
	packet := l2p.FPersonalMsg{
		UserId: userId,
		Msg:    getSystemMsgPayload(cms.SystemMsgTypeAssumeGuildMaster, string(jsonData)),
	}
	return request(addr, "/personalMsg", packet, onSystemMsg)
}
