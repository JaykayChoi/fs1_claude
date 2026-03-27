package talent

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleCreateTalentAuto(c *gin.Context) {
	packet := &c2l.FTalentCreateAuto{}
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

	if talentStatus.PresetInfo.AutoCfgs == nil {
		rtutil.JsonSerr(c, serr.CodeNoTalentAutoSetting)
		return
	}

	if !wunlock.IsTalentAutoUnlocked(s.Store()) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("talent auto locked"))
		return
	}

	// Check if previous talent candidate exists
	if talentStatus.TalentCandi != nil {
		rtutil.JsonSerr(c, serr.CodeUnconfirmedTalentExists)
		return
	}

	if len(talentStatus.GradesOfDroppedTalents) > 0 {
		rtutil.JsonSerr(c, serr.CodeUnconfirmedTalentRewardExists)
		return
	}

	// Check Cooltime
	if err := talentStatus.CheckCreationCooltime(); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTalentCreateCooltime, err)
		return
	}

	// Check cost
	myInven := s.Store().Inven

	hasCnt := witem.CountByNo(myInven, cms.ItemNoDarkEnergy)
	allowedBatch := hasCnt / int(cms.TalentCreateCost)
	if allowedBatch <= 0 {
		rtutil.JsonSerr(c, serr.CodeInsufficientDarkEnergy)
		return
	}
	allowedBatch = num.Min(allowedBatch, int(talentStatus.PresetInfo.AutoCfgs.Batch))

	var talentCandi *co.FTalent

	// Keep random number generator
	rndSeed := talentStatus.Rng.State()

	collectPreset := myHero.GetCurrentTalentPreset(packet.Stance)
	autoSettingGrade := talentStatus.PresetInfo.AutoCfgs.Grade
	autoSetting := talentStatus.PresetInfo.AutoCfgs.Cfgs[collectPreset]

	gradesOfDroppedTalents := make([]cms.ETalentGradeType, 0)
	for i := 0; i < allowedBatch; i++ {
		talent, randStatTypes, err := createTalent(myHero.TalentStatus.Rng, myHero.LvRow.Lv, int32(myHero.DarkLv))
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		if checkAutoSetting(autoSettingGrade, autoSetting, talent, randStatTypes) {
			talentCandi = talent
			break
		}
		gradesOfDroppedTalents = append(gradesOfDroppedTalents, talent.Grade)
	}

	talentStatus.SetLastReqTime(time.Now())
	talentStatus.TalentCandi = talentCandi
	talentStatus.TalentRndSeed = rndSeed
	talentStatus.GradesOfDroppedTalents = gradesOfDroppedTalents

	out := &l2c.FTalentCreateAuto{}
	if talentCandi != nil {
		out.TalentCandi = *talentCandi
	}

	c.JSON(http.StatusOK, out)
}
*/
