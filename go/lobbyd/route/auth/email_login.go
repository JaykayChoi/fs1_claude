package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	aws_ses "fs1/common/aws/ses"
	"fs1/common/zapper"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/selfjwt"
	"fs1/lobbyd/wdb"

	"github.com/gin-gonic/gin"
)

func handleEmailLoginAuto(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FEmailLoginAuto{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	client, err := genv.ValidateGameClient(&packet.Client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if code := checkVersion(&packet.Client, client); code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	if packet.AccessToken == "" {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("access_token is required"))
		return
	}

	claims, err := selfjwt.ValidateAccessToken(packet.AccessToken)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidAccessToken, err)
		return
	}

	dbAccount, err := wdb.GetEmailAccount(claims.Email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	if dbAccount == nil {
		rtutil.JsonSerrWithError(c, serr.CodeNoLinkedEmailAccount, fmt.Errorf("no matching account with email: %s", claims.Email))
		return
	}

	// access token은 한달간 유지되는 데 반해 이메일 연동은 소유자의 의도에 따라 언제든 변동될 수 있다.
	// 따라서 account id와 email이 동일한지 디비의 값과 비교한다.
	if dbAccount.Id != claims.AccountId {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidIdToken, fmt.Errorf("account id mismatch"))
		return
	}
	if dbAccount.Email != claims.Email {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidIdToken, fmt.Errorf("email mismatch"))
		return
	}

	if code := checkIfEntranceIsAllowed(dbAccount); code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	dbUser, bIsUserCreated, err := getOrCreateUser(dbAccount)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	err = s.Login(dbAccount, dbUser, client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := newLoginPacket(s, bIsUserCreated, packet.AccessToken)
	c.JSON(http.StatusOK, out)
}

func handleEmailLogin(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FEmailLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	client, err := genv.ValidateGameClient(&packet.Client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if code := checkVersion(&packet.Client, client); code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	if packet.Email == "" {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("email is required"))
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
	if dbAccount == nil {
		rtutil.JsonSerrWithError(c, serr.CodeNoLinkedEmailAccount, fmt.Errorf("no matching account with email: %s", email))
		return
	}
	if dbAccount.Email != email {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no linked email account exists"))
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
	if err := sendEmailCode(email, code, client.Lang); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := &l2c.FEmailLogin{
		Email:         email,
		RemainTimeSec: int32(gconf.SESConfig.CodeLifeTime.Seconds()),
	}
	c.JSON(http.StatusOK, out)
}

func handleEmailLoginConfirm(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FEmailLoginConfirm{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	client, err := genv.ValidateGameClient(&packet.Client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if code := checkVersion(&packet.Client, client); code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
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

	dbAccount, err := wdb.GetEmailAccount(email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	if dbAccount == nil {
		rtutil.JsonSerrWithError(c, serr.CodeNoLinkedEmailAccount, fmt.Errorf("no matching account with email: %s", email))
		return
	}

	if code := checkIfEntranceIsAllowed(dbAccount); code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	dbUser, bIsUserCreated, err := getOrCreateUser(dbAccount)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	err = s.Login(dbAccount, dbUser, client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	accessToken, err := selfjwt.GenerateAccessTokenForEmail(s.AccountId(), email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := newLoginPacket(s, bIsUserCreated, accessToken)
	c.JSON(http.StatusOK, out)
}
*/
