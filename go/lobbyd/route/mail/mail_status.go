package mail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	myMailbox := s.Store().Mailbox

	// no need to get empty JSON
	if myMailbox == nil {
		var err error
		s.Store().Mailbox, err = wmail.LoadMailbox(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myMailbox = s.Store().Mailbox
	}

	dbMails, moreMailsAvailable := wmail.PrepareSystemMails(s.UserId(), myMailbox)

	if _, err := wdb.SendSystemMails(s.UserId(), dbMails); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	for _, dbMail := range dbMails {
		wmail.ApplyToMailbox(myMailbox, dbMail)
	}
	myMailbox.MoreMailsAvailable = moreMailsAvailable

	out := &l2c.FMailStatus{
		Mails:              wmail.ToProtoMails(myMailbox),
		MoreMailsAvailable: myMailbox.MoreMailsAvailable,
	}

	c.JSON(http.StatusOK, out)
}
*/
