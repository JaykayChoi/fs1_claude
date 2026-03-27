package skill

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleSetPresetName(c *gin.Context) {
	packet := &c2l.FSkillSetPresetName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSkillPresetInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if !cms.IsValidSkillPreset(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrPresetIsOutOfBound)
		return
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return
	}

	mySkillPresets := s.Store().Hero.SkillPresets
	skillPreset := (*mySkillPresets)[packet.Preset]

	if skillPreset == nil {
		skillPreset = &co.FSkillPreset{
			Preset: packet.Preset,
			Name:   packet.Name,
			Slots:  make([]cms.FSkillItemNo, cms.SkillSlotMax),
		}
	}

	if err := wdb.UpsertSkillPreset(s.UserId(), skillPreset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	skillPreset.Name = packet.Name
	(*mySkillPresets)[packet.Preset] = skillPreset

	world.SetHeroStatDirty(s, genv.HeroStatFlagSkill)

	out := &l2c.FSkillSetPresetName{
		Preset: skillPreset.Preset,
		Name:   skillPreset.Name,
	}

	c.JSON(http.StatusOK, out)
}

func handleUnsetPresetName(c *gin.Context) {
	packet := &c2l.FSkillUnsetPresetName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSkillPresetInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if !cms.IsValidSkillPreset(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrPresetIsOutOfBound)
		return
	}

	mySkillPresets := s.Store().Hero.SkillPresets
	skillPreset := (*mySkillPresets)[packet.Preset]

	if skillPreset == nil {
		err := fmt.Errorf("Non existing skill preset %d", packet.Preset)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if err := wdb.ClearSkillPresetName(s.UserId(), packet.Preset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	skillPreset.Name = ""

	world.SetHeroStatDirty(s, genv.HeroStatFlagSkill)

	out := &l2c.FSkillUnsetPresetName{
		Preset: skillPreset.Preset,
	}

	c.JSON(http.StatusOK, out)
}
*/
