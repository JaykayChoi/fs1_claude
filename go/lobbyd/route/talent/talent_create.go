package talent

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"strings"
	"time"

	"github.com/gin-gonic/gin"
)

func handleCreateTalent(c *gin.Context) {
	packet := &c2l.FTalentCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}

	myHero := s.Store().Hero
	talentStatus := myHero.TalentStatus

	// Check if previous talent candidate exists
	if talentStatus.TalentCandi != nil {
		rtutil.JsonSerr(c, serr.CodeUnconfirmedTalentExists)
		return
	}

	if gconf.PanicTestCreateTalent &&
		strings.HasPrefix(s.Account().DevAccount, gconf.PanicTestDevAccountPrefix) {
		panic("test panic of handleCreateTalent")
	}

	if len(talentStatus.GradesOfDroppedTalents) > 0 {
		rtutil.JsonSerr(c, serr.CodeUnconfirmedTalentRewardExists)
		return
	}

	if err := talentStatus.CheckCreationCooltime(); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTalentCreateCooltime, err)
		return
	}

	// Check if there is no previous talent candidate, create one
	myInven := s.Store().Inven
	_, err := witem.CheckCost(myInven, cms.ItemNoDarkEnergy, int(cms.TalentCreateCost))
	if err != nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientDarkEnergy)
		return
	}

	talent, _, err := createTalent(myHero.TalentStatus.Rng, myHero.LvRow.Lv, int32(myHero.DarkLv))
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	talentStatus.SetLastReqTime(time.Now())
	talentStatus.TalentCandi = talent
	talentStatus.GradesOfDroppedTalents = nil

	out := &l2c.FTalentCreate{
		TalentCandi: *talent,
	}

	c.JSON(http.StatusOK, out)
}
*/
