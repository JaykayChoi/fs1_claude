package user

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleRegisterChat — 클라 로그인 직후 한 번 호출됨. pushd에 세션을 등록하여
// 이후 PushClient.ReqFetch가 메시지를 받을 수 있게 한다.
//
// Phase G2 의 흐름 (compensation rollback 포함):
//  1. 닉네임 미설정이면 거절 (pushd 사용자 표시명이 nickname이라 필수).
//  2. 길드 ID는 wdb.LoadGuildByUser 로 호출자의 현재 길드를 조회해 넘긴다 — pushd handleRegister 가
//     GuildId != GuildIdInvalid 일 때 세션을 chat:guild:{gid} 에 구독시킨다 (로그인 시 자동 구독).
//  3. existing last_pushd_id 가 fresh live 면 재사용, 아니면 P2C pick (walking-
//     skeleton: 첫 live entry). 0/dead 노드는 새로 선택.
//  4. notifier.RegisterUser(... pushdNodeId) 호출 — pushd 에 세션 생성.
//  5. wdb.SetUserLastPushdId 로 ownership 을 DB 에 기록. *RegisterUser 성공 후에야*
//     write — 실패하면 pushd 에 orphan FPushSession 이 남는데, compensation
//     rollback 으로 즉시 정리한다 (UnregisterUserDirect).
//  6. 응답 반환.
//
// 실패 시 user-visible 에러로 변환되며, client (ε) 가 status/login 재진입 시
// CAS 가 자기 자신 nodeId 를 재claim 하므로 idempotent.
//
// FS1: 레거시 6번째 인자(ChatProfileImageNo) 는 cms.FChatProfileImageNo 미생성이라 제거.
func handleRegisterChat(c *gin.Context) {
	packet := &c2l.FRegisterChat{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	_ = packet // marker 패킷이라 본문 없음. 향후 필드 추가 시 사용.

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if len(s.Store().User.Name) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	// 호출자의 현재 길드를 조회해 pushd 가 로그인 시 chat:guild:{gid} 를 구독하도록 실제 id 를 넘긴다.
	// transient DB 에러로 로그인(=chat 등록) 자체를 실패시키지 않는다 — Warn 후 Invalid 로 진행
	// (길드 채널 미구독). guild 미가입이면 (nil) 그대로 Invalid.
	guildId := cms.GuildIdInvalid
	if g, err := wdb.LoadGuildByUser(s.UserId()); err != nil {
		zapper.Warn("handleRegisterChat: LoadGuildByUser failed — registering without guild channel",
			"UserId", int(s.UserId()), "Error", err)
	} else if g != nil {
		guildId = g.GuildId
	}

	if !gconf.IsPushdEnabled {
		// pushd 비활성화 — 빈 PushdUrl. 클라가 chat 기능 disabled 인지 알 수 있음.
		// 명시 literal 로 작성 — 향후 FRegisterChat 에 필드 추가 시 양쪽 분기 일치.
		c.JSON(http.StatusOK, &l2c.FRegisterChat{PushdUrl: ""})
		return
	}

	// Step 1-3: pushd 선택.
	pushdNodeId, err := pickPushdForUser(s.AccountId(), s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
		return
	}

	// Step 4: pushd 에 RegisterUser RPC. 성공 후 DB write 순서가 Phase G2 (Architect F3)
	// 의 핵심 — 실패 시 DB rollback 이 단순해진다 (no DB row to clear).
	if err := notifier.RegisterUser(s.UserId(), s.Nickname(), s.NumId(),
		&s.Store().User.RegServer, guildId, pushdNodeId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
		return
	}

	// Step 5: DB write. 실패 시 compensation rollback — UnregisterUserDirect 로
	// pushd 의 orphan FPushSession 정리. DB-routed UnregisterUser 를 쓰면 안 되는
	// 이유: last_pushd_id 가 아직 write 실패 상태라 lookup 결과가 0/stale.
	if err := wdb.SetUserLastPushdId(s.AccountId(), s.ServerId(), pushdNodeId); err != nil {
		zapper.Error("SetUserLastPushdId failed — rolling back pushd registration",
			"AccountId", int(s.AccountId()), "ServerId", int(s.ServerId()),
			"PushdNodeId", pushdNodeId, "Error", err)
		// Rollback: pushd 에 /unregister 직접 호출 (retry 1회 + 50ms backoff).
		rollbackPushdWithRetry(pushdNodeId, s.NumId())
		rtutil.JsonSerrWithError(c, serr.CodeChatRegisterFailed, err)
		return
	}

	// Step 6 (AC #25): client 에게 chat-facing pushd URL 응답.
	// notifier 가 쓰는 "pushd-notify" 와 다른 service type ("pushd" = chat addr,
	// default :9022) 조회 — internal RPC 포트와 client long-poll 포트는 서로
	// 다른 service. 미해결 시 빈 문자열 (클라가 fallback 처리).
	c.JSON(http.StatusOK, &l2c.FRegisterChat{
		PushdUrl: resolveChatUrl(pushdNodeId),
	})
}

// resolveChatUrl 가 pushdNodeId → client-facing chat URL.
//
// PushdUrl="" 반환의 의미는 세 가지로 collapsed 됨:
//   1. pushdNodeId == 0 — caller 의 defensive 경로 (정상 흐름에서는 안 옴)
//   2. wredis.GetNodeInfo 의 ok=false — 노드가 dead 또는 registry 에 없음
//   3. wredis.GetNodeInfo 의 err != nil — Redis 자체 장애
//
// 운영자 시각: #3 만이 알람 대상이라 zapper.Warn 분기 — #1/#2 는 정상 흐름의
// 일부. 클라는 빈 PushdUrl 을 "chat 잠시 미사용 가능" 의미로 해석해야 한다
// (현재 클라 spec 명시는 별도 작업 — SESSION_TODO MEDIUM #1).
//
// 단위 테스트 가능: fnGetNodeInfoForPick test seam 을 그대로 사용.
func resolveChatUrl(pushdNodeId int) string {
	if pushdNodeId == 0 {
		return ""
	}
	info, ok, err := fnGetNodeInfoForPick(wredis.ServiceTypePushd, pushdNodeId)
	if err != nil {
		zapper.Warn("resolveChatUrl: GetNodeInfo failed (Redis issue, returning empty PushdUrl)",
			"PushdNodeId", pushdNodeId, "Error", err)
		return ""
	}
	if !ok {
		return ""
	}
	return "http://" + info.Addr
}

// pickPushdForUser 가 user 에게 할당할 pushd nodeId 를 결정.
//
// 정책:
//   - existing last_pushd_id 가 있고 그 노드가 fresh live → 재사용 (sticky).
//   - 그 외 → live entries 중 Power-of-Two-Choices (lower ccu 승) 로 선택.
//
// "Sticky reuse" 의 이유: 같은 user 가 짧은 시간 내 재로그인할 때 다른 pushd 로
// 자꾸 옮겨가면 cache locality 손실 + 메시지 정합성 (publish ordering) 위협.
// fresh-live 가 보장되면 같은 노드 유지가 안전.
//
// Phase E2: 새 노드 할당 시 first-pick → P2C 로 강화. multi-pushd 부하 평탄화.
func pickPushdForUser(accountId cms.FAccountId, serverId cms.FServerId) (int, error) {
	existingId, getErr := fnGetUserLastPushdIdForPick(accountId, serverId)
	if getErr != nil && !errors.Is(getErr, sql.ErrNoRows) {
		// transient DB error — fragile silent fall-through 회피. Warn 로 surface
		// 후 fresh pick 으로 진행 (best-effort: 새로 할당).
		zapper.Warn("pickPushdForUser: GetUserLastPushdId transient error — fresh pick",
			"AccountId", int(accountId), "ServerId", int(serverId), "Error", getErr)
	}
	if existingId != 0 {
		// `wredis.IsLive` 의 fail-safe-as-alive 정책과 일관성 — Redis 장애 시
		// "모르면 alive 취급" 으로 sticky 노드 유지. err 무시하면 ok=false 가 dead
		// 와 분리되지 않아 healthy node 에서 migrate 되는 회귀.
		_, ok, infoErr := fnGetNodeInfoForPick(wredis.ServiceTypePushd, existingId)
		if infoErr != nil {
			zapper.Warn("pickPushdForUser: GetNodeInfo transient error — fail-safe-as-alive (sticky)",
				"AccountId", int(accountId), "ServerId", int(serverId),
				"ExistingPushdId", existingId, "Error", infoErr)
			return existingId, nil
		}
		if ok {
			return existingId, nil
		}
	}
	nodes, err := fnListLiveForPick(wredis.ServiceTypePushd)
	if err != nil {
		return 0, err
	}
	if len(nodes) == 0 {
		return 0, notifier.ErrNoPushdAvailable
	}
	return wredis.PickP2C(nodes, fnP2CIntnForPick).NodeId, nil
}

// rollbackPushdWithRetry — pushd direct unregister 의 rollback. 첫 시도 실패 시
// transient (네트워크 blip) 일 수 있어 단발 retry — orphan window 단축. 둘 다
// 실패해도 pushd idle timeout (Phase D5, 5분) 이 bounded fallback.
//
// 시도 사이 짧은 backoff — instant retry 는 같은 blip 에 다시 걸려 의미 없음.
// 50ms 는 TCP reset / 짧은 GC pause 회피 + rollback 흐름 latency 미세.
//
// 단위 테스트는 `fnUnregisterUserDirect` / `fnRollbackBackoff` seam 으로 검증.
func rollbackPushdWithRetry(pushdNodeId int, sessionId uint64) {
	var rbErr error
	for attempt := 1; attempt <= 2; attempt++ {
		if rbErr = fnUnregisterUserDirect(pushdNodeId, sessionId); rbErr == nil {
			break
		}
		if attempt == 1 {
			zapper.Warn("Pushd direct rollback failed — retrying once after backoff",
				"PushdNodeId", pushdNodeId, "SessionId", sessionId, "Error", rbErr)
			time.Sleep(fnRollbackBackoff)
		}
	}
	if rbErr != nil {
		zapper.Error("Pushd direct rollback failed after retry — orphan bounded by idle timeout",
			"PushdNodeId", pushdNodeId, "SessionId", sessionId,
			"Attempts", 2, "Error", rbErr)
	}
}

// 테스트 seam — register_chat.go 내부의 pickPushdForUser / rollbackPushdWithRetry
// 가 사용하는 외부 호출. 운영에서는 실제 구현에 binding; 테스트는 fake 주입.
var (
	fnGetUserLastPushdIdForPick = wdb.GetUserLastPushdId
	fnGetNodeInfoForPick        = wredis.GetNodeInfo
	fnListLiveForPick           = wredis.ListLive
	// fnP2CIntnForPick — Phase E2 P2C random source. nil = wredis.PickP2C 기본.
	// 테스트가 deterministic intn 주입.
	fnP2CIntnForPick func(int) int
	// fnUnregisterUserDirect — rollback 시 호출. 단위 테스트가 first-fail / both-
	// fail 시나리오 fake 주입.
	fnUnregisterUserDirect = notifier.UnregisterUserDirect
	// fnRollbackBackoff — 시도 사이 sleep 간격. 단위 테스트가 0 으로 줄여 빠르게.
	fnRollbackBackoff = 50 * time.Millisecond
)
