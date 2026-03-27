package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/appsealing"
	"fs1/common/zapper"
	"fs1/proto/c2l"
	"fs1/serr"
	"net/http"

	"fs1/lobbyd/aid"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"

	"github.com/gin-gonic/gin"
)

var gErrGuestLoginHasAppleId = errors.New("guest login has a previous apple Id")
var gErrGuestLoginHasGoogleId = errors.New("guest login has a previous google Id")

type fGuestLoginYard struct {
	packet *c2l.FGuestLogin
	client *genv.FGameClient
}

func handleGuestLogin(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FGuestLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	zapper.Debug("Login request", "DeviceId", packet.Client.DeviceId, "Type", "Guest")

	if s.NumId() != 0 || s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	yard, cerr := validateGuestLoginPacket(packet)
	if cerr != nil {
		rtutil.JsonSerrFull(c, cerr)
		return
	}

	dbAccount, created, err := getOrCreateGuestAccount(yard)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if len(dbAccount.AppleId) != 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrGuestLoginHasAppleId)
	}

	if len(dbAccount.GoogleId) != 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrGuestLoginHasGoogleId)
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

	out := newLoginPacket(s, created || bIsUserCreated, yard.packet.Client.DeviceId)

	c.JSON(http.StatusOK, out)
}

func validateGuestLoginPacket(packet *c2l.FGuestLogin) (*fGuestLoginYard, *serr.FError) {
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

	return &fGuestLoginYard{
		packet: packet,
		client: client,
	}, nil
}

func getOrCreateGuestAccount(yard *fGuestLoginYard) (*wdb.FAccount, bool, error) {
	client := yard.client
	dbAccount, err := wdb.GetGuestAccount(client.DeviceId)
	if err == nil {
		return dbAccount, false, nil // success with existing account
	}

	// no account or critical error

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	// create dev account
	if err = createGuestAccount(yard); err != nil {
		return nil, false, err
	}

	dbAccount, err = wdb.GetGuestAccount(client.DeviceId)
	if err == nil {
		return dbAccount, true, nil // success with created account
	}

	return nil, false, err
}

func createGuestAccount(yard *fGuestLoginYard) error {
	packet := yard.packet

	id := aid.New()
	if id == 0 {
		return gErrAidShutdown
	}

	param := &wdb.FAccountToCreate{
		Id:          id,
		DeviceId:    yard.client.DeviceId,
		Platform:    packet.Client.Platform,
		AccountType: cms.AccountTypePlayer,
	}

	return wdb.CreateGuestAccount(param)
}
*/
