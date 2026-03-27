package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/oauth_jc/google"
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

type fGoogleLoginYard struct {
	packet   *c2l.FGoogleLogin
	googleId string
	client   *genv.FGameClient
}

func handleGoogleLogin(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FGoogleLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	yard, cerr := validateGoogleLoginPacket(packet)
	if cerr != nil {
		rtutil.JsonSerrFull(c, cerr)
		return
	}

	dbAccount, created, err := getOrCreateGoogleAccount(yard)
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

	accessToken, err := selfjwt.GenerateAccessTokenForGoogle(s.AccountId(), yard.googleId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := newLoginPacket(s, created || bIsUserCreated, accessToken)
	c.JSON(http.StatusOK, out)
}

func handleGoogleLoginAuto(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FGoogleLoginAuto{}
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

	dbAccount, err := wdb.GetGoogleAccount(claims.GoogleId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	if dbAccount == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("no matching account with googleId: %s", claims.GoogleId))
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

func validateGoogleLoginPacket(packet *c2l.FGoogleLogin) (*fGoogleLoginYard, *serr.FError) {
	client, err := genv.ValidateGameClient(&packet.Client)
	if err != nil {
		return nil, serr.New(serr.CodeInvalidParam, err)
	}

	if code := checkVersion(&packet.Client, client); code != serr.CodeNoError {
		return nil, serr.New(code, nil)
	}

	oauthIdStr, err := verifyGoogleToken(packet.IdToken)
	if err != nil {
		return nil, serr.New(serr.CodeInvalidIdToken, err)
	}

	return &fGoogleLoginYard{
		packet:   packet,
		googleId: oauthIdStr,
		client:   client,
	}, nil
}

func verifyGoogleToken(token string) (string, error) {
	if len(token) == 0 {
		return "", fmt.Errorf("empty token")
	}
	if gconf.CheatBypassOAuth.Load() {
		return token, nil
	}

	oauthId, err := google.VerifyGoogleToken(token)
	if err != nil {
		return "", err
	}
	return oauthId.Id, err
}

func getOrCreateGoogleAccount(yard *fGoogleLoginYard) (*wdb.FAccount, bool, error) {
	dbAccount, err := wdb.GetGoogleAccount(yard.googleId)
	if err == nil {
		return dbAccount, false, nil // success with existing account
	}

	// no account or critical error

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	// create dev account
	if err = createGoogleAccount(yard); err != nil {
		return nil, false, err
	}

	dbAccount, err = wdb.GetGoogleAccount(yard.googleId)
	if err == nil {
		return dbAccount, true, nil // success with created account
	}

	return nil, false, err
}

func createGoogleAccount(yard *fGoogleLoginYard) error {
	packet := yard.packet

	id := aid.New()
	if id == 0 {
		return gErrAidShutdown
	}

	param := &wdb.FAccountToCreate{
		Id:          id,
		GoogleId:    yard.googleId,
		DeviceId:    yard.client.DeviceId,
		Platform:    packet.Client.Platform,
		AccountType: cms.AccountTypePlayer,
	}

	return wdb.CreateGoogleAccount(param)
}
*/
