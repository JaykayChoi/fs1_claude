package auth

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/websvc"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"strings"
	"time"

	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/friend"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"

	"github.com/gin-gonic/gin"
	"golang.org/x/crypto/bcrypt"
)

var (
	gErrAidShutdown         = errors.New("aid shutdown")
	gErrLinkToBannedAccount = errors.New("linking to a banned account is not allowed")
)

func Route(w *websvc.FWebSvc) {
	w.Engine().POST("/login/dev", handleDevLogin)
	// FS1: 이전 프로젝트 코드 주석 처리. 차후 복원 예정.
	// w.Engine().POST("/login/guest", handleGuestLogin)
	// w.Engine().POST("/login/apple", handleAppleLogin)
	// w.Engine().POST("/login/appleAuto", handleAppleLoginAuto)
	// w.Engine().POST("/login/google", handleGoogleLogin)
	// w.Engine().POST("/login/googleAuto", handleGoogleLoginAuto)
	// w.Engine().POST("/login/emailAuto", handleEmailLoginAuto)
	// w.Engine().POST("/login/email", handleEmailLogin)
	// w.Engine().POST("/login/confirmEmail", handleEmailLoginConfirm)
	w.Engine().POST("/logout", handleLogout)
}

func SecureRoute(secure *gin.RouterGroup) {
	// FS1: 이전 프로젝트 코드 주석 처리. 차후 복원 예정.
	// secure.POST("/link/apple", handleAppleLink)
	// secure.POST("/link/google", handleGoogleLink)
	// secure.POST("/link/email", handleEmailLink)
	// secure.POST("/link/confirmEmail", handleEmailLinkConfirm)
	// secure.POST("/relink/apple", handleAppleRelink)
	// secure.POST("/relink/google", handleGoogleRelink)
	// secure.POST("/deleteAccount", handleDeleteAccount)
	// secure.POST("/auth/changeServer", handleAuthChangeServer)
	// secure.POST("/auth/getUsers", handleAuthGetUsers)
}

func handleLogout(c *gin.Context) {
	s := session.Default(c)

	out := &l2c.FLogout{}

	accountId := s.SafeAccountId()
	if accountId == cms.AccountIdInvalid {
		// already logged out
		out.Status = "success"
	} else {
		if err := session.Kickout(accountId, session.LogoutReasonRequest); err == nil {
			out.Status = "success"
		} else {
			out.Status = fmt.Sprintf("undetermined: %v", err)
		}
	}

	c.JSON(http.StatusOK, out)
}

func checkVersion(loginClient *co.FLoginClient, gameClient *genv.FGameClient) serr.ECodeType {
	if !checkAppVersion(loginClient, gameClient) {
		return serr.CodeInvalidAppVersion
	}

	if !checkProtocolVersion(loginClient, gameClient) {
		return serr.CodeProtocolVersionMismatch
	}

	return serr.CodeNoError
}

func checkAppVersion(loginClient *co.FLoginClient, gameClient *genv.FGameClient) bool {
	clientVersion, err := num.ToVersionNumber(loginClient.AppVersion)
	if err != nil {
		return false
	}

	serverVersion := &gconf.RequiredVersions[gameClient.Platform]

	for i, v := range serverVersion {
		if clientVersion[i] < v {
			return false
		}
	}

	return true
}

func checkProtocolVersion(loginClient *co.FLoginClient, _ *genv.FGameClient) bool {
	if c2l.ProtocolVersion != loginClient.C2LVersion {
		return false
	}
	if l2c.ProtocolVersion != loginClient.L2CVersion {
		return false
	}
	return true
}

func sessionTimeoutAsSecond() int32 {
	return int32(gconf.SessionTimeout / time.Second)
}

func compareHashAndPassword(hashedPassword, password string) error {
	if strings.HasPrefix(hashedPassword, "$plain$") {
		if hashedPassword[7:] != password {
			return fmt.Errorf("password mismatch")
		}
		return nil
	}

	return bcrypt.CompareHashAndPassword([]byte(hashedPassword), []byte(password))
}

func checkIfEntranceIsAllowed(dbAccount *wdb.FAccount) serr.ECodeType {
	if dbAccount.BanStatus == cms.GmBanStatusBanned {
		return serr.CodeBannedAccount
	}

	if dbAccount.BanStatus == cms.GmBanStatusSuspended {
		curTime := time.Now()
		if curTime.After(dbAccount.BanStartTime) && curTime.Before(dbAccount.BanEndTime) {
			return serr.CodeSuspendedAccount
		}
	}

	if gconf.BlockExceptGm.Load() {
		if dbAccount.AccountType != cms.AccountTypeGm {
			return serr.CodePrelaunchGmAccess
		}
	}

	if !dbAccount.DeletedTime.IsZero() {
		return serr.CodeDeletedAccount
	}

	return serr.CodeNoError
}

func getOrCreateUser(account *wdb.FAccount) (*wdb.FUser, bool, error) {
	accountId := account.Id
	lastLoginServerId := account.LastLoginServerId
	var user *wdb.FUser
	var err error

	if lastLoginServerId == cms.ServerIdInvalid {
		// 계정 최초 생성되는 경우
		lastLoginServerId, err = server.GetOrAddServer(accountId)
		if err != nil {
			return nil, false, err
		}
	} else {
		// 디비에서 유저 조회
		user, err = wdb.GetUser(accountId, lastLoginServerId)

		// 유저가 존재하면 반환
		if err == nil {
			if err := wdb.UpdateUserLastLoginDt(user.Id); err != nil {
				return nil, false, fmt.Errorf("failed to update last login dt: %w", err)
			}
			return user, false, nil
		}

		// no row 가 아닌 다른 에러가 발생한 경우 리턴
		if !errors.Is(err, sql.ErrNoRows) {
			return nil, false, err
		}
	}

	// 유저 생성
	if err := server.IncPopulation(lastLoginServerId); err != nil {
		return nil, false, err
	}
	err = wdb.CreateUser(accountId, lastLoginServerId)
	if err != nil {
		return nil, false, err
	}

	// 유저 조회
	user, err = wdb.GetUser(accountId, lastLoginServerId)
	if err != nil {
		return nil, false, err
	}

	if err := createNicknameAuto(user); err != nil {
		return nil, false, err
	}

	// 유저가 생성되었으므로, 마지막 로그인 서버 ID 업데이트
	if err := wdb.UpdateAccountLastLoginServerId(accountId, user.RegServer.ServerId); err != nil {
		return nil, false, fmt.Errorf("failed to update last login server id: %w", err)
	}

	return user, true, nil
}

func setupNewUser(c *gin.Context, s *session.FSession) error {
	inven, err := witem.LoadInventory(s.UserId())
	if err != nil {
		return err
	}
	s.Store().Inven = inven
	return giveDefaults(c, s)
}

func newLoginPacket(s *session.FSession, created bool, accessToken string) *l2c.FLogin {
	cvar := gconf.Var()

	return &l2c.FLogin{
		SessionId:              s.Id(),
		AccountId:              s.AccountId(),
		UserId:                 s.UserId(),
		AppleId:                s.Account().AppleId,
		GoogleId:               s.Account().GoogleId,
		Email:                  s.Account().Email,
		AccessToken:            accessToken,
		Created:                created,
		Nickname:               s.Nickname(),
		NicknameChangeCount:         int32(s.NicknameChangeCount()),
		HomesteadExpansionCount:     int32(s.HomesteadExpansionCount()),
		// ChatProfileImageNo: s.ChatProfileImageNo(), // FS1: cms.FChatProfileImageNo 미생성
		AccountCreatedUs:       cms.FI64Id(s.AccountCreatedTime().Unix()),
		// Server-now snapshot for client GameClock to seed its server-time
		// diff at login. Refreshed on every Pong response. Unit: Unix seconds
		// (matches the FS1 _us = unix seconds convention).
		ServerUs:               cms.FI64Id(time.Now().Unix()),
		InvitorUserId:          friend.GetInvitorUserIdOfInvitee(s.UserId()),
		Cached:                 s.Store().Cached(),
		SessionTimeoutSec:      sessionTimeoutAsSecond(),
		TimeZoneUtcOffsetInSec: gconf.TimeZoneUtcOffsetInSec,
		ResetCycleHour:         int32(gconf.ResetCycleHour),
		ResetCycleWeekday:      int32(gconf.ResetCycleWeekday),
		ResetCycleDay:          int32(gconf.ResetCycleDay),
		ServersPerCluster:      int32(cvar.AllocServersPerCluster),
		ServerLocale:           gconf.Locale,
		ClientCacheJsons:       cvar.ProtoClientCacheJsons,
	}
}

func createNicknameAuto(user *wdb.FUser) error {
	// FS1: cms.DefaultChatProfileImageRow, cms.AutoNicknameMaxTry 등 미생성으로 비활성화
	return nil
}

/*
func createNicknameAuto(user *wdb.FUser) error {
	if !gconf.GameRule.GenNicknameAuto {
		return nil
	}

	chatProfileImageNo := cms.DefaultChatProfileImageRow.No
	var nickname string

	for tryCount := 0; tryCount < cms.AutoNicknameMaxTry; tryCount++ {
		nickname = genNickname()
		err := wdb.RegisterNicknameAuto(user.Id, nickname, chatProfileImageNo)
		if err == nil {
			return nil
		}

		if !dbe.IsUniqueViolationMySQL(err) {
			return err
		}
	}

	zapper.Error("Failed to generate automatic nickname", "UserId", int(user.Id),
		"Nickname", nickname)
	return nil
}

func genNickname() string {
	if gconf.GameRule.UseGlobalNicknamePolicy {
		return fmt.Sprintf("%s%s", cms.AutoNicknameGlobalPrefix,
			random.GlobalNicknameAuto(cms.AutoNicknamePostfixLen))
	}

	return fmt.Sprintf("%s%s", cms.AutoNicknameKoPrefix,
		random.KoNicknameAuto(cms.AutoNicknamePostfixLen))
}
*/
