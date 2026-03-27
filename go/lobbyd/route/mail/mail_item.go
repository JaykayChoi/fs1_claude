package mail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleReceiveItems(c *gin.Context) {
	packet := &c2l.FMailReceiveItems{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateMailInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	myMBox := s.Store().Mailbox

	mailId := packet.MailId
	mail, ok := myMBox.Mails.Get(mailId)
	if !ok {
		err := fmt.Errorf("No such mail: %d", mailId)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	if mail.State != cms.MailStateCreated {
		err := fmt.Errorf("Already rewarded mail: %d", mailId)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	curTime := time.Now()

	if err := attachedToItemDiff(c, s, mail, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.ReceiveMailItems(s.UserId(), mailId, itemDiff, curTime); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// Apply to memory
	witem.ApplyToInventory(s, itemDiff)
	mail.RewardedUs = cms.FI64Id(curTime.Unix())
	mail.State = cms.MailStateRewarded

	out := &l2c.FMailReceiveItems{
		MailState: co.FMailState{
			MailId: mail.MailId,
			State:  mail.State,
		},
		RewardedUs: mail.RewardedUs,
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}
*/
