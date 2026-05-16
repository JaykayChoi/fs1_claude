package user

import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleRegisterChat — 클라 로그인 직후 한 번 호출됨. pushd에 세션을 등록하여
// 이후 PushClient.ReqFetch가 메시지를 받을 수 있게 한다.
//
// 흐름:
//  1. 닉네임 미설정이면 거절 (pushd 사용자 표시명이 nickname이라 필수).
//  2. 길드 ID는 본 이터레이션 범위에서 cms.GuildIdInvalid 고정.
//     이유: fs1/lobbyd/social/guild 패키지 본문 전체가 현재 /* */ 로 dormant (legacy japchae 미포팅).
//     길드 채널 자동 가입은 본 작업 (Spec Round 2: globalChannel only) 범위 외이므로 안전.
//     guild 패키지 복원 시 guild.GetGuildIdByUser(s.UserId()) 로 복귀.
//  3. gconf.IsPushdEnabled=true 일 때만 lobbyd→pushd RPC (notifier.RegisterUser).
//     false면 라우트는 성공 반환하지만 실제 pushd 등록은 스킵 — 클라는 fetch 호출 시 401/없는 세션을 받게 됨.
//  4. session.go:594-597 logout 경로에서 이미 notifier.UnregisterUser가 wired되어 있어 짝이 맞는다.
//
// FS1: 레거시 6번째 인자(ChatProfileImageNo)는 현 FS1에서 cms.FChatProfileImageNo가 미생성이라 제거.
// 복원 시 session.go:359-366 주석 풀고 여기 호출도 6-arg로 되돌릴 것.
// FS1: s.Store().User.UserGuild.GuildId 캐시 라인은 guild 패키지 dormant + UserGuild 포인터 nil 가능성으로 주석.
// guild 복원 시 함께 풀 것.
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
	// FS1: s.Store().User.UserGuild.GuildId = guildId  // UserGuild 포인터 nil 가능 + guild 복원 시 함께 풀 것

	if gconf.IsPushdEnabled {
		// notifier.RegisterUser(userId, name, sessionId uint64, regServer, guildId) — 5-arg.
		// sessionId는 s.NumId() (session.FSession.id를 그대로 노출). session.go:595에서
		// notifier.UnregisterUser(this.id)가 사용하는 동일한 식별자.
		if err := notifier.RegisterUser(s.UserId(), s.Nickname(), s.NumId(),
			&s.Store().User.RegServer, guildId); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
			return
		}
	}

	out := &l2c.FRegisterChat{}

	c.JSON(http.StatusOK, out)
}
