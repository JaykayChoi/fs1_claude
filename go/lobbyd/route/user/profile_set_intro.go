// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalUserBackend.cs#SetProfileIntroAsync — change both sides
package user

import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"unicode/utf8"

	"github.com/gin-gonic/gin"
)

// handleProfileSetIntro sets the user's one-line intro (자기소개). Post-login mutation,
// so it is gated on ValidateStoreComplete like every other post-login write. The profile
// lives on the user's OWN data (nicknames row), so this is a User-domain mutation writing
// ONLY nicknames.intro — a single-table write, no multi-table tx, no lock-order concern.
//
// Length is validated by RUNE count (utf8.RuneCountInString), not bytes, so a multibyte
// (Korean/emoji) intro is capped at cms.ProfileIntroMaxLength CHARACTERS the way the
// player sees it — not fewer because each char takes multiple bytes. An empty intro is
// allowed (clearing the intro).
//
// Flow (GO_RULE API Coding Flow): parse packet → session/store validate → rune-length
// gate → forbidden-name gate (pushd) → single DB UPDATE → memory mirror → respond.
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
func handleProfileSetIntro(c *gin.Context) {
	packet := &c2l.FProfileSetIntro{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	intro := packet.Intro

	// Rune (not byte) length cap — too long is a routine rejection (specific handle:toast
	// code, NEVER invalid_state). Empty is allowed (clearing the intro).
	if utf8.RuneCountInString(intro) > int(cms.ProfileIntroMaxLength) {
		rtutil.JsonSerr(c, serr.CodeProfileIntroTooLong)
		return
	}

	// Forbidden-name gate mirrors registerNickname: only when pushd is enabled, and only
	// for a non-empty intro (clearing is always allowed). A forbidden intro is a routine
	// rejection with its own toast code.
	if gconf.IsPushdEnabled && len(intro) != 0 {
		err := notifier.CheckForbiddenName(intro)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeProfileIntroForbidden)
			return
		}
	}

	if err := wdb.SaveProfileIntro(s.UserId(), intro); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUserSaveFailed, err)
		return
	}

	// Save to memory ONLY after tx success (GO_RULE step 5): mirror the persisted intro
	// into the store so a subsequent read/edit in this session sees the fresh value.
	s.Store().User.Intro = intro

	out := &l2c.FProfileSetIntro{
		Intro: intro,
	}
	c.JSON(http.StatusOK, out)
}
