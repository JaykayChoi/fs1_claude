package mail

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides
// handleStatus lazy-loads the user's mailbox and returns all active mails.
// First call triggers DB load + pending mail resolution; subsequent calls
// return cached mailbox from FStore. This is the only mail API that does
// NOT require Mailbox to be pre-loaded (it IS the loader).
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	mailbox, err := wmail.EnsureMailbox(s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailLoadFailed, err)
		return
	}

	out := &l2c.FMailStatus{
		Mails: wmail.ToProtoMails(mailbox),
	}

	c.JSON(http.StatusOK, out)
}
