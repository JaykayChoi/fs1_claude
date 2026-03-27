package mail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/witem"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

var gErrReceivedAllMails = errors.New("Already received all mails")

func Route(secure *gin.RouterGroup) {
	secure.POST("/mail/status", handleStatus)
	secure.POST("/mail/receiveItems", handleReceiveItems)
	secure.POST("/mail/receiveAllItems", handleReceiveAllItems)
	secure.POST("/mail/delete", handleDelete)
}

func validateMailInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	return s
}

func attachedToItemDiff(c *gin.Context, s *session.FSession, mail *genv.FMailEx,
	itemDiff *genv.FItemDiff) *serr.FError {

	for _, item := range mail.AttachedItems {
		src := &genv.FItem{
			Row:    item.Row,
			Amount: int(item.Amount),
		}

		if mail.Origin == cms.MailOriginShop {
			witem.ShopIncItemGroupToDiff(s, mail.ShopRow, src, itemDiff)
		} else {
			witem.IncItemGroupToDiff(s, src, itemDiff)
		}
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return err
	}

	return nil
}
*/
