package skill

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrPresetIsOutOfBound = errors.New("Preset is out of bound")
var gErrSlotIsOutOfBound = errors.New("Slot is out of bound")

func handleSetPreset(c *gin.Context) {
	packet := &c2l.FSkillSetPreset{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSkillPresetInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	myInven := s.Store().Inven
	mySkillPresets := s.Store().Hero.SkillPresets

	// check validity of parameter

	if !cms.IsValidSkillPreset(packet.SkillPreset.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrPresetIsOutOfBound)
		return
	}

	for slot, skillItemNo := range packet.SkillPreset.Slots {
		if skillItemNo == cms.SkillItemNoInvalid {
			continue
		}

		// 클라이언트에서 슬롯을 모두 보내기 때문에 값이 있는 슬롯만 언락을 검사한다.
		if !wunlock.IsSkillSlotUnlocked(slot, s.Store()) {
			rtutil.JsonSerr(c, serr.CodeUnlockFirst)
			return
		}

		if _, ok := myInven.MapBySkillItemNo[skillItemNo]; !ok {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrSlotIsOutOfBound)
			return
		}
	}

	if err := wdb.UpsertSkillPreset(s.UserId(), &packet.SkillPreset); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	(*mySkillPresets)[packet.SkillPreset.Preset] = &packet.SkillPreset

	world.SetHeroStatDirty(s, genv.HeroStatFlagSkill)

	out := &l2c.FSkillSetPreset{
		SkillPreset: *((*mySkillPresets)[packet.SkillPreset.Preset]),
	}

	c.JSON(http.StatusOK, out)
}
*/
