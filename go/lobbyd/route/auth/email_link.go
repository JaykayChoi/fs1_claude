package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	aws_ses "fs1/common/aws/ses"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/selfjwt"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEmailLink(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FEmailLink{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	myAdv := s.Store().Adv
	if myAdv == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myHero := s.Store().Hero
	if myHero == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoHero)
		return
	}

	email := packet.Email
	// check email string format
	if err := aws_ses.IsValidEmailAddress(email); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	dbAccount, err := wdb.GetEmailAccount(email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	if dbAccount != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTargetEmailAlreadyLinked, fmt.Errorf("email: %s", email))
		return
	}

	code, err := generateRandomCode()
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 디비에만 저장되고 이메일을 못보내면 로직이 복잡해지므로 디비부터 저장한다.
	// 이메일 전송이 실패해 디비에 잉여 레코드가 생겨도 문제가 되지 않는다.
	err = wdb.UpsertEmailCode(email, code, 0)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// send email through AWS SES
	if err := sendEmailCode(email, code, packet.Lang); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := &l2c.FEmailLink{
		Email:         email,
		RemainTimeSec: int32(gconf.SESConfig.CodeLifeTime.Seconds()),
	}
	c.JSON(http.StatusOK, out)
}

func handleEmailLinkConfirm(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FEmailLinkConfirm{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if packet.Email == "" || packet.Code == "" {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("both email and code are required"))
		return
	}

	rtutil.Log(c, zapper.String("email", packet.Email), zapper.String("code", packet.Code))

	email := packet.Email
	// check email string format
	if err := aws_ses.IsValidEmailAddress(email); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	if ok := verifyEmailCode(c, email, packet.Code); !ok {
		return
	}

	accountId := s.AccountId()
	accessToken, err := selfjwt.GenerateAccessTokenForEmail(accountId, email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wdb.UpdateEmailLink(email, accountId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	// 메모리상의 이메일 갱신
	s.Account().Email = email

	out := &l2c.FEmailLinkConfirm{
		Email:       email,
		AccessToken: accessToken,
	}

	c.JSON(http.StatusOK, out)
}
*/
