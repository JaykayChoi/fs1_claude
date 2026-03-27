package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/appsealing"
	"fs1/common/oauth_jc/apple"
	"fs1/proto/c2l"
	"fs1/serr"
	"net/http"

	"fs1/lobbyd/aid"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/selfjwt"
	"fs1/lobbyd/wdb"

	"github.com/gin-gonic/gin"
)

type fAppleLoginYard struct {
	packet  *c2l.FAppleLogin
	appleId string
	client  *genv.FGameClient
}

func handleAppleLogin(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FAppleLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	var yard *fAppleLoginYard
	var cerr *serr.FError

	yard, cerr = validateAppleLoginPacket(packet)
	if cerr != nil {
		rtutil.JsonSerrFull(c, cerr)
		return
	}

	dbAccount, created, err := getOrCreateAppleAccount(yard)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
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

	err = s.Login(dbAccount, dbUser, yard.client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	accessToken, err := selfjwt.GenerateAccessTokenForApple(s.AccountId(), yard.appleId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := newLoginPacket(s, created || bIsUserCreated, accessToken)
	c.JSON(http.StatusOK, out)
}

func handleAppleLoginAuto(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FAppleLoginAuto{}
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

	dbAccount, err := wdb.GetAppleAccount(claims.AppleId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	if dbAccount == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("no matching account with appleId: %s", claims.AppleId))
		return
	}

	if dbAccount.Id != claims.AccountId {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidIdToken, fmt.Errorf("account id mismatch"))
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

func validateAppleLoginPacket(packet *c2l.FAppleLogin) (*fAppleLoginYard, *serr.FError) {
	oauthIdStr, err := verifyAppleToken(packet.IdToken)
	if err != nil {
		return nil, serr.New(serr.CodeInvalidIdToken, err)
	}

	client, err := genv.ValidateGameClient(&packet.Client)
	if err != nil {
		return nil, serr.New(serr.CodeInvalidParam, err)
	}

	if code := checkVersion(&packet.Client, client); code != serr.CodeNoError {
		return nil, serr.New(code, nil)
	}

	if gconf.AppSealing.Enabled && client.Platform == cms.ClientPlatformIOS {
		if err := appsealing.VerifyAppSealingCredential(gconf.AppSealing.Credential,
			gconf.AppSealing.IV, gconf.AppSealing.Key, packet.Credential); err != nil {
			return nil, serr.New(serr.CodeInvalidParam, err)
		}
	}

	return &fAppleLoginYard{
		packet:  packet,
		appleId: oauthIdStr,
		client:  client,
	}, nil
}

func verifyAppleToken(token string) (string, error) {
	if len(token) == 0 {
		return "", fmt.Errorf("empty token")
	}
	if gconf.CheatBypassOAuth.Load() {
		return token, nil
	}

	oauthId, err := apple.VerifyAppleToken(token)
	if err != nil {
		return "", err
	}
	return oauthId.Id, err
}

func getOrCreateAppleAccount(yard *fAppleLoginYard) (*wdb.FAccount, bool, error) {
	dbAccount, err := wdb.GetAppleAccount(yard.appleId)
	if err == nil {
		return dbAccount, false, nil // success with existing account
	}

	// no account or critical error

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	// create dev account
	if err = createAppleAccount(yard); err != nil {
		return nil, false, err
	}

	dbAccount, err = wdb.GetAppleAccount(yard.appleId)
	if err == nil {
		return dbAccount, true, nil // success with created account
	}

	return nil, false, err
}

func createAppleAccount(yard *fAppleLoginYard) error {
	packet := yard.packet

	id := aid.New()
	if id == 0 {
		return gErrAidShutdown
	}

	param := &wdb.FAccountToCreate{
		Id:          id,
		AppleId:     yard.appleId,
		DeviceId:    yard.client.DeviceId,
		Platform:    packet.Client.Platform,
		AccountType: cms.AccountTypePlayer,
	}

	return wdb.CreateAppleAccount(param)
}
*/
