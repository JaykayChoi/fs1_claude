package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/selfjwt"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGoogleLink(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FGoogleLink{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	oauthIdStr, err := verifyGoogleToken(packet.IdToken)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidIdToken, err)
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

	accountSummaries := []co.FAccountSummary{
		{
			AccountId:       s.AccountId(),
			UserId:          s.UserId(),
			Nickname:        s.Nickname(),
			HighestStageNo:  myAdv.HighestStageNo,
			StageDifficulty: int32(myAdv.Difficulty),
			HeroLv:          myHero.LvRow.Lv,
		},
	}

	accountSummary, isDeleted, err := wdb.GetGoogleAccountSummary(oauthIdStr)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}
	if isDeleted {
		rtutil.JsonSerr(c, serr.CodeDeletedAccount)
		return
	}

	out := &l2c.FGoogleLink{}

	if accountSummary != nil && accountSummary.AccountId != s.AccountId() {
		accountSummaries = append(accountSummaries, *accountSummary)
		// 기존에 연동한 계정이 있는 경우 미결정된 상태로 설정
		// 이 경우 후속 패킷을 보내 실제 연동할 계정을 선택하는 과정을 거쳐야 한다.
		out.Token = packet.IdToken
	} else {
		// 이전에 연동된 계정이 없으면 현재 게스트 계정과 연동한다.
		// 이 경우 클라이언트는 결과 패킷을 받고 연동 과정을 종료한다.
		boundAccountId := s.AccountId()
		if err := wdb.UpdateGoogleLink(oauthIdStr, boundAccountId); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
		s.Account().GoogleId = oauthIdStr

		accessToken, err := selfjwt.GenerateAccessTokenForGoogle(s.AccountId(), oauthIdStr)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		out.Token = accessToken
	}

	out.GoogleId = oauthIdStr
	out.Links = accountSummaries

	c.JSON(http.StatusOK, out)
}

func handleGoogleRelink(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FGoogleRelink{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	oauthIdStr, err := verifyGoogleToken(packet.IdToken)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidIdToken, err)
		return
	}

	var accountId cms.FAccountId
	reboot := false

	dbAccount, err := wdb.GetGoogleAccount(oauthIdStr)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}
	if errCode := checkIfEntranceIsAllowed(dbAccount); errCode != serr.CodeNoError {
		rtutil.JsonSerr(c, errCode)
		return
	}
	if s.AccountId() == packet.AccountId {
		accountId = s.AccountId()
	} else {
		if dbAccount.Id != packet.AccountId {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		accountId = dbAccount.Id
		reboot = true
	}

	if err := wdb.UpdateGoogleLink(oauthIdStr, accountId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	accessToken, err := selfjwt.GenerateAccessTokenForGoogle(accountId, oauthIdStr)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := &l2c.FGoogleRelink{
		AccessToken: accessToken,
		GoogleId:    oauthIdStr,
		Reboot:      reboot,
	}

	// accountId 와 packet.AccountId 는 항상 같이 때문에 임시로 주석 처리. 차후 고쳐져야 됨
	if reboot {
		// 로그인된 게스트 계정과 다른 계정으로 연동할 경우 재로그인이 필요하므로 응답 패킷 전송전에 서버단에서 먼저 로그아웃 시킨다.
		s.Store().SetShouldNotCache(true)
		s.LockedLogout(session.LogoutReasonRelink)
	}

	c.JSON(http.StatusOK, out)
}
*/
