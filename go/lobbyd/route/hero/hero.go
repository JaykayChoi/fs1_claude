package hero

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/co"
	"fs1/serr"
	"time"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/hero/status", handleStatus)
	secure.POST("/hero/weaponMastery/enchant", handleEnchantWeaponMastery)
	secure.POST("/hero/weaponMastery/reset", handleResetWeaponMastery)
	secure.POST("/hero/masekiAlchemy/startCreate", handleMasekiAlchemyStartCreate)
	secure.POST("/hero/masekiAlchemy/finishCreate", handleMasekiAlchemyFinishCreate)
	secure.POST("/hero/masekiAlchemy/enchant", handleMasekiAlchemyEnchant)
	secure.POST("/hero/lumi/setPresetName", handleLumiSetPresetName)
	secure.POST("/hero/lumi/gazua", handleLumiGazua)
	secure.POST("/hero/lumi/changeLock", handleLumiChangeLock)
	secure.POST("/hero/lumi/getLvReward", handleLumiGetLvReward)
	secure.POST("/hero/collection/unlock", handleCollectionUnlock)
	secure.POST("/hero/collection/enchantStar", handleCollectionEnchantStar)
	secure.POST("/hero/collection/enchantLv", handleCollectionEnchantLv)
}

func OnLogout(accountId cms.FAccountId, userId cms.FUserId, myHero *genv.FHero) {
	if myHero == nil {
		return
	}

	if !gconf.GoTestingCleanup {
		lookup.SaveLastLogoutUs(userId, time.Now())
	}

	myHero.CancelTalentCreation()
}

func getOrCreateHero(s *session.FSession) (*genv.FHero, bool, error) {
	userId := s.UserId()

	hero, err := wdb.GetHero(userId)
	if err == nil {
		updateHeroBySession(hero, s)
		return hero, false, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	err = wdb.CreateHero(userId)
	if err != nil {
		return nil, false, err
	}

	myHero := genv.NewHero()
	myHero.LvRow, err = cms.GetHeroLv(1)
	myHero.DarkLv = 1
	if err != nil {
		return nil, false, err
	}

	updateHeroBySession(myHero, s)

	return myHero, true, err
}

func updateHeroBySession(myHero *genv.FHero, s *session.FSession) {
	myHero.RegServer = *s.RegServer()
	myHero.UserGuild = s.UserGuild()
	myHero.LastLogoutTime = s.UserLastLogoutTime()
}

func fixHeroLvByExp(c *gin.Context, s *session.FSession) bool {
	myInven := s.Store().Inven
	if myInven == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return false
	}

	myHero := s.Store().Hero

	expItem, ok := myInven.MapByItemNo[cms.ItemNoExp]
	if !ok {
		if myHero.LvRow.Lv != 1 {
			zapper.Error("No exp item but not lv 1", "AccountId", s.NumAccountId(),
				"UserId", s.NumUserId(), "Lv", myHero.LvRow.Lv)
			rtutil.JsonSerr(c, serr.CodeGeneral)
			return false
		}
		return true
	}

	newRow := cms.GetHeroLvByExp(expItem.GetAmount())
	if newRow.Lv == myHero.LvRow.Lv {
		return true
	}

	zapper.Warn("Hero lv fix by exp", "AccountId", s.NumAccountId(), "UserId", s.NumUserId(),
		"OldLv", myHero.LvRow.Lv, "NewLv", newRow.Lv)

	myHero.LvRow = newRow
	if err := world.SaveLookupStat(s.UserId(), myHero); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return false
	}

	return true
}

func fixHeroRedisFields(c *gin.Context, s *session.FSession) bool {
	if s.Store().Hero.RegServer.ServerId.IsInvalid() {
		return true
	}

	lp, err := lookup.GetBasicPlayer(s.UserId())
	if err == nil && !shouldFixHeroRedisFields(lp, s) {
		return true
	}

	if err := lookup.SaveBasicPlayer(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return false
	}

	return true
}

func shouldFixHeroRedisFields(lp *co.FLookupBasic, s *session.FSession) bool {
	myHero := s.Store().Hero

	if lp.Lv != myHero.LvRow.Lv {
		return true
	}

	if lp.ServerId != myHero.RegServer.ServerId {
		return true
	}

	if lp.ServerFlag != myHero.RegServer.ServerFlag {
		return true
	}

	if lp.Nickname != s.Nickname() {
		return true
	}

	if lp.ChatProfileImageNo != s.ChatProfileImageNo() {
		return true
	}

	if lp.GuildId != myHero.UserGuild.GuildId {
		return true
	}

	if lp.ServerFlag&genv.ServerFlagRegisteredArena != 0 &&
		lp.GirlCombatPower != myHero.GirlCombatPower {
		return true
	}

	return false
}

func validateHeroInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	return s
}
*/
