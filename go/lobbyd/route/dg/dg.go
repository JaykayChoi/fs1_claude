package dg

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/genv"
	dg_ant "fs1/lobbyd/route/dg/ant"
	dg_event "fs1/lobbyd/route/dg/event"
	dg_guild "fs1/lobbyd/route/dg/guild"
	dg_main "fs1/lobbyd/route/dg/main"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/dg/status", handleStatus)
	dg_ant.Route(secure)
	dg_event.Route(secure)
	dg_main.Route(secure)
	dg_guild.Route(secure)
}

func OnLogout(s *session.FSession) {
	if s == nil {
		return
	}
	dg_event.OnLogout(s)
	dg_main.OnLogout(s)
}

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	myInven := s.Store().Inven
	myHero := s.Store().Hero
	if myInven == nil || myHero == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	myDungeon := s.Store().Dungeon
	if myDungeon == nil {
		myDungeon = genv.NewDungeon()
		s.Store().Dungeon = myDungeon

		// 개미굴 던전 status
		if err := dg_ant.GetDgAnts(s.UserId(), myHero, myInven, myDungeon); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		if err := dg_ant.PostAntLoad(s, myHero, myDungeon); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		// 메인 던전 status
		if err := dg_main.GetDgMains(s.UserId(), myHero, myInven, myDungeon); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		dg_main.PostDgMainLoad(s, myHero, myDungeon)
	} else {
		// 메모리상의 개미굴 도전 보상 초기화
		dg_ant.TryResetWeeklyAndGetRank(s.UserId(), myHero, myDungeon)
	}

	// 길드레이드는 로그인시 status를 호출하지 않고 길드 레이드 ui에서 클릭시 호출한다. 따라서 여기서는 주간 리셋 여부만 시도한다.
	guild.TryResetGuildRaid()

	out := &l2c.FDgStatus{
		DgAntStatus: co.FDgAntStatus{
			AntScores:   myDungeon.Ants.ToProtoAntScores(),
			AntQuests:   myDungeon.Ants.ToProtoAntQuests(),
			AntCampers:  myDungeon.Ants.ToProtoAntCampers(),
			IdleCampers: dg_ant.ToProtoIdleCampers(myDungeon.CampingRecoveryInfos),
			Trainings:   genv.ToProtoTrainings(myDungeon.Trainings),
			Facilities:  genv.ToProtoFacilities(myDungeon.Facilities),
			Shelter:     myDungeon.Shelter.ToProto(),
		},
		DgMainStatus: co.FDgMainStatus{
			DgMains: myDungeon.Mains.ToProto(),
		},
	}

	c.JSON(http.StatusOK, out)
}
*/
