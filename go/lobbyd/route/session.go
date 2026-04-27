package route

import (
	"fs1/cms"
	"fs1/common/websvc"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/auth"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"

	// FS1: CMS/Proto 타입 미생성으로 게임 시스템 라우트 주석 처리. 차후 복원 예정.
	// "fs1/lobbyd/route/adv"
	"fs1/lobbyd/route/cheat"
	"fs1/lobbyd/route/crew"
	"fs1/lobbyd/route/facility"
	"fs1/lobbyd/route/user"
	// "fs1/lobbyd/route/checkin"
	// "fs1/lobbyd/route/dg"
	// "fs1/lobbyd/route/hero"
	// "fs1/lobbyd/route/hunt"
	"fs1/lobbyd/route/item"
	// "fs1/lobbyd/route/job"
	// "fs1/lobbyd/route/mail"
	// "fs1/lobbyd/route/mate"
	// "fs1/lobbyd/route/user"
	// "fs1/lobbyd/route/preset"
	// "fs1/lobbyd/route/pvp"
	// "fs1/lobbyd/route/shop"
	// "fs1/lobbyd/route/skill"
	// "fs1/lobbyd/route/social"
	// "fs1/lobbyd/route/summon"
	// "fs1/lobbyd/route/talent"
	// "fs1/lobbyd/route/track"
	// "fs1/lobbyd/world/wpvp"

	"github.com/gin-gonic/gin"
)

func RouteSession(w *websvc.FWebSvc) {
	session.Init()
	auth.Route(w)
	// social.Route(w)
	w.Engine().POST("/ping", handlePing)
	w.Engine().POST("/serviceStatus", handleServiceStatus)

	// define APIs for secure group - 401 if session id is invalid
	secure := w.Engine().Group("/secure", session.AuthRequired)
	{
		secure.POST("/verify", handleVerify)
		auth.SecureRoute(secure)

		// FS1: 게임 시스템 라우트 주석 처리. 차후 복원 예정.
		// adv.Route(secure)
		// hunt.Route(secure)
		// hero.Route(secure)
		user.Route(secure)
		item.RouteStatus(secure)
		facility.RouteStatus(secure)
		crew.RouteStatus(secure)
		// item.Route(secure)
		// talent.Route(secure)
		// skill.Route(secure)
		// preset.Route(secure)
		// summon.Route(secure)
		// job.Route(secure)
		// social.SecureRoute(secure)
		// mail.Route(secure)
		// mate.Route(secure)
		// dg.Route(secure)
		// shop.Route(secure)
		// checkin.Route(secure)
		// track.Route(secure)
		// pvp.Route(secure)

		if gconf.CheatEnabled {
			cheat.Route(secure)
		}
	}

	session.RegisterLogoutHandler(routerLogoutHandler)
}

func handleVerify(c *gin.Context) {
	s := session.Default(c)

	// s.IsAuthorized() guaranteed

	// no need to get empty JSON

	out := &l2c.FVerify{
		Status:          "valid",
		SessionId:       s.Id(),
		AccountId:       s.AccountId(),
		DevAccount:      s.Account().DevAccount,
		CreatedDeviceId: s.Account().CreatedDeviceId.String(),
		CreatedTime:     s.Account().CreatedTime.Format("2006-01-02 15:04:05.000"),
		CreatedPlatform: s.Account().CreatedPlatform,
		Cached:          s.Store().Cached(),
	}

	c.JSON(http.StatusOK, out)
}

func handlePing(c *gin.Context) {
	packet := &c2l.FPing{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// loosely check authorization
	s := session.Default(c)
	if s.SafeAccountId() == cms.AccountIdInvalid {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	out := &l2c.FPong{
		ClientUs: packet.CurrentUs,
		ServerUs: cms.FI64Id(time.Now().Unix()),
	}

	c.JSON(http.StatusOK, out)
}

func handleServiceStatus(c *gin.Context) {
	packet := &c2l.FServiceStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	cvar := gconf.Var()

	out := &l2c.FServiceStatus{
		ToggleContents: gconf.ToProtoToggleContents(),
		// ForbiddenShopNos: cvar.ForbiddenShopNoArr, // FS1: CMS 타입 미생성
		ClientCacheJsons: cvar.ProtoClientCacheJsons,
	}

	c.JSON(http.StatusOK, out)
}

func routerLogoutHandler(s *session.FSession) {
	/*
		hero.OnLogout(s.AccountId(), s.UserId(), s.Store().User)
		hunt.PauseHuntBySystem(s, s.Store().HuntContent.Hunt)
		dg.OnLogout(s)
		wpvp.OnLogout(s)

		// prevent test data from being saved
		if !gconf.GoTestingStarted {
			world.UpdateHeroStat(s, true)
		}

		if s.Store().ShouldNotCache() {
			return
		}

		// reset store by logout here
		if ranking := s.Store().Ranking; ranking != nil {
			for i := range ranking.Entries {
				ranking.Entries[i].MyRefreshTime = time.Time{}
				ranking.Entries[i].TopRefreshTime = time.Time{}
			}
		}
	*/
}
