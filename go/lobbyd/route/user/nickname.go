package user

import (
	"errors"
	"fs1/common/dbe"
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

func handleRegisterNickname(c *gin.Context) {
	packet := &c2l.FRegisterNickname{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	nickname := packet.Nickname

	// FS1: world.IsValidName 미구현 — 기본 길이 체크로 대체
	if len(nickname) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(nickname)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeNicknameForbidden)
			return
		}
	}

	s := session.Default(c)

	// NOTE: registerNickname is part of the login/onboarding flow — the client
	// (and the test bot's prepareDevToPlay / harness boot) calls it BEFORE the
	// status sweep, so the store is intentionally NOT yet complete here. It is
	// therefore EXEMPT from ValidateStoreComplete (gating it would reject every
	// fresh registration with incomplete-store and break bot boot).

	if len(s.Store().User.Name) != 0 {
		rtutil.JsonSerr(c, serr.CodeAlreadyHaveNickname)
		return
	}

	err := wdb.RegisterNickname(s.UserId(), nickname)
	if err != nil {
		if dbe.IsUniqueViolationMySQL(err) {
			rtutil.JsonSerrWithError(c, serr.CodeDuplicateNickname, err)
		} else {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		}
		return
	}

	s.Store().User.Name = nickname
	s.Store().User.NameChangeCount = 1

	out := &l2c.FRegisterNickname{
		Nickname:            nickname,
		NicknameChangeCount: int32(s.Store().User.NameChangeCount),
	}

	c.JSON(http.StatusOK, out)
}

// FS1: handleChangeNickname 미구현 (social/lookup, social/ranking, world.IsValidName 의존)
