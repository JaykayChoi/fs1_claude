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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalUserBackend.cs#LocalUserBackend — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): localbackend LocalUserBackend drops this handler's
// DuplicateNickname (unique-violation) branch and the forbidden-name / pushd branch, and writes
// users.character_name instead of the nicknames table — all single-player-meaningless. Auto-nickname
// IS mirrored: localbackend seeds users.character_name with a "Port"+5char auto-nickname at New-Game
// (LocalSaveDatabase.GenAutoNickname, the createNicknameAuto/genNickname mirror), so this handler
// likewise always rejects AlreadyHaveNickname for a fresh user — the genNicknameAuto-ON behavior.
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
