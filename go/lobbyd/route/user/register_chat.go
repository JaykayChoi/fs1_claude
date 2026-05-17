package user

import (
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

	"github.com/gin-gonic/gin"
)

// handleRegisterChat — 클라 로그인 직후 한 번 호출됨. pushd에 세션을 등록하여
// 이후 PushClient.ReqFetch가 메시지를 받을 수 있게 한다.
//
// Phase G2 의 흐름 (compensation rollback 포함):
//  1. 닉네임 미설정이면 거절 (pushd 사용자 표시명이 nickname이라 필수).
//  2. 길드 ID는 본 이터레이션 범위에서 cms.GuildIdInvalid 고정.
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
// FS1: 레거시 6번째 인자(ChatProfileImageNo) 는 현 FS1 에서 cms.FChatProfileImageNo
// 미생성이라 제거. 복원 시 session.go:359-366 주석 풀고 여기 호출에 인자 추가.
// FS1: s.Store().User.UserGuild.GuildId 캐시 라인은 guild 패키지 dormant + UserGuild
// 포인터 nil 가능성으로 주석. guild 복원 시 함께 풀 것.
func handleRegisterChat(c *gin.Context) {
	packet := &c2l.FRegisterChat{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	_ = packet // marker 패킷이라 본문 없음. 향후 필드 추가 시 사용.

	s := session.Default(c)

	if len(s.Store().User.Name) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	// FS1: guild 패키지 dormant. globalChannel only 범위라 GuildIdInvalid 고정.
	guildId := cms.GuildIdInvalid

	if !gconf.IsPushdEnabled {
		c.JSON(http.StatusOK, &l2c.FRegisterChat{})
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
		if rbErr := notifier.UnregisterUserDirect(pushdNodeId, s.NumId()); rbErr != nil {
			zapper.Error("Pushd direct rollback also failed; orphan bounded by idle timeout",
				"PushdNodeId", pushdNodeId, "SessionId", s.NumId(), "Error", rbErr)
		}
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FRegisterChat{})
}

// pickPushdForUser 가 user 에게 할당할 pushd nodeId 를 결정.
//
// 정책:
//   - existing last_pushd_id 가 있고 그 노드가 fresh live → 재사용 (sticky).
//   - 그 외 → live entries 중 첫 entry 선택 (walking-skeleton P2C ≈ first-pick).
//     Phase A-full 에서 least-CCU 또는 weighted random 으로 강화.
//
// "Sticky reuse" 의 이유: 같은 user 가 짧은 시간 내 재로그인할 때 다른 pushd 로
// 자꾸 옮겨가면 cache locality 손실 + 메시지 정합성 (publish ordering) 위협.
// fresh-live 가 보장되면 같은 노드 유지가 안전.
func pickPushdForUser(accountId cms.FAccountId, serverId cms.FServerId) (int, error) {
	if existingId, _ := fnGetUserLastPushdIdForPick(accountId, serverId); existingId != 0 {
		if _, ok, _ := fnGetNodeInfoForPick("pushd", existingId); ok {
			return existingId, nil
		}
	}
	nodes, err := fnListLiveForPick("pushd")
	if err != nil {
		return 0, err
	}
	if len(nodes) == 0 {
		return 0, notifier.ErrNoPushdAvailable
	}
	return nodes[0].NodeId, nil
}

// 테스트 seam — register_chat.go 내부의 pickPushdForUser 가 사용하는 외부 호출.
// 운영에서는 실제 구현에 binding; 테스트는 fake 주입.
var (
	fnGetUserLastPushdIdForPick = wdb.GetUserLastPushdId
	fnGetNodeInfoForPick        = wredis.GetNodeInfo
	fnListLiveForPick           = wredis.ListLive
)
