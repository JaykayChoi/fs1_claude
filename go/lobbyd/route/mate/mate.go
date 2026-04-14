package mate

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrInvalidPresetFlag = errors.New("invalid preset flag")
var gErrInvalidMateSlotsLen = errors.New("invalid mate slots length")
var gErrNoCos = errors.New("no costume")
var gErrItemNotMateSkill = errors.New("item is not mate skill")
var gErrSkillSlotOutOfBound = errors.New("skill slot out of bound")
var gErrNoMateSkill = errors.New("no mate skill")
var gErrMateSkillSlotTypeMismatch = errors.New("mate skill slot type mismatch")
var gErrNoItem = errors.New("no item")
var gErrUndefinedEnchantItem = errors.New("undefined enchant item")
var gErrNoGearForMate = errors.New("no gear defined for mate")
var gErrInvalidGearSlotType = errors.New("invalid gear slot type")

func Route(secure *gin.RouterGroup) {
	secure.POST("/mate/status", handleStatus)
	secure.POST("/mate/setPresetName", handleSetPresetName)
	secure.POST("/mate/setPresetFlag", handleSetPresetFlag)
	secure.POST("/mate/setPresetSlots", handleSetPresetSlots)
	secure.POST("/mate/wearCos", handleWearCos)
	secure.POST("/mate/buyCos", handleBuyCos)
	secure.POST("/mate/setSpCoolSec", handleSetSpCoolSec)
	secure.POST("/mate/setPlacement", handleSetPlacement)
	secure.POST("/mate/learnSkill", handleLearnSkill)
	secure.POST("/mate/enchantSkill", handleEnchantSkill)
	secure.POST("/mate/resetSkill", handleResetSkill)
	secure.POST("/mate/resetSkillAll", handleResetSkillAll)
	secure.POST("/mate/setSkillSlot", handleSetSkillSlot)
	secure.POST("/mate/unsetSkillSlot", handleUnsetSkillSlot)
	secure.POST("/mate/enchantGear", handleEnchantGear)
	secure.POST("/mate/resetGear", handleResetGear)
	secure.POST("/mate/resetGearAll", handleResetGearAll)
	secure.POST("/mate/enchant", handleEnchant)
	secure.POST("/mate/enchantMaxLv", handleEnchantMaxLv)
	secure.POST("/mate/commonLvUp", handleCommonLvUp)
	secure.POST("/mate/duelLvUp", handleDuelLvUp)
}

func handleStatus(c *gin.Context) {
	packet := &c2l.FMateStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if s.Store().Inven == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoInven)
		return
	}

	if s.Store().MateReg == nil {
		myMateReg, err := wdb.GetMateReg(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		err = wdb.LoadMates(s.UserId(), s.Store().Inven.MapByMateNo)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().MateReg = myMateReg
	}

	rtutil.Log(c, zapper.Int("MateCount", len(s.Store().Inven.MapByMateNo)),
		zapper.Int("MateSkillCount", len(s.Store().Inven.MapByMateSkillNo)))

	out := &l2c.FMateStatus{
		Lv:              s.Store().MateReg.LvRow.Lv,
		DuelLv:          int32(s.Store().MateReg.DuelLv),
		Presets:         genv.ToProtoMatePresets(s.Store().MateReg.Presets[:]),
		Mates:           genv.ToProtoMates(s.Store().Inven.MapByMateNo),
		MateSkillsCount: int32(len(s.Store().Inven.MapByMateSkillNo)),
	}

	c.JSON(http.StatusOK, out)
}

func handleSetPresetName(c *gin.Context) {
	packet := &c2l.FMateSetPresetName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSetPresetName(c, packet)
	if s == nil {
		return
	}

	myMate := s.Store().MateReg
	entry := &myMate.Presets[packet.Preset]

	if err := wdb.SaveMatePresetName(s.UserId(), entry, packet.Name); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.Name = packet.Name
	entry.IsLoaded = true

	world.SetHeroStatDirty(s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.String("Name", packet.Name))

	out := &l2c.FMateSetPresetName{
		Preset: packet.Preset,
		Name:   packet.Name,
	}

	c.JSON(http.StatusOK, out)
}

func handleSetPresetFlag(c *gin.Context) {
	packet := &c2l.FMateSetPresetFlag{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSetPresetFlag(c, packet)
	if s == nil {
		return
	}

	myMate := s.Store().MateReg
	entry := &myMate.Presets[packet.Preset]

	if err := wdb.SaveMatePresetFlag(s.UserId(), entry, packet.Flag); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.IsLoaded = true
	entry.Flag = packet.Flag

	world.SetHeroStatDirty(s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Bool("AutoSwitch", packet.Flag&genv.MatePresetFlagAutoSwitch != 0))

	out := &l2c.FMateSetPresetFlag{
		Preset: packet.Preset,
		Flag:   packet.Flag,
	}

	c.JSON(http.StatusOK, out)
}

func handleSetPresetSlots(c *gin.Context) {
	packet := &c2l.FMateSetPresetSlots{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSetPresetSlots(c, packet)
	if s == nil {
		return
	}

	myMate := s.Store().MateReg
	entry := &myMate.Presets[packet.Preset]

	if err := wdb.SaveMatePresetSlots(s.UserId(), entry,
		packet.GirlSlots, packet.LordSlots); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.IsLoaded = true
	copy(entry.GirlSlots, packet.GirlSlots)
	copy(entry.LordSlots, packet.LordSlots)

	world.SetHeroStatDirty(s, genv.UserStatFlagMate)

	out := &l2c.FMateSetPresetSlots{
		Preset:    packet.Preset,
		GirlSlots: packet.GirlSlots,
		LordSlots: packet.LordSlots,
	}

	c.JSON(http.StatusOK, out)
}

func validateSetPresetName(c *gin.Context, packet *c2l.FMateSetPresetName) *session.FSession {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return nil
	}

	return s
}

func validateSetPresetFlag(c *gin.Context, packet *c2l.FMateSetPresetFlag) *session.FSession {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if packet.Flag < 0 || packet.Flag > genv.MatePresetFlagAll {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidPresetFlag)
		return nil
	}

	return s
}

func validateSetPresetSlots(c *gin.Context, packet *c2l.FMateSetPresetSlots) *session.FSession {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if !validatePresetSlots(c, s, packet.GirlSlots) {
		return nil
	}

	if !validatePresetSlots(c, s, packet.LordSlots) {
		return nil
	}

	return s
}

func validateMateInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !wunlock.IsMateUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return s
}

func validatePresetSlots(c *gin.Context, s *session.FSession, slots []cms.FMateNo) bool {
	if len(slots) != int(cms.MateSlotMax) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidMateSlotsLen)
		return false
	}

	myInven := s.Store().Inven

	for i, mateNo := range slots {
		if mateNo.IsInvalid() {
			continue
		}
		if !wunlock.IsMateSlotUnlocked(i, s.Store()) {
			rtutil.JsonSerr(c, serr.CodeUnlockFirst)
			return false
		}

		myMate := myInven.MapByMateNo[mateNo]
		if myMate == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
			return false
		}

		if !wunlock.IsMatePlacementUnlocked(myMate.Item.Row.MateNoRow, s.Store()) {
			rtutil.JsonSerr(c, serr.CodeUnlockFirst)
			return false
		}
	}

	return true
}
*/
