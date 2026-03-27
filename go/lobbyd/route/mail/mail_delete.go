package mail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleDelete(c *gin.Context) {
	packet := &c2l.FMailDelete{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateMailInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	myMailbox := s.Store().Mailbox
	mailIds := make([]cms.FMailId, 0, cms.MailboxSize)

	for elem := myMailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value
		if mail.State == cms.MailStateRewarded {
			mailIds = append(mailIds, mail.MailId)
		}
	}

	if len(mailIds) > 0 {
		curTime := time.Now()
		if _, err := wdb.DeleteMails(s.UserId(), curTime); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}

		for _, mailId := range mailIds {
			mail, _ := myMailbox.Mails.Get(mailId)
			mail.State = cms.MailStateDeleted
			mail.DeletedTime = curTime
		}
		activeMailCnt := wmail.GetActiveMailCnt(myMailbox)
		myMailbox.MoreMailsAvailable = activeMailCnt > cms.MailboxSize
	}

	out := &l2c.FMailDelete{
		Mails:              wmail.ToProtoMails(myMailbox),
		MoreMailsAvailable: myMailbox.MoreMailsAvailable,
	}

	c.JSON(http.StatusOK, out)
}
*/
