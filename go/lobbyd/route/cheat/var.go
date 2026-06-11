package cheat

import (
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

const (
	cheatOn  = "cheat is ON"
	cheatOff = "cheat is OFF"
)

func handleSetBoolVar(c *gin.Context) {
	// Process-global cheat flags (BypassConsumeCash, …) must only be flippable by a
	// dev account, exactly like every sibling cheat handler. Without this gate a
	// non-dev session on a cheat-enabled build could toggle them.
	if validateCheatInProgress(c) == nil {
		return
	}

	packet := &c2l.FCheatSetBoolVar{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	switch packet.Var {
	case "SpawnUnique":
		gconf.CheatSpawnUnique.Store(packet.On)
	case "SpawnRare":
		gconf.CheatSpawnRare.Store(packet.On)
	case "BypassConsumeCash":
		gconf.CheatBypassConsumeCash.Store(packet.On)
	case "BypassConsumeAd":
		gconf.CheatBypassConsumeAd.Store(packet.On)
	case "BypassDgAntLock":
		gconf.CheatBypassDgAntLock.Store(packet.On)
	case "BypassDgAntInvestPack":
		gconf.CheatBypassDgAntInvestPack.Store(packet.On)
	case "BypassTicketWaitTime":
		gconf.CheatBypassTicketWaitTime.Store(packet.On)
	case "BypassDgEventLock":
		gconf.CheatBypassDgEventLock.Store(packet.On)
	case "CheatBypassOAuth":
		gconf.CheatBypassOAuth.Store(packet.On)
	case "CheatBypassEmailCodeSend":
		gconf.CheatBypassEmailCodeSend.Store(packet.On)
	case "BypassArenaRestriction":
		gconf.CheatBypassArenaRestriction.Store(packet.On)
	case "BypassMonthlySchedule":
		gconf.CheatBypassMonthlySchedule.Store(packet.On)
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	out := l2c.FCheatSet{}
	if packet.On {
		out.Msg = packet.Var + ": " + cheatOn
	} else {
		out.Msg = packet.Var + ": " + cheatOff
	}

	rtutil.Log(c, zapper.String("Var", packet.Var), zapper.Bool("On", packet.On))

	c.JSON(http.StatusOK, out)
}
