package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/battlefield"
	"fs1/lobbyd/social/guild"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleBattlefieldApplyResult(c *gin.Context) {
	packet := &c2l.FSocialBattlefieldApplyResult{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildBulk) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	// 보유하고 있는 mate 인지 확인
	invenStore := s.Store().Inven
	myMate := invenStore.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return
	}

	// 배치 시도
	cId := s.Store().Hero.RegServer.ClusterId
	serverId := s.Store().Hero.RegServer.ServerId
	guildName := ""
	guild := guild.GetGuildByUser(s.UserId())
	if guild != nil {
		guildName = guild.Name
	}
	chatProfileImageNo := s.Store().UserProfile.ChatProfileImageRow.No
	combatPower := (s.Store().Hero.GirlCombatPower + s.Store().Hero.LordCombatPower) / 2
	if err := battlefield.ApplyResult(cId, packet.BattlefieldZoneNo,
		int(packet.SpotIndex), s.UserId(), s.Nickname(), serverId,
		guildName, packet.MateNo, chatProfileImageNo, combatPower, packet.Win); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 배치 현황 조회
	spots, err := battlefield.GetSpots(cId, packet.BattlefieldZoneNo)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// resp
	out := &l2c.FSocialBattlefieldApplyResult{
		BattlefieldZoneNo: packet.BattlefieldZoneNo,
		SpotIndex:         int32(packet.SpotIndex),
		Win:               packet.Win,
		MateNo:            packet.MateNo,
		MySpots:           battlefield.GetUserSpots(cId, s.UserId()),
		Spots:             spots,
		Zones:             battlefield.GetZonePlacedCount(cId),
	}

	c.JSON(http.StatusOK, out)
}
*/
