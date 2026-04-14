package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleGuildStatus(c *gin.Context) {
	packet := &c2l.FSocialGuildStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guildId := guild.GetGuildIdByUser(s.UserId())
	s.Store().User.UserGuild.GuildId = guildId

	if guildId.IsInvalid() {
		c.JSON(http.StatusOK, &l2c.FSocialGuildStatus{})
		return
	}

	guildDailyRc := world.ResetCounter(cms.ResetContentGuildDaily)

	if gconf.IsToggleContentOn(cms.ToggleContentGuildBulk) {
		// 공동 구매 정산 확인
		if err := guild.CheckBulkResetCounter(s.UserId()); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		// 공동 구매 캐시백 로드
		if s.Store().User.UserGuild.GuildBulkCashbackResetCounter != int32(guildDailyRc) {
			cashback, err := wdb.GetUserGuildBulkCashback(s.UserId())
			if err != nil {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
				return
			}
			s.Store().User.UserGuild.GuildBulkCashback = int32(cashback)
			s.Store().User.UserGuild.GuildBulkCashbackResetCounter = int32(guildDailyRc)
		}
	}

	// get guild
	retGuild := guild.GetProtoGuild(s.Store().User.RegServer.ServerId, guildId)
	if retGuild.GuildId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodeGuildNotFound)
		return
	}

	assumedMaster := tryAssumeMaster(s.UserId(), &retGuild)

	// resp
	donateCount := s.Store().User.UserGuild.GuildDonationCount
	if s.Store().User.UserGuild.GuildDonationResetCounter != int32(guildDailyRc) {
		donateCount = 0
	}
	joinedToday := false
	guildJoinDailyResetCounter := guild.GetUserGuildJoinDailyResetCounter(s.UserId())
	if guildJoinDailyResetCounter == int32(guildDailyRc) {
		joinedToday = true
	}

	rtutil.Log(c,
		zapper.Bool("AssumedMaster", assumedMaster),
		zapper.Bool("JoinedToday", joinedToday),
	)

	out := &l2c.FSocialGuildStatus{
		Guild:         retGuild,
		DonationCount: donateCount,
		JoinedToday:   joinedToday,
		BulkCashback:  s.Store().User.UserGuild.GuildBulkCashback,
		AssumedMaster: assumedMaster,
	}

	c.JSON(http.StatusOK, out)
}

func tryAssumeMaster(userId cms.FUserId, protoGuild *co.FGuild) bool {
	if protoGuild.MasterUserId == userId {
		return false
	}

	curMasterIndex := -1
	for i := range protoGuild.Members {
		if protoGuild.Members[i].UserId == protoGuild.MasterUserId {
			curMasterIndex = i
			break
		}
	}

	if curMasterIndex == -1 {
		return false
	}

	curMaster := &protoGuild.Members[curMasterIndex]
	curMasterLastLogoutTime := time.Unix(int64(curMaster.LastLogoutUs), 0)

	now := time.Now()
	durationSinceLastLogout := now.Sub(curMasterLastLogoutTime)
	if durationSinceLastLogout < gconf.GameRule.GuildViceAssumeMasterAfter {
		return false
	}

	isVice := false
	for _, viceId := range protoGuild.ViceUserIds {
		if viceId == userId {
			isVice = true
			break
		}
	}

	var assumedMaster bool

	if isVice {
		assumedMaster = guild.AssumeMaster(userId, protoGuild)
	} else if durationSinceLastLogout < gconf.GameRule.GuildMemberAssumeMasterAfter {
		return false
	} else {
		assumedMaster = guild.AssumeMaster(userId, protoGuild)
	}

	if assumedMaster {
		notifier.SendAssumeGuildMaster(userId, curMaster.UserId, curMaster.Nickname)
	}

	return assumedMaster
}
*/
