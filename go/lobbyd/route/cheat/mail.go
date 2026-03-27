package cheat

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleMail(c *gin.Context) {
	packet := &c2l.FCheatMail{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !s.IsDevAccount() {
		rtutil.JsonSerr(c, serr.CodeCheatForbidden)
		return
	}

	row, ok := cms.Mail[cms.FMailNo(packet.MailNo)]
	if !ok {
		err := fmt.Errorf("Non existing mail no.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	packet.SendCnt = num.Max(int32(0), packet.SendCnt)
	// 혹시 모를 실수로 다량의 레코드가 디비에 들어가는 걸 막기 위해
	// 한번의 치트키로 만들수 있는 메일은 클라이언트 메일박스의 2배로 값을 제한
	packet.SendCnt = num.Min(packet.SendCnt, cms.MailboxSize*2)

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

	curTime := time.Now()

	toBeSentSystemMails := make([]*wdb.FMailToSave, 0)
	for i := 0; i < int(packet.SendCnt); i++ {
		toBeSentSystemMails = append(toBeSentSystemMails, &wdb.FMailToSave{
			MailRow:  row,
			MailId:   wmail.GenId(),
			SentTime: curTime,
		})
	}

	if _, err := wdb.SendSystemMails(s.UserId(), toBeSentSystemMails); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	for _, dbMail := range toBeSentSystemMails {
		wmail.ApplyToMailbox(myMailbox, dbMail)
	}
	myMailbox.MoreMailsAvailable = wmail.GetActiveMailCnt(myMailbox) > cms.MailboxSize

	out := &l2c.FMailStatus{
		Mails:              wmail.ToProtoMails(myMailbox),
		MoreMailsAvailable: myMailbox.MoreMailsAvailable,
	}

	c.JSON(http.StatusOK, out)
}
*/
