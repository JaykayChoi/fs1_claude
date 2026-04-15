package auth

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/appsealing"
	"fs1/common/zapper"
	"fs1/proto/c2l"
	"fs1/serr"
	"net/http"
	"unicode/utf8"

	"fs1/lobbyd/aid"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"

	"github.com/gin-gonic/gin"
	"golang.org/x/crypto/bcrypt"
)

type fDevLoginYard struct {
	packet *c2l.FDevLogin
	client *genv.FGameClient
}

func handleDevLogin(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FDevLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	zapper.Debug("Login request", "Account", packet.Account, "Type", "Dev")

	if s.NumId() != 0 || s.IsAuthorized() {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	yard, cerr := validateDevLoginPacket(packet)
	if cerr != nil {
		rtutil.JsonSerrFull(c, cerr)
		return
	}

	dbAccount, created, err := getOrCreateDevAccount(yard)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if gconf.BlockDevLogin.Load() {
		if dbAccount.AccountType != cms.AccountTypeGm {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("DevLogin is not allowed."))
			return
		}
	}

	err = compareHashAndPassword(dbAccount.DevPassword, packet.Password)
	if err != nil {
		rtutil.JsonSerr(c, serr.CodeAccountPasswordMismatch)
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

	if bIsUserCreated {
		if err := setupNewUser(c, s); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	out := newLoginPacket(s, created || bIsUserCreated, "")
	c.JSON(http.StatusOK, out)
}

func validateDevLoginPacket(packet *c2l.FDevLogin) (*fDevLoginYard, *serr.FError) {
	accLen := int32(utf8.RuneCountInString(packet.Account))
	if accLen < cms.NicknameMinLength || accLen > cms.NicknameMaxLength {
		return nil, serr.New(serr.CodeInvalidParam, fmt.Errorf("invalid account length"))
	}

	pwdLen := int32(len(packet.Password))
	if pwdLen < cms.DevPasswordMinLength || pwdLen > cms.DevPasswordMaxLength {
		return nil, serr.New(serr.CodeInvalidParam, fmt.Errorf("invalid password length"))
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

	return &fDevLoginYard{
		packet: packet,
		client: client,
	}, nil
}

func getOrCreateDevAccount(yard *fDevLoginYard) (*wdb.FAccount, bool, error) {
	packet := yard.packet
	dbAccount, err := wdb.GetDevAccount(packet.Account)
	if err == nil {
		return dbAccount, false, nil // success with existing account
	}

	// no account or critical error

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	// create dev account
	if err = createDevAccount(yard); err != nil {
		return nil, false, err
	}

	dbAccount, err = wdb.GetDevAccount(packet.Account)
	if err == nil {
		return dbAccount, true, nil // success with created account
	}

	return nil, false, err
}

func createDevAccount(yard *fDevLoginYard) error {
	packet := yard.packet
	var devPassword string
	if yard.client.Platform == cms.ClientPlatformBot {
		devPassword = "$plain$" + packet.Password
	} else {
		pwBytes, err := bcrypt.GenerateFromPassword([]byte(packet.Password), bcrypt.DefaultCost)
		if err != nil {
			return err
		}
		devPassword = string(pwBytes)
	}

	id := aid.New()
	if id == 0 {
		return gErrAidShutdown
	}

	param := &wdb.FAccountToCreate{
		Id:          id,
		DevAccount:  packet.Account,
		DevPassword: devPassword,
		DeviceId:    yard.client.DeviceId,
		Platform:    packet.Client.Platform,
		AccountType: cms.AccountTypeDeveloper,
	}

	return wdb.CreateDevAccount(param)
}
