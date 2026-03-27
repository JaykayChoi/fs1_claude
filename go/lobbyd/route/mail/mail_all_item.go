package mail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleReceiveAllItems(c *gin.Context) {
	packet := &c2l.FMailReceiveAllItems{}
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
	itemDiff := genv.NewItemDiff()
	curTime := time.Now()

	cnt := 0
	rewardCnt := 0
	// from oldest to newest
	for elem := myMailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value
		if cnt >= int(cms.MailboxSize) {
			break
		}
		if mail.State == cms.MailStateDeleted {
			continue
		}
		if mail.State == cms.MailStateCreated {
			if err := attachedToItemDiff(c, s, mail, itemDiff); err != nil {
				continue
			}
			mailIds = append(mailIds, mail.MailId)
			rewardCnt++
		}
		cnt++
	}

	if rewardCnt == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrReceivedAllMails)
		return
	}

	// Save to DB table
	if err := wdb.ReceiveMailAllItems(s.UserId(), mailIds, itemDiff, curTime); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}
	// Apply to memory
	witem.ApplyToInventory(s, itemDiff)

	for _, mailId := range mailIds {
		mail, _ := myMailbox.Mails.Get(mailId)
		mail.RewardedUs = cms.FI64Id(curTime.Unix())
		mail.State = cms.MailStateRewarded
	}

	out := &l2c.FMailReceiveAllItems{
		Mails:              wmail.ToProtoMails(myMailbox),
		MoreMailsAvailable: myMailbox.MoreMailsAvailable,
		ItemStatus:         witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}
*/
