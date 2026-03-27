package pvp_arena

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package pvp_arena

import (
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wpvp"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"
	"strings"

	"github.com/gin-gonic/gin"
)

func handleWin(c *gin.Context) {
	packet := &c2l.FPvpArenaWin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := handleCombat(c, packet.ArenaPackNo, packet.UserId, true)
	if yard == nil {
		return
	}

	myScoreDiff := &yard.MyArenaRecord().MyScoreDiff
	oppScoreDiff := &yard.OppArenaRecord().MyScoreDiff

	logArenaCombat(c, yard)

	out := &l2c.FPvpArenaWin{
		ArenaPackNo:  packet.ArenaPackNo,
		UserId:       packet.UserId,
		MyScoreDiff:  *myScoreDiff,
		OppScoreDiff: *oppScoreDiff,
	}

	if yard.ItemDiff() != nil {
		out.ItemStatus = witem.DiffToProtoStatus(
			yard.Session(), yard.ItemDiff(), yard.Session().Store().Inven,
		)
	}

	c.JSON(http.StatusOK, out)
}

func handleCombat(c *gin.Context,
	arenaPackNo cms.FArenaPackNo, oppId cms.FUserId, isWin bool) *wpvp.FArenaCombatYard {

	homeYard := validateAfterHome(c, arenaPackNo)
	if homeYard == nil {
		return nil
	}

	yard, srr := wpvp.HandleArenaCombatResult(homeYard.s, homeYard.packRow, oppId, isWin)
	if srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return nil
	}

	if yard.ItemDiff() != nil {
		if err := witem.ValidateDiff(c, homeYard.s, yard.ItemDiff()); err != nil {
			rtutil.JsonSerrFull(c, srr)
			return nil
		}

		if err := wdb.SaveInventory(homeYard.s.UserId(), yard.ItemDiff()); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, errors.New("cannot save inventory"))
			return nil
		}

		witem.ApplyToInventory(homeYard.s, yard.ItemDiff())
	}

	return yard
}

func logArenaCombat(c *gin.Context, yard *wpvp.FArenaCombatYard) {
	myScoreDiff := &yard.MyArenaRecord().MyScoreDiff
	oppScoreDiff := &yard.OppArenaRecord().MyScoreDiff

	s := yard.Session()
	myHero := s.Store().Hero
	myArena := s.Store().Hero.Pvp.Arena

	mySkillPreset := getHeroSkillPresetByRankingType(myHero, yard.RankingType())
	mySkillNames := getSkillNamesToLog(mySkillPreset)

	rtutil.Log(c,
		zapper.String("RankingType", yard.RankingType().String()),
		zapper.Int("MyOldScore", int(myScoreDiff.OldScore)),
		zapper.Int("MyNewScore", int(myScoreDiff.NewScore)),
		zapper.Int("OppOldScore", int(oppScoreDiff.OldScore)),
		zapper.Int("OppNewScore", int(oppScoreDiff.NewScore)),
		zapper.String("MyGirlCombatPower", num.FormatLargeFloat64(myHero.GirlCombatPower)),
		zapper.String("MyLordCombatPower", num.FormatLargeFloat64(myHero.LordCombatPower)),
		zapper.String("MySkillSlots", mySkillNames),
	)

	lp, ok := myArena.OppLp.(*lookup.FPlayer)
	if !ok {
		return
	}

	girlCombatPowerDiff := int(math.RoundToEven(myHero.GirlCombatPower - lp.GirlCombatPower))
	lordCombatPowerDiff := int(math.RoundToEven(myHero.LordCombatPower - lp.LordCombatPower))

	rtutil.Log(c,
		zapper.String("OppNickname", lp.Nickname),
		zapper.String("OppGirlCombatPower", num.FormatLargeFloat64(lp.GirlCombatPower)),
		zapper.String("OppLordCombatPower", num.FormatLargeFloat64(lp.LordCombatPower)),
		zapper.Int("GirlCombatPowerDiff", girlCombatPowerDiff),
		zapper.Int("LordCombatPowerDiff", lordCombatPowerDiff),
	)

	var lpPreset co.FLookupPreset
	if err := json.Unmarshal(lp.Preset, &lpPreset); err != nil {
		zapper.Error("Arena failed to unmarshal FLookupPreset",
			"OppId", int(yard.OppId()), "Error", err)
		return
	}

	var lpSkill co.FLookupSkill
	if err := json.Unmarshal(lp.Skill, &lpSkill); err != nil {
		zapper.Error("Arena failed to unmarshal FLookupSkill",
			"OppId", int(yard.OppId()), "Error", err)
		return
	}

	oppSkillPreset, err := getLpSkillPresetByRankingType(&lpPreset, &lpSkill, yard.RankingType())
	if err != nil {
		zapper.Warn("Arena failed to get opponent skill preset",
			"OppId", int(yard.OppId()), "Error", err)
	}

	oppSkillNames := getSkillNamesToLog(oppSkillPreset)

	rtutil.Log(c, zapper.String("OppSkillSlots", oppSkillNames))
}

func getHeroSkillPresetByRankingType(myHero *genv.FHero, rtype cms.ERankingType) *co.FSkillPreset {
	var cpSubType cms.ECpSubType
	if rtype == cms.RankingTypeArenaGirlWeekly {
		cpSubType = cms.CpSubTypeGirlSkill
	} else {
		cpSubType = cms.CpSubTypeLordSkill
	}

	pvpPreset := myHero.CpContents[cms.CpContentPvp]
	subPreset := myHero.CombatPreset.Entries[pvpPreset].SubPresets[cpSubType]
	mySkillPresets := myHero.SkillPresets
	mySkillPreset := (*mySkillPresets)[subPreset]
	return mySkillPreset
}

func getLpSkillPresetByRankingType(lpPreset *co.FLookupPreset, lpSkill *co.FLookupSkill,
	rtype cms.ERankingType) (*co.FSkillPreset, error) {

	var cpSubType cms.ECpSubType
	if rtype == cms.RankingTypeArenaGirlWeekly {
		cpSubType = cms.CpSubTypeGirlSkill
	} else {
		cpSubType = cms.CpSubTypeLordSkill
	}

	if int(cms.CpContentPvp) >= len(lpPreset.CpContents) {
		return nil, fmt.Errorf("CpContents has not enough presets: %d", len(lpPreset.CpContents))
	}

	pvpPreset := lpPreset.CpContents[cms.CpContentPvp]

	if int(pvpPreset) >= len(lpPreset.CombatPresets) {
		return nil, fmt.Errorf("CombatPresets has not enough presets: %d", len(lpPreset.CombatPresets))
	}

	if int(cpSubType) >= len(lpPreset.CombatPresets[pvpPreset].SubPresets) {
		return nil, fmt.Errorf("SubPresets has not enough presets: %d",
			len(lpPreset.CombatPresets[pvpPreset].SubPresets))
	}

	subPreset := lpPreset.CombatPresets[pvpPreset].SubPresets[cpSubType]

	for i := range lpSkill.Presets {
		skillPreset := &lpSkill.Presets[i]
		if skillPreset.Preset == subPreset {
			return skillPreset, nil
		}
	}

	return nil, fmt.Errorf("cannot find skill preset: %d", subPreset)
}

func getSkillNamesToLog(preset *co.FSkillPreset) string {
	if preset == nil {
		skillNames := make([]string, 0, cms.SkillSlotMax)
		for range cms.SkillSlotMax {
			skillNames = append(skillNames, "Empty")
		}
		return strings.Join(skillNames, ",")
	}

	skillNames := make([]string, 0, len(preset.Slots))
	for _, skillItemNo := range preset.Slots {
		skillItemRow := cms.SkillItem[skillItemNo]
		if skillItemRow == nil {
			skillNames = append(skillNames, "Empty")
		} else {
			skillNames = append(skillNames, skillItemRow.ItemNoRow.Name)
		}
	}
	return strings.Join(skillNames, ",")
}
*/
