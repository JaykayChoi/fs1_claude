package auth

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/config"
	"fs1/common/dbe"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"strings"
	"time"

	"fs1/cvar"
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuthBackend.cs#LocalAuthBackend — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalSaveBackend.cs#LocalSaveBackend — change both sides

var (
	gErrAidShutdown         = errors.New("aid shutdown")
	gErrLinkToBannedAccount = errors.New("linking to a banned account is not allowed")
)

// Test seams for claimUserLobbydOwnership — package-level function vars so
// unit tests can inject fakes without touching the real DB. Real DB semantics
// (InnoDB row lock, atomic UPDATE) live in Phase J integration tests.
var (
	fnGetUserLoginState              = wdb.GetUserLoginState
	fnCompareAndSwapUserLastLobbydId = wdb.CompareAndSwapUserLastLobbydId
)

func Route(w *websvc.FWebSvc) {
	w.Engine().POST("/login/dev", handleDevLogin)
	// FS1: dev 로그인만 지원. apple/google/email 미구현, guest 미지원(의도적).
	w.Engine().POST("/logout", handleLogout)
}

func SecureRoute(secure *gin.RouterGroup) {
	// FS1: link/relink/deleteAccount/changeServer/getUsers 미구현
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
	// In development the proto version is bumped by codegen whenever a message
	// is added (e.g. the 6/9 AcceptMainQuest change bumped c2l/l2c to 6), and the
	// Unity client and lobbyd are rarely rebuilt in lockstep — a transient
	// C2L/L2C version skew would otherwise block every dev login with
	// ProtocolVersionMismatch. Skip the check in development; production still
	// enforces it (and the client now sources its versions from the codegen'd
	// C2lProtocol/L2cProtocol.Version constants, so a real release stays in sync).
	if config.IsDevelopment() {
		return true
	}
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

// claimUserLobbydOwnership 가 CAS UPDATE 로 users.last_lobbyd_id 를 자신의
// nodeId 로 atomic claim. 같은 row 를 노리는 두 동시 호출이 있으면 InnoDB row
// lock 이 직렬화 → 두 번째 호출의 WHERE 가 false → rows-affected = 0 → caller
// 가 prev 재조회 후 retry. 재시도 한도는 maxClaimRetries.
//
// 호출 시점은 모든 auth validation 통과 후, session.Login 직전. 락 점유 시간을
// 최소화한다.
//
// 반환되는 prevNodeId:
//
//	0           — 이전 소유자 없음 (최초 로그인 또는 이전이 graceful logout 으로 0 reset)
//	== myNodeId — 같은 lobbyd 의 동일 노드 재진입 (동일 process 내 dup 은 session
//	               단의 Kickout 이 이미 처리)
//	!= myNodeId — cross-lobbyd dup-login. Phase A-full 이 Pub/Sub 채널
//	               (lobbyd:kick) 으로 prev 노드에 retire 요청 → ack 대기. walking-
//	               skeleton 에서는 caller 가 log 만 남기고 prev 의 세션 idle
//	               만료 (~3분) 에 의존.
func claimUserLobbydOwnership(
	accountId cms.FAccountId, serverId cms.FServerId, myNodeId int,
) (int, error) {
	// maxClaimRetries=3 + 10-50ms jitter → 경합 시 추가 latency 상한 ~150ms.
	// 동일 계정 동시 로그인은 운영상 sub-1% 빈도 → 3회 retry 면 sub-0.01% 만
	// exhaust. 모두 실패 시 caller 는 client 에게 error 반환 → (ε) 프로토콜의
	// re-status+re-login 이 자연스럽게 다시 시도.
	const maxClaimRetries = 3
	for try := range maxClaimRetries {
		_, prev, err := fnGetUserLoginState(accountId, serverId)
		if err != nil {
			return 0, fmt.Errorf("get user login state: %w", err)
		}
		won, err := fnCompareAndSwapUserLastLobbydId(accountId, serverId, prev, myNodeId)
		if err != nil {
			return 0, fmt.Errorf("CAS claim: %w", err)
		}
		if won {
			return prev, nil
		}
		// CAS 실패 → 동시에 다른 caller 가 last_lobbyd_id 변경. lockstep 동조를
		// 막기 위해 jitter sleep 후 재read.
		if try < maxClaimRetries-1 {
			time.Sleep(time.Duration(random.Range(10, 50)) * time.Millisecond)
		}
	}
	return 0, fmt.Errorf("claim ownership failed after %d retries", maxClaimRetries)
}

// rollbackLobbydClaim 가 claimUserLobbydOwnership 의 대응 rollback. 호출자 (dev.go
// 의 defer) 가 자신이 claim 한 ownership 을 prev 로 되돌릴 때 사용.
//
// CAS 의 WHERE-predicate (`last_lobbyd_id = myNodeId`) 가 concurrent reclaim 으
// 로부터 새 owner 를 보호:
//   - 다른 lobbyd 가 이미 take-over 했다면 last_lobbyd_id != myNodeId → 0-row
//     UPDATE → rolledBack=false. 새 owner 의 ownership 안전.
//   - 우리가 아직 owner 면 1-row UPDATE → rolledBack=true. prev 가 0 이면 ownership
//     해제, prev != 0 이면 그 lobbyd 로 되돌림.
//
// myNodeId=0 호출은 의미상 잘못 — 자기 노드 ID 가 0 이라는 건 부팅 안 됨. 명시
// reject.
func rollbackLobbydClaim(
	accountId cms.FAccountId, serverId cms.FServerId, myNodeId, prevNodeId int,
) (rolledBack bool, err error) {
	if myNodeId == 0 {
		return false, errors.New("rollbackLobbydClaim: myNodeId 0 not allowed")
	}
	return fnCompareAndSwapUserLastLobbydId(accountId, serverId, myNodeId, prevNodeId)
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalSaveBackend.cs#CreateNewSaveAsync — change both sides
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuthBackend.cs#AuthenticateAsync — change both sides
func newLoginPacket(s *session.FSession, created bool, accessToken string) *l2c.FLogin {
	cv := cvar.Var()

	return &l2c.FLogin{
		SessionId:               s.Id(),
		AccountId:               s.AccountId(),
		UserId:                  s.UserId(),
		AppleId:                 s.Account().AppleId,
		GoogleId:                s.Account().GoogleId,
		Email:                   s.Account().Email,
		AccessToken:             accessToken,
		Created:                 created,
		Nickname:                s.Nickname(),
		NicknameChangeCount:     int32(s.NicknameChangeCount()),
		HomesteadExpansionCount: int32(s.HomesteadExpansionCount()),
		IsPrologueSeen:          s.IsPrologueSeen(),
		// ChatProfileImageNo: s.ChatProfileImageNo(), // FS1: cms.FChatProfileImageNo 미생성
		AccountCreatedUnixSec: cms.FI64Id(s.AccountCreatedTime().Unix()),
		// Server-now snapshot for client GameClock to seed its server-time
		// diff at login. Refreshed on every Pong response. Unit: Unix seconds
		// (matches the FS1 _unix_sec = unix seconds convention).
		ServerUnixSec:          cms.FI64Id(time.Now().Unix()),
		InvitorUserId:          friend.GetInvitorUserIdOfInvitee(s.UserId()),
		Cached:                 s.Store().Cached(),
		SessionTimeoutSec:      sessionTimeoutAsSecond(),
		TimeZoneUtcOffsetInSec: gconf.TimeZoneUtcOffsetInSec,
		ResetCycleHour:         int32(gconf.ResetCycleHour),
		ResetCycleWeekday:      int32(gconf.ResetCycleWeekday),
		ResetCycleDay:          int32(gconf.ResetCycleDay),
		ServersPerCluster:      int32(cv.AllocServersPerCluster),
		ServerLocale:           gconf.Locale,
		ClientCacheJsons:       cv.ProtoClientCacheJsons,
	}
}

// createNicknameAuto — 신규 계정 생성 직후 한 번 호출되어 자동 닉네임을 nicknames 테이블에
// INSERT 한다. gconf.GameRule.GenNicknameAuto=false 면 no-op 이라 클라가 별도 닉네임 등록
// API 를 호출해야 한다. UNIQUE 충돌은 cms.AutoNicknameMaxTry 회까지 다른 닉네임으로 재시도.
//
// 의도적으로 *모든* 실패 경로에서 nil 을 반환한다 (orphan user 방지). 이미 wdb.CreateUser /
// GetUser 로 users 행이 디스크에 들어간 시점이라, 여기서 err 를 상위로 던지면 caller 는
// (nil,false,err) 를 반환하지만 user row 와 last_login_server_id 가 불일치 상태로 남아
// 다음 로그인에서 영원히 CreateUser PK 충돌로 실패하는 사용 불능 계정이 된다. 닉네임 부재는
// 클라의 후속 /user/registerNickname 으로 회복 가능한 비치명 상태이므로 로그만 남기고 진행.
//
// FS1: 레거시 japchae 의 chatProfileImageNo 인자는 cms.FChatProfileImageNo 미생성으로
// 인해 제거. nicknames.chat_profile_image_no 컬럼은 NOT NULL DEFAULT 0 이라 INSERT 측에서
// 명시하지 않아도 안전. ChatProfileImage 시스템 복원 시 RegisterNicknameAuto 시그니처와
// 함께 인자를 되살릴 것.
func createNicknameAuto(user *wdb.FUser) error {
	if !gconf.GameRule.GenNicknameAuto {
		return nil
	}

	var nickname string
	var lastErr error
	for tryCount := 0; tryCount < cms.AutoNicknameMaxTry; tryCount++ {
		nickname = genNickname()
		err := wdb.RegisterNicknameAuto(user.Id, nickname)
		if err == nil {
			return nil
		}
		lastErr = err
		// UNIQUE 충돌은 다른 닉네임으로 재시도. 그 외 DB 에러(연결 끊김, FK 위반 등)는
		// 같은 INSERT 를 재시도해도 결과가 바뀌지 않으므로 즉시 루프 탈출.
		if !dbe.IsUniqueViolationMySQL(err) {
			break
		}
	}

	zapper.Error("Failed to generate automatic nickname",
		"UserId", int(user.Id), "Nickname", nickname, "LastErr", lastErr)
	return nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalSaveDatabase.cs#GenAutoNickname — change both sides
// genNickname — cms.AutoNicknamePrefix("Port") + random.GlobalNicknameAuto 로 만든 접미부의
// 결합. 접미부는 [숫자 1자 + 영소문자/숫자 (AutoNicknamePostfixLen-1)자] 패턴이라
// "Port5a3f9" 같은 결과가 나온다. 레거시의 Ko/Global 이원 정책은 FS1 에서 필요 없으므로
// 단일 GlobalNicknameAuto 경로로 단순화.
func genNickname() string {
	return fmt.Sprintf("%s%s", cms.AutoNicknamePrefix,
		random.GlobalNicknameAuto(cms.AutoNicknamePostfixLen))
}
