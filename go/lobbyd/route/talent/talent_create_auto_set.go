package talent

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleCreateTalentAutoSet(c *gin.Context) {
	packet := &c2l.FTalentCreateAutoSet{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}

	myHero := s.Store().User
	talentStatus := myHero.TalentStatus

	// TODO: Check Cooltime

	// Check level
	if !wunlock.IsTalentAutoUnlocked(s.Store()) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("talent auto locked"))
		return
	}

	// Check allowd max auto create count
	row := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(myHero.DarkLv)]
	if row == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	if packet.Batch < 1 {
		err := fmt.Errorf("batch count (%d) must be greater than or equal to 1", packet.Batch)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}
	if packet.Batch > row.AutoCreateCount {
		err := fmt.Errorf("batch count (%d) is greater than allowed count (%d)", packet.Batch, row.AutoCreateCount)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	cfgProperty := packet.Property

	// Check allowed max grade
	allowedMaxGradeRange, ok := cms.MaxAllowedTalentGradeRange[int32(myHero.DarkLv)]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	if packet.Grade > allowedMaxGradeRange.GradeMax || packet.Grade < allowedMaxGradeRange.GradeMin {
		err := fmt.Errorf("grade (%s) is out of range (%s, %s)", packet.Grade.String(), allowedMaxGradeRange.GradeMin.String(), allowedMaxGradeRange.GradeMax.String())
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	// Check the length of each condition
	if len(cfgProperty.Cond1) > int(cms.TalentAutoCondCnt) || len(cfgProperty.Cond2) > int(cms.TalentAutoCondCnt) ||
		len(cfgProperty.Cond3) > int(cms.TalentAutoCondCnt) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if talentStatus.PresetInfo.AutoCfgs == nil {
		talentStatus.PresetInfo.AutoCfgs = genv.NewFTalentAutoCfgEx()
	}

	if err := wdb.UpsertTalentAutoCfg(s.UserId(), packet.Grade, packet.Batch, cfgProperty); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	talentStatus.PresetInfo.AutoCfgs.Grade = packet.Grade
	talentStatus.PresetInfo.AutoCfgs.Batch = packet.Batch
	talentStatus.PresetInfo.AutoCfgs.Cfgs[cfgProperty.Preset] = cfgProperty

	out := &l2c.FTalentCreateAutoSet{
		Grade:    packet.Grade,
		Batch:    packet.Batch,
		Property: cfgProperty,
	}

	c.JSON(http.StatusOK, out)
}
*/
