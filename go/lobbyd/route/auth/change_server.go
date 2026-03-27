package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleAuthChangeServer(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FAuthChangeServer{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if s.ServerId() == packet.ServerId {
		rtutil.JsonSerr(c, serr.CodeAlreadySelected)
		return
	}

	// 가능한 서버인지 확인
	toServer := server.GetServer(packet.ServerId)
	if toServer == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 가능한 유저인지 확인
	users, err := wdb.GetUsers(s.AccountId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if srr := canChangeToServer(users, toServer); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	// update db
	err = wdb.UpdateAccountLastLoginServerId(s.AccountId(), packet.ServerId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// resp
	out := &l2c.FAuthChangeServer{}
	c.JSON(http.StatusOK, out)

	// 삭제되는 계정은 재사용 가능성이 없으므로 pool에 넣지 않음
	s.Store().SetShouldNotCache(true)
	// 서버상에서 로그아웃 시킴
	s.LockedLogout(session.LogoutReasonRequest)
}

func canChangeToServer(users []co.FUser, toServer *server.FServerExpose) *serr.FError {
	for _, u := range users {
		if u.ServerId == toServer.ServerId {
			if u.BanStatus != cms.UserBanStatusNone {
				return serr.New(serr.CodeInvalidParamIgnored, errors.New("banned user"))
			}
		}
	}

	if !gconf.GameRule.RestrictChangeToFirstCluster {
		return nil
	}

	if toServer.ClusterId != 1 {
		return nil
	}

	for _, user := range users {
		if user.ClusterId == 1 {
			return nil
		}
	}

	return serr.New(serr.CodeInvalidParamIgnored, errors.New("no hero in cluster1"))
}
*/
