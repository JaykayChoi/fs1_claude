package auth

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/appsealing"
	"fs1/common/wredis"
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
		rtutil.JsonSerrWithError(c, serr.CodeUserLoadFailed, err)
		return
	}

	if gconf.BlockDevLogin.Load() {
		if dbAccount.AccountType != cms.AccountTypeGm {
			// Dev login is gated to GM accounts only — a policy rejection, not an
			// internal error. Reuse the GM-only-access code (close-class).
			rtutil.JsonSerrWithError(c, serr.CodePrelaunchGmAccess, fmt.Errorf("DevLogin is not allowed"))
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
		rtutil.JsonSerrWithError(c, serr.CodeUserLoadFailed, err)
		return
	}

	// Phase F3: users.last_lobbyd_id 를 CAS 로 자신의 nodeId 클레임 — cross-lobbyd
	// dup-login 감지 지점. s.Login 호출보다 *반드시 먼저* 와야 한다 — 그래야
	// 두 동시 로그인이 같은 (account, server) 를 노릴 때 한쪽이 0-row UPDATE 로
	// 실패하면서 caller 가 retry/abort 결정을 내릴 수 있다.
	prevNodeId, err := claimUserLobbydOwnership(
		dbAccount.Id, dbUser.RegServer.ServerId, gconf.SqflakeNodeId,
	)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeLoginFailed, err)
		return
	}

	// Defer CAS rollback: post-claim 실패 시 ownership 되돌림. rollbackLobbydClaim
	// 의 CAS WHERE-predicate (expected=myNodeId) 가 concurrent reclaim 으로부터
	// 새 owner 를 보호 — 다른 lobbyd 가 이미 take-over 했으면 0-row no-op.
	// sessionCreated 가 success path 마지막에 true 로 set → defer 가 skip.
	var sessionCreated bool
	defer func() {
		if sessionCreated {
			return
		}
		rolledBack, rbErr := rollbackLobbydClaim(
			dbAccount.Id, dbUser.RegServer.ServerId, gconf.SqflakeNodeId, prevNodeId,
		)
		if rbErr != nil {
			zapper.Error("CAS rollback failed (stale claim left for realmd cleanup)",
				"AccountId", int(dbAccount.Id),
				"ServerId", int(dbUser.RegServer.ServerId),
				"Error", rbErr)
		} else if !rolledBack {
			zapper.Info("CAS rollback noop (concurrent writer reclaimed)",
				"AccountId", int(dbAccount.Id),
				"ServerId", int(dbUser.RegServer.ServerId))
		}
	}()

	if prevNodeId != 0 && prevNodeId != gconf.SqflakeNodeId {
		// Cross-lobbyd dup-login. Phase A-full: prev 가 live 면 lobbyd:kick
		// 채널로 retire 요청 publish 후 ack 대기. 실패 / timeout 시에도 login 은
		// 계속 진행 — prev 의 세션은 idle 만료 (~3분) 가 결국 정리한다.
		//
		// IsLive 3-tuple fail-safe (plan iter 4.1): Redis 장애로 ok=false 면
		// "확인 못 함" — alive 취급하고 kick 시도. ok=true 일 때만 alive=false
		// 를 신뢰해 skip. Redis 장애 시 두 lobbyd 가 같은 사용자 보유하는
		// catastrophic 시나리오 회피.
		alive, _, ok := wredis.IsLive("lobbyd", prevNodeId)
		treatAsAlive := alive || !ok
		if treatAsAlive {
			if session.KickPrevLobbydAndWait(dbAccount.Id, prevNodeId) {
				zapper.Info("Dup-login kick acked",
					"AccountId", int(dbAccount.Id), "PrevNodeId", prevNodeId)
			}
		} else {
			zapper.Info("Dup-login claim — prev confirmed not live, skip kick",
				"AccountId", int(dbAccount.Id), "PrevNodeId", prevNodeId)
		}
	}

	err = s.Login(dbAccount, dbUser, yard.client)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeLoginFailed, err)
		return
	}
	// s.Login 성공 — in-memory 세션 + DB CAS 클레임 모두 우리 노드 소유. 이 시점
	// 부터는 defer CAS rollback 이 활성화되면 위험 (in-memory 세션은 살아있는데
	// DB ownership 만 prev 로 되돌리는 split-brain). 따라서 sessionCreated 를
	// *여기서* set. 이후 setupNewUser 등 후속 단계 실패는 명시적 Kickout 로 처리
	// — Kickout 의 onLogout 흐름이 wdb.ClearUserLastLobbydId 까지 호출하므로
	// 세션 + DB 가 함께 정리되어 다음 로그인이 깨끗하게 진행 가능.
	sessionCreated = true

	if bIsUserCreated {
		if err := setupNewUser(c, s); err != nil {
			// In-memory 세션 + DB ownership 모두 우리 노드 소유한 상태에서 후속
			// 초기화만 실패. 두 곳 다 정리해야 다음 로그인 재시도가 가능.
			if kickErr := session.Kickout(dbAccount.Id, session.LogoutReasonRace); kickErr != nil {
				zapper.Warn("setupNewUser failed and Kickout also failed",
					"AccountId", int(dbAccount.Id), "KickError", kickErr)
			}
			rtutil.JsonSerrWithError(c, serr.CodeLoginFailed, err)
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
