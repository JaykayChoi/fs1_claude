package cms_test

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/zapper"
	"os"
	"testing"
)

var gVeryVerbose bool
var gLocale string

func TestDefault(t *testing.T) {
	gLocale = "ko"
	if err := cms.Init("", gLocale); err == nil {
		zapper.Debug("Loading done")

		// t.Run("AdvStage", testAdvStage)
		// t.Run("AdvWave", testAdvWave)
		// t.Run("DgWave", testDgWave)
		// t.Run("Mon", testMon)
		// t.Run("EmptyAreaBoss", testEmptyAreaBoss)
		// t.Run("ItemConsts", testItemConsts)
		// t.Run("ItemType", testItemType)
		// t.Run("Collection", testCollection)
		// t.Run("Hunt", testHunt)
		// t.Run("Talent", testTalent)
		// t.Run("Equip", testEquip)
		// t.Run("Summon", testSummon)
		// t.Run("JobAwak", testJobAwak)
		// t.Run("WeaponMastery", testWeaponMastery)
		// t.Run("Maseki", testMaseki)
		// t.Run("Lumi", testLumi)
		// t.Run("Mate", testMate)
		// t.Run("SkillItem", testSkillItem)
		// t.Run("Shop", testShop)
		// t.Run("Mail", testMail)
		// t.Run("DailyReward", testDailyReward)
		// t.Run("ContentStatLimit", testContentStatLimit)
		// t.Run("Coupon", testCoupon)
		// t.Run("ContentTicket", testContentTicket)
		// t.Run("TimeReward", testTimeReward)
		// t.Run("Ranking", testRanking)
		// t.Run("Arena", testArena)
		// t.Run("Roulette", testRoulette)
		// t.Run("Unlock", testUnlock)
		// t.Run("Event", testEvent)
		// t.Run("Pass", testPass)
		// t.Run("Festival", testFestival)
		// t.Run("DgAnt", testDgAnt)
		// t.Run("DgEnchant", testDgEnchant)
		// t.Run("DgRaid", testDgRaid)
		// t.Run("Enum", testEnum)
		// t.Run("ChatCategory", testChatCategory)
		// t.Run("JobQuest", testJobQuest)
		// t.Run("DayMission", testDayMission)
		// t.Run("HuntWanted", testHuntWanted)
		// t.Run("GuideQuest", testGuideQuest)
		// t.Run("Quest", testQuest)
		// t.Run("Achievement", testAchievement)
		// t.Run("GuildRaid", testGuildRaid)
		// t.Run("ClientCacheJson", testClientCacheJson)
		// t.Run("MinMaxValue", testMinMaxValue)

		// if gVeryVerbose {
		// 	logCmsMap(cms.Skill, t)
		// 	logCmsMap(cms.Buff, t)
		// }
	} else {
		t.Fatalf("cms.Init() failed: %v", err)
	}
}

func TestMain(m *testing.M) {
	app.Init(&app.FContext{
		Name:          "cmstest",
		ShortName:     "CT",
		RunEnv:        "development",
		ConfigFolders: []string{"../cmstool/config"},
	})

	ret := m.Run()
	app.Cleanup()

	os.Exit(ret)
}
