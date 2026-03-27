package talent

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleSetPresetName(c *gin.Context) {
	packet := &c2l.FTalentPresetNameSet{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return
	}

	myTalentStatus := s.Store().Hero.TalentStatus
	myTalentStatus.PrepareTalentPresetIfnotExists(packet.Preset)

	talentPreset := myTalentStatus.PresetInfo.TalentPresets[packet.Preset]

	if err := wdb.UpsertTalentPresetName(s.UserId(), packet.Preset, packet.Name); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	talentPreset.Name = packet.Name

	world.SetHeroStatDirty(s, genv.HeroStatFlagTalent)

	out := &l2c.FTalentPresetNameSet{
		Preset: packet.Preset,
		Name:   talentPreset.Name,
	}

	c.JSON(http.StatusOK, out)
}

func handleUnsetPresetName(c *gin.Context) {
	packet := &c2l.FTalentPresetNameUnset{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return
	}

	myTalentPresets := s.Store().Hero.TalentStatus.PresetInfo.TalentPresets
	talentPreset := myTalentPresets[packet.Preset]

	if talentPreset == nil {
		err := fmt.Errorf("Non existing talent preset %d", packet.Preset)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if err := wdb.ClearTalentPresetName(s.UserId(), packet.Preset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	talentPreset.Name = ""

	world.SetHeroStatDirty(s, genv.HeroStatFlagTalent)

	out := &l2c.FTalentPresetNameUnset{
		Preset: packet.Preset,
	}

	c.JSON(http.StatusOK, out)
}
*/
