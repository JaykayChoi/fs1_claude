package user

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalPrologueBackend.cs#LocalPrologueBackend — change both sides
// handlePrologueCompleted marks the prologue cutscene as watched
// (users.is_prologue_seen = 1). IDEMPOTENT: the client fires this fire-and-forget at
// the cutscene's end, and a lost response makes it retry on the next login, so a
// second call must be a cheap no-op OK — the short-circuit reads the in-memory store
// value this same handler writes (s.Store().User.IsPrologueSeen, the field
// session.onLogin copies from wdb at login).
//
// Flow: parse (empty packet) -> session -> already-seen short-circuit -> DB update
// -> memory update -> respond (the route/mail/mail_read.go write-API shape).
func handlePrologueCompleted(c *gin.Context) {
	packet := &c2l.FPrologueCompleted{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	out := &l2c.FPrologueCompleted{}

	// Already seen — idempotent no-op (a replayed completion call must not error or
	// touch the DB again).
	if s.IsPrologueSeen() {
		c.JSON(http.StatusOK, out)
		return
	}

	// DB first, then memory (API flow steps 4-5): a DB failure leaves memory
	// unchanged, so the flag stays 0 and the prologue simply replays next login —
	// the designed at-least-once behavior, not an error state to recover.
	if err := wdb.UpdateUserIsPrologueSeen(s.UserId(), true); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUserSaveFailed, err)
		return
	}

	s.Store().User.IsPrologueSeen = true

	c.JSON(http.StatusOK, out)
}
