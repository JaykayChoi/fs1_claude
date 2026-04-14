package hero

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/preset"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/route/skill"
	"fs1/lobbyd/route/talent"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wpvp"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	myInven := s.Store().Inven
	if myInven == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoInven)
		return
	}

	var newlyCreated bool

	if s.Store().User == nil {
		var err error
		s.Store().User, newlyCreated, err = getOrCreateHero(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	} else {
		randSeed := s.Store().User.TalentStatus.TalentRndSeed
		if randSeed != nil {
			s.Store().User.TalentStatus.Rng.SetState(randSeed)
		}
		updateHeroBySession(s.Store().User, s)
	}

	if !fixHeroLvByExp(c, s) {
		return
	}

	if !fixHeroRedisFields(c, s) {
		return
	}

	myHero := s.Store().User

	// pvp
	if err := wpvp.RefreshStore(s); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Combat preset
	if myHero.CombatPreset == nil {
		cp, err := preset.GetCombat(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.CombatPreset = cp
	}
	// Talent
	if myHero.TalentStatus.PresetInfo == nil {
		presetInfo, err := talent.GetTalentPresetInfos(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.TalentStatus.PresetInfo = presetInfo
	}

	// Equip
	if newlyCreated {
		var err error
		myHero.Equip, err = fetchDefaultEquip(myInven)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}
	if myHero.Equip == nil {
		equip, err := witem.GetEquip(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.Equip = equip
	}

	// combat preset to equip
	world.ApplyCpToEquip(myHero.GetCpEntryByContent(cms.CpContentAdv), myHero.Equip)

	if myHero.WeaponMastery == nil {
		weaponMastery, err := getOrCreateWeaponMastery(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.WeaponMastery = weaponMastery
	}

	if myHero.MasekiAlchemy == nil {
		myMa, err := wdb.GetMasekiAlchemy(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.MasekiAlchemy = myMa
	}

	if myHero.Lumi == nil {
		myLumi, err := wdb.GetLumi(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.Lumi = myLumi
	}

	if myHero.Collection == nil {
		collection, err := wdb.GetCollection(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.Collection = collection
	}

	if myHero.SkillPresets == nil {
		skillPresets, err := skill.GetOrCreateSkillPresets(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.SkillPresets = skillPresets
	}

	if myHero.MasekiPresets == nil {
		mp, err := preset.GetMaseki(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myHero.MasekiPresets = mp
	}

	myHero.RegServer.ServerAge = int32(server.GetAge(myHero.RegServer.ServerId, time.Now()))

	rtutil.Log(c,
		zapper.Int("Lv", int(myHero.LvRow.Lv)),
		zapper.Int("DarkLv", myHero.DarkLv),
		zapper.Int("ClusterId", int(myHero.RegServer.ClusterId)),
		zapper.Int("ServerAge", int(myHero.RegServer.ServerAge)),
	)

	// Return packet
	out := &l2c.FHeroStatus{
		RegServer:       myHero.RegServer,
		Lv:              myHero.LvRow.Lv,
		GirlCombatPower: myHero.GirlCombatPower,
		LordCombatPower: myHero.LordCombatPower,
		DarkLv:          int32(myHero.DarkLv),
		PaidInstallment: int32(myHero.PaidInstallment),
		TalentPresets:   genv.ToProtoTalentPresets(myHero.TalentStatus.PresetInfo.TalentPresets),
		Equip:           genv.ToProtoEquip(myHero.Equip),
		WeaponMastery:   genv.ToProtoWeaponMastery(myHero.WeaponMastery),
		MasekiAlchemy:   genv.ToProtoMasekiAlchemy(myHero.MasekiAlchemy),
		LumiLv:          myHero.Lumi.FLumiLv,
		Collection:      container.MapToSlice(myHero.Collection.Entries),
		SkillPresets:    genv.ToProtoSkillPresets(*myHero.SkillPresets),
		MasekiPresets:   genv.ToProtoMasekiPresets(myHero.MasekiPresets.Presets[:]),
		LumiPresets:     myHero.Lumi.Presets[:],
		CombatPresets:   genv.ToProtoCombatPresets(myHero.CombatPreset),
		CpContents:      myHero.CpContents,
	}
	if myHero.TalentStatus.PresetInfo.AutoCfgs != nil {
		out.TalentAutoCfg = talent.ToProtoTalentAutoCfg(*myHero.TalentStatus.PresetInfo.AutoCfgs)
	}

	c.JSON(http.StatusOK, out)
}

func fetchDefaultEquip(myInven *genv.FInven) (*genv.FEquip, error) {
	if _, ok := myInven.MapByItemNo[world.MagicDefaultEquip.ItemNo]; !ok {
		return nil, fmt.Errorf("have no default magic equip item")
	}
	if _, ok := myInven.MapByItemNo[world.PhysicalDefaultEquip.ItemNo]; !ok {
		return nil, fmt.Errorf("have no default physical equip item")
	}

	// equips 테이블에는 외형 정보가 없습니다.
	ret := genv.ToEquip(&world.DefaultEquipNos)
	return ret, nil
}
*/
