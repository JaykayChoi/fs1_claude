package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildBulkNego(c *gin.Context) {
	packet := &c2l.FSocialGuildBulkNego{}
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

	// 길드 가입한 날에는 공동 구매 불가
	joinRc := guild.GetUserGuildJoinDailyResetCounter(s.UserId())
	curRc := world.ResetCounter(cms.ResetContentGuildDaily)
	if joinRc == int32(curRc) {
		rtutil.JsonSerr(c, serr.CodeGuildJoinDayRestricted)
		return
	}

	guild, err := guild.BulkNego(s.UserId())
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGuildBulkNego, 1, 0, 0, trackDiff)
	if err := wdb.SaveTrackDiff(s.UserId(), trackDiff); err != nil {
		// 실패하면 경고만 찍고 마무리
		zapper.Warn("Failed to save track diff for guild bulk nego",
			"UserId", int(s.UserId()), "Error", err)
		// trackDiff 초기화
		trackDiff = genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	} else {
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	// resp
	out := &l2c.FSocialGuildBulkNego{
		Guild:     guild,
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
