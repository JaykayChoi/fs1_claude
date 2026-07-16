package route

import (
	"fs1/cms"
	"fs1/common/websvc"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"fs1/cvar"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/auction"
	"fs1/lobbyd/route/auth"
	"fs1/lobbyd/route/cheat"
	"fs1/lobbyd/route/crew"
	"fs1/lobbyd/route/facility"
	"fs1/lobbyd/route/fleet"
	"fs1/lobbyd/route/friend"
	"fs1/lobbyd/route/guild"
	"fs1/lobbyd/route/item"
	"fs1/lobbyd/route/mail"
	"fs1/lobbyd/route/port"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/route/user"

	"fs1/lobbyd/route/town"
	"fs1/lobbyd/route/track"
	"fs1/lobbyd/route/trade"
	"fs1/lobbyd/session"

	"github.com/gin-gonic/gin"
)

func RouteSession(w *websvc.FWebSvc) {
	session.Init()
	auth.Route(w)
	w.Engine().POST("/ping", handlePing)
	w.Engine().POST("/serviceStatus", handleServiceStatus)

	// define APIs for secure group - 401 if session id is invalid
	secure := w.Engine().Group("/secure", session.AuthRequired)
	{
		secure.POST("/verify", handleVerify)
		auth.SecureRoute(secure)

		user.Route(secure)
		item.Route(secure)
		facility.Route(secure)
		crew.Route(secure)
		fleet.Route(secure)
		mail.Route(secure)
		guild.Route(secure)
		friend.Route(secure)
		// FS1: social/shop/checkin 미구현
		port.Route(secure) // MUST be immediately before track.Route — port/status loads before track/status in the sweep
		track.Route(secure)
		trade.Route(secure)
		town.Route(secure)
		auction.Route(secure)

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

	// ServerUnixSec is the only field — the client uses it to refresh its
	// GameClock server-time diff. ClientUnixSec echo was removed; kaiju, the only
	// previous consumer of the echo, now tracks its own send-time locally.
	out := &l2c.FPong{
		ServerUnixSec: cms.FI64Id(time.Now().Unix()),
	}

	c.JSON(http.StatusOK, out)
}

func handleServiceStatus(c *gin.Context) {
	packet := &c2l.FServiceStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	cv := cvar.Var()

	out := &l2c.FServiceStatus{
		ClientCacheJsons: cv.ProtoClientCacheJsons,
	}

	c.JSON(http.StatusOK, out)
}

func routerLogoutHandler(s *session.FSession) {
	if s.Store().ShouldNotCache() {
		return
	}
	// FS1: ranking store reset 미구현
}
