package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"slices"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

func TestNicknameAPI(t *testing.T) {
	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// create nickname with existing account
	if len(k.Nickname()) == 0 {
		k.RegisterNickname(random.Alphabet(int(cms.NicknameMaxLength)))
		if k.GetLastErr() != nil {
			t.Fatalf("register nickname failed: %v", k.GetLastErr())
			return
		}
	}

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), "Pa1234$!")
	if k2.GetLastErr() != nil {
		t.Fatalf("kaiju2 login failed: %v", k.GetLastErr())
		return
	}

	if strings.Compare(k.Nickname(), k2.Nickname()) != 0 {
		t.Fatalf("nickname mismatch: %v != %v", k.Nickname(), k2.Nickname())
		return
	}
}

func TestNicknameAuto(t *testing.T) {
	if !gconf.GameRule.GenNicknameAuto {
		t.Skip("nickname change test skipped: GenNicknameAuto is false")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	t.Logf("auto nickname: %s", k.Nickname())

	if len(k.Nickname()) == 0 {
		t.Fatal(color.Red("automatic nickname failed"))
		return
	}

	if k.UserProfile().NameChangeCount != 0 {
		t.Fatal(color.Red("nickname change count should be 0"))
	}

	newNickname := random.Alphabet(6)
	k.ChangeNickname(newNickname)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("change nickname failed: %v"), k.GetLastErr())
		return
	}

	if k.Nickname() != newNickname {
		t.Fatalf(color.Red("nickname mismatch: %v != %v"), k.Nickname(), newNickname)
	}

	if k.UserProfile().NameChangeCount != 1 {
		t.Fatal(color.Red("nickname change count should be 1"))
	}

	changeCostRow := cms.NicknameChangeMaterialRow
	changeCostAmount := int(changeCostRow.ItemAmount)
	itemAmountBefore := k.CountItem(changeCostRow.ItemNo)
	if itemAmountBefore < changeCostAmount {
		k.CheatItem(changeCostRow.ItemNo, changeCostAmount)
		itemAmountBefore += changeCostAmount
	}

	newNickname = random.Alphabet(6)
	k.ContinueOnNoError(func() { k.ChangeNickname(newNickname) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("change nickname failed(non-free): %v"), k.GetLastErr())
		return
	}

	if k.Nickname() != newNickname {
		t.Fatalf(color.Red("nickname mismatch: %v != %v"), k.Nickname(), newNickname)
	}

	if k.UserProfile().NameChangeCount != 2 {
		t.Fatal(color.Red("nickname change count should be 2"))
	}

	itemAmountAfter := k.CountItem(changeCostRow.ItemNo)
	if itemAmountAfter != itemAmountBefore-changeCostAmount {
		t.Fatalf(color.Red("item amount mismatch: %d != %d"),
			itemAmountAfter, itemAmountBefore-changeCostAmount)
	}
}

func TestChatProfileImageAPI(t *testing.T) {
	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// create nickname with existing account
	if len(k.Nickname()) == 0 {
		k.RegisterNickname(random.Alphabet(int(cms.NicknameMaxLength)))
		if k.GetLastErr() != nil {
			t.Fatalf("register nickname failed: %v", k.GetLastErr())
			return
		}
		k.ReqStatus()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("kaiju2 login failed: %v"), k.GetLastErr())
			return
		}
	}

	chatProfileImageRow := cms.ChatProfileImageArr[1]

	// 아이템 없이 채팅 프로파일 이미지 변경 시도 (false test)
	k.ChangeProfile(chatProfileImageRow.No)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("changing chat profile image without item must be failed"))
		return
	}

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), "Pa1234$!")
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k2.GetLastErr())
		return
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("kaiju2 login failed: %v"), k2.GetLastErr())
		return
	}

	k2.ContinueOnNoError(func() { k2.CheatItem(chatProfileImageRow.ItemNo, 1) })

	k2.ChangeProfile(chatProfileImageRow.No)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k2.GetLastErr())
		return
	}

	if k2.Store().UserProfile.ChatProfileImageRow.No != chatProfileImageRow.No {
		t.Fatalf(color.Red("ChatProfileImageNo mismatch: %d != %d"), k2.Store().UserProfile.ChatProfileImageRow.No, chatProfileImageRow.No)
	}
}

// go test . -v -run ^TestChatTranslation$ -long
func TestChatTranslation(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	message := "lol that boss is OP"

	k.SocialTranslateChat(message, cms.ClientLanguageKo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("translate chat: %v"), k.GetLastErr())
	}

	translation := k.LastL2cPacket().(*l2c.FSocialTranslateChat).TargetMessage

	if len(translation) == 0 {
		t.Fatal(color.Red("empty translated message"))
	}

	t.Logf("translated message: %s", translation)
}

func TestGuild(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	myGuild := k.GetHero().UserGuild
	if !myGuild.GuildId.IsInvalid() {
		t.Fatalf(color.Red("guild id should be invalid: %v"), myGuild.GuildId)
	}

	kaiju.CheatToUnlock(k, cms.GuildUnlockRow)
	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost)) })
	k.ContinueOnNoError(func() { k.SocialGuildCreate("BOTG1", cms.GuildJoinPolicyAuto) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("create guild: %v"), k.GetLastErr())
	}

	lastPacket := k.LastL2cPacket().(*l2c.FSocialGuildCreate)
	if lastPacket.Guild.EmblemNo.IsInvalid() {
		t.Fatalf(color.Red("guild emblem no should be valid: %v"), lastPacket.Guild.EmblemNo)
	}

	emblemNo := cms.GuildEmblemArr[0].No
	k.SocialGuildChangeEmblem(myGuild.GuildId, emblemNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("change guild emblem: %v"), k.GetLastErr())
	}

	k2, _ := prepareDevCloneToPlay(k)
	myGuild = k2.GetHero().UserGuild
	if myGuild.GuildId.IsInvalid() {
		t.Fatalf(color.Red("guild id should be valid: %v"), myGuild.GuildId)
	}

	status := k2.GetLastGuildStatus()
	if status.Guild.EmblemNo != emblemNo {
		t.Fatalf(color.Red("guild emblem no mismatch: %v != %v"), status.Guild.EmblemNo, emblemNo)
	}

	k2.SocialGuildDisband()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("disband guild: %v"), k2.GetLastErr())
	}

	k3, _ := prepareDevCloneToPlay(k)
	myGuild = k3.GetHero().UserGuild
	if !myGuild.GuildId.IsInvalid() {
		t.Fatalf(color.Red("guild id should be invalid: %v"), myGuild.GuildId)
	}
	k3.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost))
	k3.SocialGuildCreate("BOTG2", cms.GuildJoinPolicyAuto)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("disband guild: %v"), k3.GetLastErr())
	}

	k4, _ := prepareDevCloneToPlay(k)
	myGuild = k4.GetHero().UserGuild
	if myGuild.GuildId.IsInvalid() {
		t.Fatalf(color.Red("guild id should be valid: %v"), myGuild.GuildId)
	}
}

// go test . -v -run ^TestGuildAssumeMaster$ -long
func TestGuildAssumeMaster(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	myGuild := k.GetHero().UserGuild

	kaiju.CheatToUnlock(k, cms.GuildUnlockRow)
	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost)) })
	k.ContinueOnNoError(func() { k.SocialGuildCreate("BOTG1", cms.GuildJoinPolicyAuto) })
	k.ContinueOnNoError(func() { k.Logout() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("create guild: %v"), k.GetLastErr())
	}

	k2, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	kaiju.CheatToUnlock(k2, cms.GuildUnlockRow)
	k2.ContinueOnNoError(func() { k2.SocialGuildJoin(myGuild.GuildId) })
	k2.ContinueOnNoError(func() { k2.Logout() })
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("join guild: %v"), k2.GetLastErr())
	}

	oldViceDuration := gconf.GameRule.GuildViceAssumeMasterAfter
	oldMemberDuration := gconf.GameRule.GuildMemberAssumeMasterAfter
	gconf.GameRule.GuildViceAssumeMasterAfter = time.Second * 2
	gconf.GameRule.GuildMemberAssumeMasterAfter = time.Second * 3
	defer func() {
		gconf.GameRule.GuildViceAssumeMasterAfter = oldViceDuration
		gconf.GameRule.GuildMemberAssumeMasterAfter = oldMemberDuration
	}()

	t.Logf("%v waiting for guild master assume duration: %v", nowString(),
		gconf.GameRule.GuildMemberAssumeMasterAfter)

	time.Sleep(gconf.GameRule.GuildMemberAssumeMasterAfter)

	k22, _ := prepareDevCloneToPlay(k2)
	guildStatus := k22.GetLastGuildStatus()

	if guildStatus.Guild.MasterUserId != k22.UserId() {
		t.Fatal(color.Red("guild master user id mismatch"))
	}

	if !guildStatus.AssumedMaster {
		t.Fatal(color.Red("guild master assume failed"))
	}
}

func TestAdvRankingAndLookupPlayer(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	wmType := cms.WeaponMasteryTypeMagic
	wmSlot := int32(1)
	wmRow := cms.GetWeaponMastery(wmType, wmSlot)
	heroWmSlot := k.Store().Hero.WeaponMastery[wmType][wmSlot]
	wmEncRow := cms.GetWeaponMasteryEnchant(wmRow, heroWmSlot.Step, heroWmSlot.Lv)

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.WeaponMasteryUnlockRow) })
	k.ContinueOnNoError(func() {
		kaiju.CheatToUnlock(k, cms.GetWeaponMastery(wmType, int32(wmSlot)).UnlockNoRow)
	})

	if k.GetAdv().CurrentStageRow == nil {
		k.ContinueOnNoError(func() { k.AdvCreate() })
		k.ContinueOnNoError(func() { k.AdvWin(k.GetAdv().CurrentStageRow.No, false) })
	}

	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoDarkEnergy, 1) })
	k.ContinueOnNoError(func() { k.CreateTalent() })
	k.ContinueOnNoError(func() { k.ConfirmTalent(cms.TalentConfirmTypeAccept, cms.HeroStanceGirl) })

	k.ContinueOnNoError(func() { k.CheatItem(wmEncRow.ReqItemNo, int(wmEncRow.ReqItemAmount)) })
	k.ContinueOnNoError(func() { k.EnchantWeaponMastery(wmType, wmSlot, wmEncRow.ReqItemAmount) })

	skillItemNo := cms.SkillItemArr[0].ItemNo
	k.ContinueOnNoError(func() { k.CheatItem(skillItemNo, 1) })

	kaiju.CheatToUnlock(k, cms.MateUnlockRow)

	testMateRow := cms.MateArr[0]
	k.CheatItem(testMateRow.MateItemNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
	}

	highestStageNo := k.GetAdv().HighestStageNo

	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })
	k.ContinueOnNoError(func() { k.SocialGetAdvRanking() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("get adv ranking: %v"), k.GetLastErr())
	}

	ranking := k.LastL2cPacket().(*l2c.FSocialGetAdvRanking)
	if ranking.MyRank.StageNo != highestStageNo {
		t.Fatalf(color.Red("stage no mismatch: %v != %v"), ranking.MyRank.StageNo, highestStageNo)
	}

	// mimic schema update or broken data in redis
	heroKey := wredis.MakeHeroKey(k.UserId())
	presetSrcStr, _ := wredis.HGet(heroKey, "preset")
	presetBrokenStr := strings.ReplaceAll(presetSrcStr, `"CpContents"`, `"CppContents"`)
	if err := wredis.HSet(heroKey, "preset", presetBrokenStr); err != nil {
		t.Fatalf(color.Red("set broken preset: %v"), err)
	}
	if count, err := wredis.HDel(heroKey, "talent"); count != 1 {
		t.Fatalf(color.Red("delete talent: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "mastery"); count != 1 {
		t.Fatalf(color.Red("delete mastery: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "equip"); count != 1 {
		t.Fatalf(color.Red("delete equip: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "skill"); count != 1 {
		t.Fatalf(color.Red("delete skill: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "job"); count != 1 {
		t.Fatalf(color.Red("delete job: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "mate"); count != 1 {
		t.Fatalf(color.Red("delete mate: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "dg"); count != 1 {
		t.Fatalf(color.Red("delete dg: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "maseki"); count != 1 {
		t.Fatalf(color.Red("delete maseki: %v %v"), count, err)
	}
	if count, err := wredis.HDel(heroKey, "lv"); count != 1 {
		t.Fatalf(color.Red("delete lv: %v %v"), count, err)
	}

	k.SocialLookupPlayer(k.UserId())
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("lookup player: %v"), k.GetLastErr())
	}

	if err := validateLookupPlayer(k); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	lpBefore := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)

	// lv up some equip and skill items to affect the stat
	myInven := k.Store().Inven
	equipItem := myInven.MapByEquipNo[world.PhysicalDefaultEquip.No]
	k.CheatItem(equipItem.Row.No, 100)
	k.ContinueOnNoError(func() { k.EquipEnchant([]cms.FItemId{equipItem.ToStackItem().Id}, true) })
	skillItem := myInven.MapByItemNo[skillItemNo]
	kaiju.CheatToUnlock(k, cms.SkillUnlockRow)
	k.ContinueOnNoError(func() { k.SkillRewards([]cms.FItemId{skillItem.ToStackItem().Id}) })
	k.ContinueOnNoError(func() { k.CheatItem(skillItemNo, 100) })
	k.ContinueOnNoError(func() { k.SkillEnchant([]cms.FItemId{skillItem.ToStackItem().Id}, true) })

	k.ContinueOnNoError(func() { k.SocialLookupPlayer(k.UserId()) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("equip and skill lv up: %v"), k.GetLastErr())
	}

	// stat is not updated immediately
	lpAfter1 := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if !slices.Equal(lpBefore.Equip.Items, lpAfter1.Equip.Items) {
		t.Fatal(color.Red("equip should not be changed"))
	}
	if !slices.Equal(lpBefore.Skill.Items, lpAfter1.Skill.Items) {
		t.Fatal(color.Red("skill should not be changed"))
	}

	// winning boss stage updates the stat
	if err := winToNextArea(k); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k.SocialLookupPlayer(k.UserId())
	lpAfter2 := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if slices.Equal(lpBefore.Equip.Items, lpAfter2.Equip.Items) {
		t.Fatal(color.Red("equip should not be changed"))
	}
	if slices.Equal(lpBefore.Skill.Items, lpAfter2.Skill.Items) {
		t.Fatal(color.Red("skill should not be changed"))
	}
	if len(lpAfter2.Mate.Mates) != 1 {
		t.Fatal(color.Red("mate not found"))
	}

	kaiju.CheatToUnlock(k, cms.GuildUnlockRow)
	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost)) })
	k.ContinueOnNoError(func() { k.SocialGuildCreate("BOTA", cms.GuildJoinPolicyAuto) })
	k.ContinueOnNoError(func() { k.SocialLookupPlayer(k.UserId()) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("create guild: %v"), k.GetLastErr())
	}
	lpAfter3 := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if lpAfter3.Basic.GuildId.IsInvalid() {
		t.Fatal(color.Red("guild id should not be invalid"))
	}
	if lpAfter3.GuildName != "BOTA" {
		t.Fatal(color.Red("guild name mismatch: %v != BOTA"), lpAfter3.GuildName)
	}
	if lpAfter3.GuildEmblemNo.IsInvalid() {
		t.Fatal(color.Red("guild emblem no should not be invalid"))
	}

	// lookup player with invalid user id
	k.SocialLookupPlayer(cms.UserIdInvalid)
	if k.GetLastSerr() != serr.CodePlayerNotFound {
		t.Fatalf(color.Red("lookup player with invalid account id: %v"), k.GetLastErr())
	}
}

func TestAntRanking(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	antPackNo := cms.FreyjaMAntPackNo
	rankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeAntMagic]
	k.SocialGetAntRanking(rankingPackRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("get ant ranking: %v"), k.GetLastErr())
	}
	ranking := k.LastL2cPacket().(*l2c.FSocialGetAntRanking)
	if ranking.MyRank.Rank != 0 {
		t.Fatal(color.Red("my rank should be 0"))
	}

	k2, _ := prepareDevCloneToPlay(k)
	kaiju.CheatToUnlock(k2, cms.GetDgAntUnlockRow(antPackNo))
	k2.ContinueOnNoError(func() { k2.ReqDgEnterAnt(antPackNo) })
	damage := float64(1111)
	bossLv := int32(1)
	k2.ContinueOnNoError(func() { k2.ReqDgEndFreyja(antPackNo, damage, int32(bossLv)) })
	k2.ContinueOnNoError(func() { k2.SocialGetAntRanking(rankingPackRow.No) })
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("win ant and get ant ranking: %v"), k2.GetLastErr())
	}

	if ant := k2.Store().Dungeon.Ants[antPackNo]; ant == nil {
		t.Fatal(color.Red("ant not found"))
	} else if ant.DgScore.Rank == 0 {
		t.Fatal(color.Red("ant rank should not be 0"))
	}

	ranking = k2.LastL2cPacket().(*l2c.FSocialGetAntRanking)
	if ranking.MyRank.Rank == 0 {
		t.Fatal(color.Red("my rank should not be 0"))
	}
}

func TestDgMainRanking(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	for _, mainCatRow := range cms.DgMainCategoryArr {
		rankingPackRow := mainCatRow.RankingPackNoRow
		if rankingPackRow == nil {
			continue
		}

		k.SocialGetDgMainRanking(rankingPackRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("get dg_main ranking: %v"), k.GetLastErr())
		}
		ranking := k.LastL2cPacket().(*l2c.FSocialGetDgMainRanking)
		if ranking.MyRank.Rank != 0 {
			t.Fatal(color.Red("my rank should be 0"))
		}

		k2, _ := prepareDevCloneToPlay(k)
		kaiju.CheatToUnlock(k2, mainCatRow.UnlockNoRow)

		k2.ReqDgEnterMainRaid(mainCatRow.No)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("%v"), k2.GetLastErr())
		}

		damage := float64(1111)
		bossLv := int32(1)
		k2.ReqDgEndMainRaid(mainCatRow.No, int32(bossLv), damage)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("%v"), k2.GetLastErr())
		}

		k2.SocialGetDgMainRanking(rankingPackRow.No)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("win dg_main and get ranking: %v"), k2.GetLastErr())
		}

		if dgMain := k2.Store().Dungeon.Mains[mainCatRow.No]; dgMain == nil {
			t.Fatal(color.Red("dg_main not found"))
		} else if dgMain.Score.Rank == 0 {
			t.Fatal(color.Red("dg_main rank should not be 0"))
		}

		ranking = k2.LastL2cPacket().(*l2c.FSocialGetDgMainRanking)
		if ranking.MyRank.Rank == 0 {
			t.Fatal(color.Red("my rank should not be 0"))
		}

		break
	}
}

func TestCombatPreset(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.PresetSetCpSubType(1, cms.CpSubTypeGirlSkill, 2)
	k.ContinueOnNoError(func() { k.PresetSetCpContent(cms.CpContentAdv, 9) })
	k.ContinueOnNoError(func() { k.PresetSetCpName(0, "카이주1번설정입니다") }) // 10 letters
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("preset set failed: %v"), k.GetLastErr())
	}

	masekiItemRow := kaiju.PickFirstMasekiItem()
	masekiSlot := masekiItemRow.MasekiNoRow.Slot - 1
	k.ContinueOnNoError(func() { k.CheatNewUniqueItem(masekiItemRow.No) })
	ug := witem.GetUniqueGroup(k.GetInven(), masekiItemRow.No)
	if ug == nil {
		t.Fatal(color.Red("unique group not found"))
	}

	kaiju.CheatToUnlock(k, cms.MasekiBindUnlockRow)

	for _, item := range ug.Items {
		k.ContinueOnNoError(func() { k.PresetBindMaseki(3, masekiSlot, item.Id) })
		k.ContinueOnNoError(func() { k.PresetSetMasekiName(2, "마세키2번") })
		break
	}

	k.ContinueOnNoError(func() { k.HeroLumiSetPresetName(9, "루미9번") })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("preset set failed: %v"), k.GetLastErr())
	}

	if err := validateCombatPreset(k, masekiSlot); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}
	if err := validateCombatPreset(k2, masekiSlot); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2.PresetUnbindMaseki(3, masekiSlot)
	if k2.GetHero().MasekiPresets.Presets[3].Slots[masekiSlot] != cms.ItemIdInvalid {
		t.Fatalf("preset unbind maseki failed: %v", k2.GetLastErr())
	}
}

// go test . -v -run ^TestSettleAdvRankingSingle$ -long
func TestSettleAdvRankingSingle(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	settleKey := wredis.MakeAdvRankingSettleKey(1)
	_, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	if err != nil {
		t.Fatalf(color.Red("get reset counter: %v"), err)
	}

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := triggerSettleAdvAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("win again: %v"), k.GetLastErr())
	}
	if err := triggerSettleAdvAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := checkInAndValidateNewMail(k, cms.RankingTypeStage, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

// go test . -v -run ^TestSettleAdvRankingMany$ -long
func TestSettleAdvRankingMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	countKaiju := cms.RankerCountToSettle[cms.RankingTypeStage] + 10
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)
	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			var err error
			kaijuArr[index], err = prepareSettleAdv(index)
			if err != nil {
				failCount.Add(1)
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	if err := triggerSettleAdvAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	if err := triggerSettleAdvAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], cms.RankingTypeStage, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}
}

// go test . -v -run ^TestSettleMAntRankingMany$ -long
func TestSettleMAntRankingMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	antPackNo := cms.FreyjaMAntPackNo
	t.Run(fmt.Sprintf("ant%d", antPackNo), func(t *testing.T) {
		testSettleAntPackRanking(t, antPackNo)
	})
}

// go test . -v -run ^TestSettlePAntRankingMany$ -long
func TestSettlePAntRankingMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	antPackNo := cms.FreyjaPAntPackNo
	t.Run(fmt.Sprintf("ant%d", antPackNo), func(t *testing.T) {
		testSettleAntPackRanking(t, antPackNo)
	})
}

// go test . -v -run ^TestSettleGuildReyjaMany$ -long
func TestSettleGuildReyjaMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	const countGuildMembers = 2

	antPackNo := cms.ReyjaAntPackNo

	rankingType := cms.RankingTypeGuildReyja
	countGuild := cms.RankerCountToSettle[rankingType] + 10
	countKaiju := countGuild * countGuildMembers
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)

	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range countGuild {
		wg.Add(1)
		index := i
		go func(guildIndex int) {
			defer wg.Done()
			for j := range countGuildMembers {
				index := guildIndex*countGuildMembers + j

				var guildId cms.FGuildId
				if j != 0 {
					guildId = kaijuArr[guildIndex*countGuildMembers].GetHero().UserGuild.GuildId
				}

				var err error
				kaijuArr[index], err = prepareSettleGuildReyja(guildId, guildIndex)
				if err != nil {
					t.Logf(color.Red("prepare kaiju %d failed: %v"), index, err)
					failCount.Add(1)
					return
				}
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	t.Logf("%v sleeping %v to wait for refreshing ranking",
		nowString(), gconf.AntRanking.RefreshInterval)
	time.Sleep(gconf.AntRanking.RefreshInterval)

	lastKaiju := kaijuArr[len(kaijuArr)-1]
	guildId := lastKaiju.GetHero().UserGuild.GuildId
	rankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeGuildReyja]
	lastKaiju.SocialGuildGetRanking(rankingPackRow.No)
	if err := lastKaiju.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get reyja ranking: %v"), err)
	}

	ranking := lastKaiju.LastL2cPacket().(*l2c.FSocialGuildGetRanking)
	logGuildRank(t, "my guild reyja ranking", &ranking.MyRank)
	logGuildRank(t, "1st", &ranking.TopRanking[0])

	if ranking.MyRank.Rank != 1 {
		t.Fatalf(color.Red("my guild reyja ranking should be 1: %v"), ranking.MyRank.Rank)
	}
	if ranking.TopRanking[0].Rank != 1 {
		t.Fatalf(color.Red("top guild reyja ranking should be 1: %v"), ranking.TopRanking[0].Rank)
	}

	memberRpRow := cms.RankingPackRowsByType[cms.RankingTypeGuildMemberReyja]
	lastKaiju.SocialGuildGetMemberRanking(guildId, memberRpRow.No)
	if err := lastKaiju.GetLastErr(); err != nil {
		t.Fatalf(color.Red("get reyja member ranking: %v"), err)
	}
	memberRanking := lastKaiju.LastL2cPacket().(*l2c.FSocialGuildGetMemberRanking)
	t.Logf("%v member ranking: %v", nowString(), memberRanking.Scores)
	if len(memberRanking.Scores) != countGuildMembers {
		t.Fatalf(color.Red("member ranking count mismatch: %d != %d"), len(memberRanking.Scores),
			countGuildMembers)
	}
	foundKaiju := false
	for _, memberScore := range memberRanking.Scores {
		if memberScore.Score == 0 {
			t.Fatalf(color.Red("member %d score should not be 0: %v"),
				memberScore.UserId, memberScore.Score)
		}
		if memberScore.UserId == lastKaiju.UserId() {
			foundKaiju = true
		}
	}
	if !foundKaiju {
		t.Fatalf(color.Red("my kaiju not found in member ranking: %d"), lastKaiju.UserId())
	}

	if err := triggerSettleGuildReyjaAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	memberRankingType := cms.RankingTypeGuildMemberReyja

	for i := range kaijuArr {
		if err := checkInAndValidateNewMailNoClear(kaijuArr[i], rankingType, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
		if !hasRankingRewardMail(kaijuArr[i], memberRankingType, t) {
			t.Fatalf(color.Red("no ranking reward mail: %v"), memberRankingType)
		}
	}

	for i, k := range kaijuArr {
		tryClearMailbox(k)
		scoreEndReyja(k, antPackNo, i/countGuildMembers+1)
		if err := k.GetLastErr(); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	if err := triggerSettleGuildReyjaAndValidateEnd(t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], rankingType, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}
}

// go test . -v -run ^TestEvent$ -long
func TestEvent(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	etPackRow := kaiju.FindPlayableEvent()
	if etPackRow == nil {
		t.Fatal(color.Red("no playable event template pack"))
	}

	t.Logf("%v test event: %d %v", nowString(), etPackRow.No, etPackRow.TextNoRow.Text)
	t.Logf("%v trying unlock and get track status again", nowString())

	kaiju.CheatToUnlock(k, etPackRow.UnlockNoRow)
	k.ContinueOnNoError(func() { k.TrackStatus() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
	}

	tEvent := k.FindEvent(etPackRow.No)
	if tEvent == nil {
		t.Fatal(color.Red("no test event in store"))
	}
	curStep := cms.AssessEventStep(etPackRow)
	if curStep != cms.EventStepPlayable {
		t.Fatalf(color.Red("event step mismatch: %v"), curStep)
	}

	t.Run("summon event", func(t *testing.T) {
		testSummonEvent(t, k, etPackRow)
	})

	t.Logf("%v stepping forward: currently %v", nowString(), curStep)
	k.CheatEventStepForward(etPackRow.No, curStep+1, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat event forward step: %v"), k.GetLastErr())
	}
	tEvent = k.FindEvent(etPackRow.No)
	if tEvent == nil {
		t.Fatal(color.Red("test event should not expire now"))
	}

	curStep = cms.AssessEventStep(etPackRow)
	if curStep != cms.EventStepPlayExpired {
		t.Fatalf(color.Red("event step mismatch: %v"), curStep)
	}
	t.Logf("%v stepping forward: currently %v", nowString(), curStep)
	k.CheatEventStepForward(etPackRow.No, curStep+1, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat event forward step: %v"), k.GetLastErr())
	}

	curStep = cms.AssessEventStep(etPackRow)
	t.Logf("%v at final step %v", nowString(), curStep)

	tEvent = k.FindEvent(etPackRow.No)
	if tEvent != nil {
		t.Fatal(color.Red("test event should expire now"))
	}

	k2, _ := prepareDevCloneToPlay(k)
	tEvent = k2.FindEvent(etPackRow.No)
	if tEvent != nil {
		t.Fatal(color.Red("test event should expire when re-login"))
	}
}

func TestEventPass(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	for _, row := range cms.EventTemplatePackArr {
		if row.PassPackNoRow == nil {
			continue
		}

		if cms.IsEventPlayExpired(row) {
			continue
			// TODO: step forward cheat
		}

		if err := kaiju.CheatToUnlock(k, row.UnlockNoRow); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}

		k.TrackStatus()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
		}

		// track status 에서 유효한 pass 는 모두 passMap 에 넣어둔다
		passPackRow := row.PassPackNoRow
		_, exists := k.Store().Track.PassMap[passPackRow.No]
		if !exists {
			t.Fatalf(color.Red("pass not found: %v"), passPackRow.No)
		}

		// pass 의 모든 보상을 계산해둔다
		maxLv := 0
		expectedRewards := make(map[cms.FItemNo]int)
		for _, group := range passPackRow.PassGroupNoRows {
			// 모든 패스를 구매한다
			if group.PassItemNoRow != nil {
				if !witem.HasSeasonPass(k.GetInven(), passPackRow, group.PassItemNo) {
					k.CheatNewSeasonPass(group.No)
					if k.GetLastErr() != nil {
						t.Fatalf(color.Red("cheat new season pass: %v"), k.GetLastErr())
					}
				}
			}
			lastPass := group.PassNoRows[len(group.PassNoRows)-1]
			if int(lastPass.Lv) > maxLv {
				maxLv = int(lastPass.Lv)
			}
			for _, passRow := range group.PassNoRows {
				if passRow.ItemNoRow != nil {
					expectedRewards[passRow.ItemNo] += int(passRow.Amount)
				}
				if passRow.Item2NoRow != nil {
					expectedRewards[passRow.Item2No] += int(passRow.Amount2)
				}
				// if passRow.Item3NoRow != nil {
				// 	expectedRewards[passRow.Item3No] += int(passRow.Amount3)
				// }
			}
		}

		// acc reward의 최대 lv 계산
		accMaxLv := 0
		accSumRepeatLv := 0
		expectedAccRewards := make(map[cms.FItemNo]int)
		if passPackRow.AccRewardPackNoRow != nil {
			for _, accRow := range passPackRow.AccRewardPackNoRow.AccRewardNoRows {
				if accRow.UseRepeat {
					accSumRepeatLv += int(accRow.Lv * accRow.RepeatLimit)
					if accRow.ItemNoRow != nil {
						expectedAccRewards[accRow.ItemNo] += int(accRow.Amount * accRow.RepeatLimit)
					}
				} else {
					if int(accRow.Lv) > accMaxLv {
						accMaxLv = int(accRow.Lv)
					}
					if accRow.ItemNoRow != nil {
						expectedAccRewards[accRow.ItemNo] += int(accRow.Amount)
					}
				}
			}
			accMaxLv += accSumRepeatLv
			if accMaxLv > maxLv {
				maxLv = accMaxLv
			}
		}

		if passPackRow.PassType == cms.PassTypeSpendItem {
			// 최대 레벨까지 누적한다
			k.CheatItem(passPackRow.PointItemNo, maxLv)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
			}
			k.TrackEventPassDeposit(row, maxLv)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track pass deposit: %v"), k.GetLastErr())
			}
			if k.Store().Track.PassMap[passPackRow.No].Accum.PassLv != maxLv {
				t.Fatalf(color.Red("pass lv mismatch: %v != %v"),
					k.Store().Track.PassMap[passPackRow.No].Accum.PassLv, maxLv)
			}
			// 패스 보상 받기
			k.TrackPassGetReward(passPackRow)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track pass get reward: %v"), k.GetLastErr())
			}
			respGetReward := k.LastL2cPacket().(*l2c.FTrackPassGetReward)
			if len(respGetReward.ItemDiff) != len(expectedRewards) {
				t.Fatalf(color.Red("item diff count mismatch: %v != %v"), len(respGetReward.ItemDiff),
					len(expectedRewards))
			}
			for _, itemDiff := range respGetReward.ItemDiff {
				expectedReward, exists := expectedRewards[itemDiff.No]
				if !exists {
					t.Fatalf(color.Red("item not found: %v"), itemDiff.No)
				}
				if int(itemDiff.Amount) != expectedReward {
					t.Fatalf(color.Red("item amount mismatch: %v != %v"), itemDiff.Amount, expectedReward)
				}
			}

			// 패스 보상 다시 받기 시도
			k.TrackPassGetReward(passPackRow)
			if k.GetLastErr() == nil {
				t.Fatalf(color.Red("track pass get reward again: %v"), k.GetLastErr())
			}

			// acc reward
			if passPackRow.AccRewardPackNoRow != nil {
				k.TrackPassGetAccReward(passPackRow)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("track pass get acc reward: %v"), k.GetLastErr())
				}
				respGetAccReward := k.LastL2cPacket().(*l2c.FTrackPassGetAccReward)
				if len(respGetAccReward.ItemDiff) != len(expectedAccRewards) {
					t.Fatalf(color.Red("acc item diff count mismatch: %v != %v"),
						len(respGetAccReward.ItemDiff), len(expectedAccRewards))
				}
				for _, itemDiff := range respGetAccReward.ItemDiff {
					expectedAccReward, exists := expectedAccRewards[itemDiff.No]
					if !exists {
						t.Fatalf(color.Red("acc item not found: %v"), itemDiff.No)
					}
					if int(itemDiff.Amount) != expectedAccReward {
						t.Fatalf(color.Red("acc item amount mismatch: %v != %v"),
							itemDiff.Amount, expectedAccReward)
					}
				}
			}
		} else {
			// TODO: 다른 패스 타입 구현
		}
	}
}

func TestPassQuests(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := kaiju.CheatToUnlock(k, cms.PassBannerPortalUnlockRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k.TrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
	}

	for _, row := range cms.PassPackArr {

		if cms.IsPassExpired(row) {
			continue
			// TODO: step forward cheat
		}

		if row.EventTemplatePackNoRow != nil {
			if err := kaiju.CheatToUnlock(k, row.EventTemplatePackNoRow.UnlockNoRow); err != nil {
				t.Fatalf(color.Red("%v"), err)
			}

			k.TrackStatus()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
			}
		}

		// quest
		if row.QuestPackNoRow != nil {
			for i, questRow := range row.QuestPackNoRow.QuestNoRows {
				testPassQuest(t, k, i, questRow, row)
			}
		}
	}
}

func testPassQuest(t *testing.T, k *kaiju.FKaiju, _ int, questRow *cms.FQuestRow,
	passPackRow *cms.FPassPackRow) {

	passPackNo := passPackRow.No

	// trackStore := k.Store().Track
	if questRow.QuestType == cms.QuestTypeCreateTalent {
		// CreateTalent 쿨타임 이슈가 있어서 테스트 하지 않고 차후 정리
		// // 에너지 지급
		// k.CheatItem(cms.ItemNoDarkEnergy, 1)
		// if k.GetLastErr() != nil {
		// 	t.Fatalf(color.Red("cheat item: %v"), k.GetLastErr())
		// }
		// // 퀘스트 count 1 증가
		// k.CreateTalent()
		// if k.GetLastErr() != nil {
		// 	t.Fatalf(color.Red("create talent: %v"), k.GetLastErr())
		// }
		// k.ConfirmTalent(cms.TalentConfirmTypeAccept, cms.HeroStanceGirl)
		// if k.GetLastErr() != nil {
		// 	t.Fatalf(color.Red("confirm talent: %v"), k.GetLastErr())
		// }
		// myQuest := trackStore.PassMap[passPackNo].Accum.Quests[idx]
		// if myQuest.Count != 1 {
		// 	t.Fatalf(color.Red("quest count mismatch: %v != %v"), myQuest.Count, 1)
		// }
		// if myQuest.QuestNo != questRow.No {
		// 	t.Fatalf(color.Red("quest no mismatch: %v != %v"), myQuest.QuestNo, questRow.No)
		// }
		// 치트로 퀘스트 완료
		k.CheatCompletePassQuest(passPackNo, questRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat complete pass quest: %v"), k.GetLastErr())
		}
		// 보상 받기
		k.TrackPassRewardQuest(passPackNo, questRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("track pass reward quest: %v"), k.GetLastErr())
		}
		if passPackRow.PassType == cms.PassTypeGetItem {
			// TODO: pass 누적 확인
		} else {
			// 보상 확인
			respRewardQuest := k.LastL2cPacket().(*l2c.FTrackPassRewardQuest)
			if len(respRewardQuest.ItemDiff) != 1 {
				t.Fatalf(color.Red("item diff count mismatch: %v != %v"), len(respRewardQuest.ItemDiff), 1)
			}
			if respRewardQuest.ItemDiff[0].No != questRow.RewardItemNo ||
				respRewardQuest.ItemDiff[0].Amount != cms.FI64Id(questRow.RewardItemAmount) {
				t.Fatalf(color.Red("item diff mismatch: %v != %v"), respRewardQuest.ItemDiff[0],
					cms.FI64Id(questRow.RewardItemAmount))
			}
		}
	} else {
		// TODO: 다른 quest type 구현
	}
}

func TestPass(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := kaiju.CheatToUnlock(k, cms.PassBannerPortalUnlockRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k.TrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
	}

	for _, passPackRow := range cms.PassPackArr {
		// 기간이 없거나 만료되지 않은 패스만 테스트
		if cms.IsPassExpired(passPackRow) {
			continue
		}

		// 이벤트 패스는 다른 테스트로 테스트
		if passPackRow.UiStyle == cms.PassUiStyleEvent {
			continue
		}

		maxLv := 0
		expectedRewards := make(map[cms.FItemNo]int)
		for _, group := range passPackRow.PassGroupNoRows {
			// 모든 패스를 구매한다
			if group.PassItemNoRow != nil {
				if !witem.HasSeasonPass(k.GetInven(), passPackRow, group.PassItemNo) {
					k.CheatNewSeasonPass(group.No)
					if k.GetLastErr() != nil {
						t.Fatalf(color.Red("cheat new season pass: %v"), k.GetLastErr())
					}
				}
			}
			lastPass := group.PassNoRows[len(group.PassNoRows)-1]
			if int(lastPass.Lv) > maxLv {
				maxLv = int(lastPass.Lv)
			}
			for _, passRow := range group.PassNoRows {
				if passRow.ItemNoRow != nil {
					expectedRewards[passRow.ItemNo] += int(passRow.Amount)
				}
				if passRow.Item2NoRow != nil {
					expectedRewards[passRow.Item2No] += int(passRow.Amount2)
				}
			}
		}

		// acc reward의 최대 lv 계산
		accMaxLv := 0
		accSumRepeatLv := 0
		expectedAccRewards := make(map[cms.FItemNo]int)
		if passPackRow.AccRewardPackNoRow != nil {
			for _, accRow := range passPackRow.AccRewardPackNoRow.AccRewardNoRows {
				if accRow.UseRepeat {
					accSumRepeatLv += int(accRow.Lv * accRow.RepeatLimit)
					if accRow.ItemNoRow != nil {
						expectedAccRewards[accRow.ItemNo] += int(accRow.Amount * accRow.RepeatLimit)
					}
				} else {
					if int(accRow.Lv) > accMaxLv {
						accMaxLv = int(accRow.Lv)
					}
					if accRow.ItemNoRow != nil {
						expectedAccRewards[accRow.ItemNo] += int(accRow.Amount)
					}
				}
			}
			accMaxLv += accSumRepeatLv
			if accMaxLv > maxLv {
				maxLv = accMaxLv
			}
		}

		if passPackRow.PassType == cms.PassTypeDarkLv {
			// 최대 레벨까지 누적한다
			k.CheatDarkLvUp(maxLv)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat dark lv: %v"), k.GetLastErr())
			}
			// 패스 보상 받기
			k.TrackPassGetReward(passPackRow)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track pass get reward: %v"), k.GetLastErr())
			}
			respGetReward := k.LastL2cPacket().(*l2c.FTrackPassGetReward)
			if len(respGetReward.ItemDiff) != len(expectedRewards) {
				t.Fatalf(color.Red("item diff count mismatch: %v != %v"), len(respGetReward.ItemDiff),
					len(expectedRewards))
			}
			for _, itemDiff := range respGetReward.ItemDiff {
				expectedReward, exists := expectedRewards[itemDiff.No]
				if !exists {
					t.Fatalf(color.Red("item not found: %v"), itemDiff.No)
				}
				if int(itemDiff.Amount) != expectedReward {
					t.Fatalf(color.Red("item amount mismatch: %v != %v"), itemDiff.Amount, expectedReward)
				}
			}

			// 패스 보상 다시 받기 시도
			k.TrackPassGetReward(passPackRow)
			if k.GetLastErr() == nil {
				t.Fatalf(color.Red("track pass get reward again: %v"), k.GetLastErr())
			}

			// acc reward
			if passPackRow.AccRewardPackNoRow != nil {
				k.TrackPassGetAccReward(passPackRow)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("track pass get acc reward: %v"), k.GetLastErr())
				}
				respGetAccReward := k.LastL2cPacket().(*l2c.FTrackPassGetAccReward)
				if len(respGetAccReward.ItemDiff) != len(expectedAccRewards) {
					t.Fatalf(color.Red("acc item diff count mismatch: %v != %v"),
						len(respGetAccReward.ItemDiff), len(expectedAccRewards))
				}
				for _, itemDiff := range respGetAccReward.ItemDiff {
					expectedAccReward, exists := expectedAccRewards[itemDiff.No]
					if !exists {
						t.Fatalf(color.Red("acc item not found: %v"), itemDiff.No)
					}
					if int(itemDiff.Amount) != expectedAccReward {
						t.Fatalf(color.Red("acc item amount mismatch: %v != %v"),
							itemDiff.Amount, expectedAccReward)
					}
				}
			}
		} else {
			// TODO: 다른 패스 타입 구현
		}
	}
}

func TestDailyQuest(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	dailyQuestPack := cms.QuestPack[cms.FQuestPackNo(cms.DailyQuestPackNo)]
	if dailyQuestPack == nil {
		t.Fatal(color.Red("daily quest pack not found"))
	}

	kaiju.CheatToUnlock(k, dailyQuestPack.UnlockNoRow)
	k.TrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
	}

	for _, questRow := range dailyQuestPack.QuestNoRows {
		testQuest(t, k, questRow)
	}
}

func TestDefaultMonthlyQuest(t *testing.T) {
	gconf.CheatBypassMonthlySchedule.Store(true)
	defer gconf.CheatBypassMonthlySchedule.Store(false)

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	for _, packRow := range cms.QuestPackArr {
		if !packRow.IsDefault {
			continue
		}
		if packRow.ResetCycle != cms.ResetCycleMonthly {
			continue
		}

		t.Logf("%v test default monthly quest pack: %d", nowString(), packRow.No)

		if packRow.UnlockNoRow != nil {
			kaiju.CheatToUnlock(k, packRow.UnlockNoRow)
			k.TrackStatus()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
			}
		}
		for _, questRow := range packRow.QuestNoRows {
			testQuest(t, k, questRow)
		}

		for _, rpRow := range cms.RoulettePackArr {
			if rpRow.QuestPackNo == packRow.No {
				t.Run(fmt.Sprintf("roulette-pack-%d", rpRow.No), func(t *testing.T) {
					testRouletteOfQuestPack(t, k, rpRow)
				})
			}
		}
	}
}

func testQuest(t *testing.T, k *kaiju.FKaiju, questRow *cms.FQuestRow) {
	questPackNo := questRow.QuestPackNo

	trackStore := k.Store().Track

	switch questRow.QuestType {
	case cms.QuestTypeCreateTalent:
		// 치트로 퀘스트 완료
		k.CheatCompleteQuest(questPackNo, questRow.No)
	case cms.QuestTypeGetItem:
		itemNo := cms.FItemNo(questRow.ConditionValue1)
		k.CheatItem(itemNo, int(questRow.QuestCount))
	default:
		// TODO: 다른 quest type 구현
		return
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat complete quest: %v"), k.GetLastErr())
	}
	// 보상 받기
	oldAccPoint := trackStore.QuestGroupMap[questPackNo].AccReward.Point
	k.TrackQuestReward(questPackNo, questRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track quest reward: %v"), k.GetLastErr())
	}
	// 보상 확인
	respRewardQuest := k.LastL2cPacket().(*l2c.FTrackQuestReward)
	if len(respRewardQuest.ItemDiff) != 1 {
		t.Fatalf(color.Red("item diff count mismatch: %v != %v"), len(respRewardQuest.ItemDiff), 1)
	}
	if respRewardQuest.ItemDiff[0].No != questRow.RewardItemNo ||
		respRewardQuest.ItemDiff[0].Amount != cms.FI64Id(questRow.RewardItemAmount) {
		t.Fatalf(color.Red("item diff mismatch: %v != %v"), respRewardQuest.ItemDiff[0],
			cms.FI64Id(questRow.RewardItemAmount))
	}
	newAccPoint := trackStore.QuestGroupMap[questPackNo].AccReward.Point
	if newAccPoint-oldAccPoint != int(questRow.PointItemAmount) {
		t.Fatalf(color.Red("quest acc reward point mismatch: %v != %v"),
			trackStore.QuestGroupMap[questPackNo].AccReward.Point, questRow.PointItemAmount)
	}
}

func TestDgEventRanking(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	evtTemplPackRow, evtCatRow := kaiju.FindPlayableDgEventRaid()
	if evtCatRow == nil {
		return
	}

	kaiju.CheatToUnlock(k, cms.GetDgEventUnlockRow(evtTemplPackRow.No))
	k.ContinueOnNoError(func() { k.TrackStatus() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	rankingPackRow := evtTemplPackRow.DgRankingPackNoRow

	k.ReqDgEnterEventRaid(evtTemplPackRow.No, evtCatRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}

	damage := float64(1111)
	bossLv := int32(1)
	k.ReqDgEndEventRaid(evtTemplPackRow.No, evtCatRow.No, int32(bossLv), damage)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}

	// test get event ranking
	k.SocialGetEventRanking(evtTemplPackRow.No, rankingPackRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("get dg_event ranking: %v"), k.GetLastErr())
	}
	ranking := k.LastL2cPacket().(*l2c.FSocialGetEventRanking)
	if ranking.MyRank.Rank == 0 {
		t.Fatal(color.Red("my rank should not be 0"))
	}
}

func TestFestivalRanking(t *testing.T) {
	// 모든 테스트 가능한 페스티벌 타입 테스트
	for festivalType, scheduleRow := range cms.FestivalScheduleByType {
		k, err := prepareSettleAdv(0)
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}

		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}

		rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)
		rankingPackRow := cms.RankingPackRowsByType[rankingType]
		if rankingPackRow == nil {
			continue
		}

		if festivalType == cms.FestivalTypeLumi ||
			festivalType == cms.FestivalTypeDgTraining ||
			festivalType == cms.FestivalTypeWeaponMasteryMagic ||
			festivalType == cms.FestivalTypeWeaponMasteryPhysical {
			// 기획상 미구현 또는 테스트 미지원
			continue
		}

		serverAge := k.Store().Hero.RegServer.ServerAge
		if cms.IsFestivalExpired(scheduleRow, serverAge) {
			// 만료된 경우 유효한 날짜로 서버 나이를 조정한다
			startServerAge := scheduleRow.FirstOpenDay
			if scheduleRow.RecurringIntervalAfterThird != 0 {
				startServerAge = scheduleRow.ThirdOpenDay + scheduleRow.RecurringIntervalAfterThird
			} else if scheduleRow.ThirdOpenDay != 0 {
				startServerAge = scheduleRow.ThirdOpenDay
			} else if scheduleRow.SecondOpenDay != 0 {
				startServerAge = scheduleRow.SecondOpenDay
			}

			k.CheatServerAge(k.Store().Hero.RegServer.ServerId, startServerAge)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat server age: %v"), k.GetLastErr())
			}

			k.TrackStatus()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
			}
		}

		// test get festival ranking
		k.SocialGetFestivalRanking(rankingType)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("get festival ranking: %v"), k.GetLastErr())
		}
		var ranking *l2c.FSocialGetFestivalRanking
		if festivalType != cms.FestivalTypeStage {
			ranking = k.LastL2cPacket().(*l2c.FSocialGetFestivalRanking)
			if ranking.MyRank.Rank != 0 {
				t.Fatal(color.Red("my rank should be 0"))
			}
		}

		// k2 에 유효한 점수를 줘서 랭킹에 등록되는지 확인한다
		k2, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("prepare dev clone: %v"), err)
		}
		accumFestivalScore(t, festivalType, k2)

		k2.SocialGetFestivalRanking(rankingType)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("accumulate and get ranking: %v"), k2.GetLastErr())
		}

		ranking = k2.LastL2cPacket().(*l2c.FSocialGetFestivalRanking)
		if scheduleRow.FestivalPackNoRow.FestivalType == cms.FestivalTypeStage {
			if ranking.MyRank.Rank == 0 {
				t.Fatal(color.Red("k2 rank should not be 0 for stage festival"))
			}
		} else {
			if ranking.MyRank.Rank == 0 {
				t.Fatal(color.Red("k2 rank should not be 0"))
			}
		}
	}
}

// go test . -v -run ^TestSettleFestivalRankingSingle$ -long
func TestSettleFestivalRankingSingle(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 모든 테스트 가능한 페스티벌 타입 테스트
	serverId := k.Store().Hero.RegServer.ServerId
	for festivalType, scheduleRow := range filterValidFestivalSchedules(t) {
		rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)

		t.Logf("%v testing festival type %v", nowString(), festivalType)

		serverAge := k.Store().Hero.RegServer.ServerAge
		if cms.IsFestivalExpired(scheduleRow, serverAge) {
			// 만료된 경우 유효한 날짜로 서버 나이를 조정한다
			startServerAge := scheduleRow.FirstOpenDay
			if scheduleRow.RecurringIntervalAfterThird != 0 {
				startServerAge = scheduleRow.ThirdOpenDay + scheduleRow.RecurringIntervalAfterThird
			} else if scheduleRow.ThirdOpenDay != 0 {
				startServerAge = scheduleRow.ThirdOpenDay
			} else if scheduleRow.SecondOpenDay != 0 {
				startServerAge = scheduleRow.SecondOpenDay
			}

			k.CheatServerAge(serverId, startServerAge)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat server age: %v"), k.GetLastErr())
			}

			k.TrackStatus()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
			}
		}

		resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
		settleKey := wredis.MakeRankingSettleKey(wredis.MakeFestivalRankingName(resetContent), 1)
		_, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
		if err != nil {
			t.Fatalf(color.Red("get reset counter: %v"), err)
		}

		t.Logf("%v sleeping %v to wait for settlement caused by server age",
			nowString(), gconf.FestivalRanking.RefreshInterval)
		time.Sleep(gconf.FestivalRanking.RefreshInterval)

		// 점수 누적하여 랭킹에 등록되게 한다
		accumFestivalScore(t, festivalType, k)

		// 정산 테스트
		if err := triggerSettleFestivalAndValidateEnd(t, resetContent, serverId); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if err := checkInAndValidateNewMail(k, rankingType, t); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("k error %v"), k.GetLastErr())
		}
	}
}

// go test . -v -run ^TestSettleFestivalRankingMany$ -long
func TestSettleFestivalRankingMany(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	countKaiju := cms.RankerCountToSettle[cms.RankingTypeStage] + 10
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)
	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			var err error
			kaijuArr[index], err = prepareSettleAdv(index)
			if err != nil {
				failCount.Add(1)
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	serverId := kaijuArr[0].Store().Hero.RegServer.ServerId

	// 모든 테스트 가능한 페스티벌 타입 테스트
	for festivalType, scheduleRow := range filterValidFestivalSchedules(t) {
		rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)

		t.Logf("%v testing festival type %v", nowString(), festivalType)

		serverAge := kaijuArr[0].Store().Hero.RegServer.ServerAge
		if cms.IsFestivalExpired(scheduleRow, serverAge) {
			// 만료된 경우 유효한 날짜로 서버 나이를 조정한다
			startServerAge := scheduleRow.FirstOpenDay
			if scheduleRow.RecurringIntervalAfterThird != 0 {
				startServerAge = scheduleRow.ThirdOpenDay + scheduleRow.RecurringIntervalAfterThird
			} else if scheduleRow.ThirdOpenDay != 0 {
				startServerAge = scheduleRow.ThirdOpenDay
			} else if scheduleRow.SecondOpenDay != 0 {
				startServerAge = scheduleRow.SecondOpenDay
			}

			kaijuArr[0].CheatServerAge(serverId, startServerAge)
			if kaijuArr[0].GetLastErr() != nil {
				t.Fatalf(color.Red("cheat server age: %v"), kaijuArr[0].GetLastErr())
			}

			for _, k := range kaijuArr {
				k.TrackStatus()
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("track status: %v"), k.GetLastErr())
				}
			}
		}

		// 점수 누적하여 랭킹에 등록되게 한다
		for _, k := range kaijuArr {
			accumFestivalScore(t, festivalType, k)
		}

		// 정산 테스트
		resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
		if err := triggerSettleFestivalAndValidateEnd(t, resetContent, serverId); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}

		for i, k := range kaijuArr {
			if err := checkInAndValidateNewMail(k, rankingType, t); err != nil {
				t.Fatalf(color.Red("%d: %v"), i, err)
			}
		}
	}
}

func TestGuideQuest(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaiju.CheatToUnlock(k, cms.SummonUnlockRow)
	if err := kaiju.CheatToUnlock(k, cms.SummonWasPackArr[0].UnlockNoRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	trackStore := k.Store().Track
	for _, row := range cms.GuideQuestArr {
		trackingType, ok := cms.MapQuestTypeToTrackingType(row.QuestType)
		if !ok {
			t.Fatalf(color.Red("invalid quest type: %v"), row.QuestType)
			break
		}
		playTrackKey := fmt.Sprintf("%d:%d:%d", trackingType, row.ConditionValue1, row.ConditionValue2)
		oldPlayTrackValue, ok := trackStore.PlayTracks[playTrackKey]
		if !ok {
			oldPlayTrackValue = 0
		}

		if row.QuestType == cms.QuestTypeSummonWeapon {
			packRow := cms.SummonWasPackArr[0]
			costRow := kaiju.FindSummonCostOfHighCount(packRow)
			costAmount := costRow.Amount

			kSummon := k.GetSummon()
			was := kSummon.Wass[packRow.PackIndex]
			btn := &was.Buttons[costRow.BtnSeq-1]

			if !row.UsePlayTrack {
				break
			}
			for i := 0; i <= int((row.QuestCount-oldPlayTrackValue)/costAmount); i++ {
				if costAmount > 0 {
					k.ContinueOnNoError(func() { k.CheatItem(costRow.ItemNoRow.No, int(costAmount)) })
				}

				packet := &c2l.FSummonWasGazua{
					ResetCounter: k.SummonResetCounter(),
					No:           packRow.No,
					BtnNo:        costRow.No,
					BtnCount:     btn.Count,
					CostAmount:   costAmount,
					CostAmount2:  0,
				}
				k.ContinueOnNoError(func() { k.SummonWasGazua(packet) })
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("summon was gazua: %v"), k.GetLastErr())
				}
			}
		} else if row.QuestType == cms.QuestTypeDarkLv {
			k.CheatDarkLvUp(int(row.QuestCount))
		} else {
			// TODO: 다른 quest type 구현
			break
		}

		k.TrackGuideQuestReward()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("track guide quest reward: %v"), k.GetLastErr())
		}
		respReward := k.LastL2cPacket().(*l2c.FTrackGuideQuestReward)
		if len(respReward.ItemDiff) != 1 {
			t.Fatalf(color.Red("item diff count mismatch: %v != %v"), len(respReward.ItemDiff), 1)
		}
		if respReward.ItemDiff[0].No != row.ItemNo ||
			respReward.ItemDiff[0].Amount != cms.FI64Id(row.Amount) {
			t.Fatalf(color.Red("item diff mismatch: %v != %v"), respReward.ItemDiff[0],
				cms.FI64Id(row.Amount))
		}
	}
}

func testSummonEvent(t *testing.T, k *kaiju.FKaiju, etPackRow *cms.FEventTemplatePackRow) {
	summonPackRow := etPackRow.SummonTemplateNoRows[0].SummonEventPackNoRow
	slotPityCounts := kaiju.GatherSummonEventSlotPityCounts(summonPackRow)
	maxPityCount := slices.Max(slotPityCounts)
	summonCount := maxPityCount

	summon2Times := (summonCount / summonPackRow.SummonCount2) - 2
	summon1Times := (summonCount -
		(summon2Times * summonPackRow.SummonCount2)) / summonPackRow.SummonCount
	summon1Count := summon1Times * summonPackRow.SummonCount
	summon2Count := summon2Times * summonPackRow.SummonCount2
	summonCount = summon1Count + summon2Count
	cost1Amount := int(summonPackRow.Amount * summon1Times)
	cost2Amount := int(summonPackRow.Amount2 * summon2Times)

	accRewardPointToGet := 0
	var accRewardableByCost1, accRewardableByCost2 bool
	if summonPackRow.ItemNo == summonPackRow.AccRewardPackNoRow.PointItemNo {
		accRewardPointToGet += cost1Amount
		accRewardableByCost1 = true
	}
	if summonPackRow.Item2No == summonPackRow.AccRewardPackNoRow.PointItemNo {
		accRewardPointToGet += cost2Amount
		accRewardableByCost2 = true
	}

	maxAccRewardablePoint :=
		kaiju.CalcSummonEventPointToGetAllAccReward(summonPackRow.AccRewardPackNoRow)
	if cost := maxAccRewardablePoint - accRewardPointToGet; cost > 0 {
		if accRewardableByCost2 {
			times := int32(cost)/summonPackRow.Amount2 + 1
			summon2Times += times
			summon2Count = summon2Times * summonPackRow.SummonCount2
			cost2Amount = int(summonPackRow.Amount2 * summon2Times)
			accRewardPointToGet += int(times * summonPackRow.Amount2)
		} else if accRewardableByCost1 {
			times := int32(cost)/summonPackRow.Amount + 1
			summon1Times += times
			summon1Count = summon1Times * summonPackRow.SummonCount
			cost1Amount = int(summonPackRow.Amount * summon1Times)
			accRewardPointToGet += int(times * summonPackRow.Amount)
		} else {
			t.Fatal(color.Red("no point item"))
		}
		summonCount = summon1Count + summon2Count
	}

	t.Logf("%v preparing to try %d %d times / %d %d summons each time: total %d summons", nowString(),
		summon1Times, summon2Times, summonPackRow.SummonCount, summonPackRow.SummonCount2,
		summonCount)
	t.Logf("%v num slots %d max pity of slots %d max rewardable acc point %d", nowString(),
		len(slotPityCounts), maxPityCount, maxAccRewardablePoint)

	kaiju.CheatToUnlock(k, etPackRow.UnlockNoRow)
	k.ContinueOnNoError(func() { k.CheatItem(summonPackRow.ItemNo, cost1Amount) })
	k.ContinueOnNoError(func() { k.CheatItem(summonPackRow.Item2No, cost2Amount) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}

	t.Logf("%v summon starts", nowString())

	for range summon1Times {
		k.ContinueOnNoError(func() { k.TrackEventGazua(summonPackRow, true) })
	}
	for range summon2Times {
		k.ContinueOnNoError(func() { k.TrackEventGazua(summonPackRow, false) })
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}
	t.Logf("%v summon ended", nowString())

	myBoard := k.FindSummonEventBoard(summonPackRow.No)
	accReward := &myBoard.AccReward
	if accReward.Point != accRewardPointToGet {
		t.Fatalf(color.Red("summon count and point mismatch: %d != %d"),
			accReward.Point, accRewardPointToGet)
	}

	k.TrackEventGetSummonAccReward(summonPackRow)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}

	if accReward.RewardedStep != len(summonPackRow.AccRewardPackNoRow.AccRewardNo) {
		t.Fatalf(color.Red("rewarded step mismatch: %d != %d"),
			accReward.RewardedStep, len(summonPackRow.AccRewardPackNoRow.AccRewardNo))
	}

	t.Logf("%v verified acc reward", nowString())

	slots := myBoard.Slots
	totalPickCount := int32(0)
	for i := range slots {
		slot := &slots[i]
		totalPickCount += slot.PickCount
		if slotPityCounts[i] > 0 {
			if slot.PickCount <= 0 {
				t.Fatalf(color.Red("slot %d pick count should be > 0"), i)
			}
			if slot.PityCount >= slotPityCounts[i] {
				t.Fatalf(color.Red("slot %d pity count should be < %d"), i, slotPityCounts[i])
			}
		}
	}
	if totalPickCount != int32(summonCount) {
		t.Fatalf(color.Red("total pick count of slots mismatch: %d != %d"), totalPickCount, summonCount)
	}
	t.Logf("%v verified slot picks", nowString())

	if myBoard.SelectedNo != summonPackRow.SelectedNo {
		t.Fatalf(color.Red("selected no mismatch: %d != %d"),
			myBoard.SelectedNo, summonPackRow.SelectedNo)
	}
	itemPackRow := summonPackRow.SelectedNoRow.SummonEventItemPackNoRow
	if len(itemPackRow.SummonEventItemNo) > 1 {
		t.Logf("%v changing summon item", nowString())
		for i := 1; i < len(itemPackRow.SummonEventItemNo); i++ {
			itemNo := itemPackRow.SummonEventItemNo[i]
			k.TrackEventSelectSummonItem(summonPackRow, itemNo)
			if myBoard.SelectedNo != itemNo {
				t.Fatalf(color.Red("changing selected no failed: %d != %d"), myBoard.SelectedNo, itemNo)
			}
		}
	}
}

func testSettleAntPackRanking(t *testing.T, antPackNo cms.FDgAntPackNo) {
	var rankingType cms.ERankingType
	if antPackNo == cms.FreyjaMAntPackNo {
		rankingType = cms.RankingTypeAntMagic
	} else {
		rankingType = cms.RankingTypeAntPhysical
	}

	countKaiju := cms.RankerCountToSettle[rankingType] + 10
	kaijuArr := make([]*kaiju.FKaiju, countKaiju)

	var failCount atomic.Int32
	var wg sync.WaitGroup

	t.Logf("%v creating %d kaiju", nowString(), countKaiju)

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			var err error
			kaijuArr[index], err = prepareSettleAnt(antPackNo, index)
			if err != nil {
				failCount.Add(1)
			}
		}(index)
	}
	wg.Wait()

	if !gKeepTestDb {
		defer func() {
			for _, k := range kaijuArr {
				if k != nil {
					removeKaijuFromDb(k)
				}
			}
		}()
	}

	if failCount.Load() > 0 {
		t.Fatal(color.Red("prepare kaiju failed"))
	}

	if err := triggerSettleAntAndValidateEnd(antPackNo, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], rankingType, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	for i, k := range kaijuArr {
		scoreEndFreyja(k, antPackNo, i)
		if err := k.GetLastErr(); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}

	if err := triggerSettleAntAndValidateEnd(antPackNo, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := range kaijuArr {
		if err := checkInAndValidateNewMail(kaijuArr[i], rankingType, t); err != nil {
			t.Fatalf(color.Red("%d: %v"), i, err)
		}
	}
}

func prepareSettleAdv(winCount int) (*kaiju.FKaiju, error) {
	k, err := prepareDevToPlay()
	if err != nil {
		return nil, err
	}

	k.AdvCreate()
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.RankingUnlockRow) })
	k.ContinueOnNoError(func() { k.AdvWin(k.GetAdv().CurrentStageRow.No, false) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })

	for i := 0; i < winCount; i++ {
		k.ContinueOnNoError(func() { k.AdvWin(k.GetAdv().CurrentStageRow.No, false) })
	}

	return k, tryClearMailbox(k)
}

func prepareSettleAnt(antPackNo cms.FDgAntPackNo, winCount int) (*kaiju.FKaiju, error) {
	k, err := prepareDevToPlay()
	if err != nil {
		return nil, err
	}

	k.AdvCreate()
	k.ContinueOnNoError(func() { k.AdvWin(k.GetAdv().CurrentStageRow.No, false) })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })

	scoreEndFreyja(k, antPackNo, winCount)

	return k, tryClearMailbox(k)
}

func prepareSettleGuildReyja(guildId cms.FGuildId, guildIndex int) (*kaiju.FKaiju, error) {
	k, err := prepareDevToPlay()
	if err != nil {
		return nil, err
	}

	antPackNo := cms.ReyjaAntPackNo

	k.AdvCreate()
	k.ContinueOnNoError(func() { k.AdvWin(k.GetAdv().CurrentStageRow.No, false) })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })
	k.ContinueOnNoError(func() { k.SocialRegisterRanking() })

	kaiju.CheatToUnlock(k, cms.GuildUnlockRow)

	if guildId.IsInvalid() {
		guildName := fmt.Sprintf("BOTG%d", guildIndex)
		k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost)) })
		k.ContinueOnNoError(func() { k.SocialGuildCreate(guildName, cms.GuildJoinPolicyAuto) })
	} else {
		k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost)) })
		k.ContinueOnNoError(func() { k.SocialGuildJoin(guildId) })
	}

	scoreEndReyja(k, antPackNo, guildIndex+1)

	return k, tryClearMailbox(k)
}

func scoreEndFreyja(k *kaiju.FKaiju, antPackNo cms.FDgAntPackNo, winCount int) {
	damage := float64(1001 + winCount)
	bossLv := int32(1)

	costItem := cms.DgAntPack[antPackNo].ContentTicketNoRow.TicketItemNo
	k.ContinueOnNoError(func() { k.CheatItem(costItem, 1) })
	k.ContinueOnNoError(func() { k.ReqDgEnterAnt(antPackNo) })
	k.ContinueOnNoError(func() { k.ReqDgEndFreyja(antPackNo, damage, int32(bossLv)) })
}

func scoreEndReyja(k *kaiju.FKaiju, antPackNo cms.FDgAntPackNo, winCount int) {
	costItem := cms.DgAntPack[antPackNo].ContentTicketNoRow.TicketItemNo
	k.ContinueOnNoError(func() { k.CheatItem(costItem, 1) })
	k.ContinueOnNoError(func() { k.ReqDgEnterAnt(antPackNo) })
	k.ContinueOnNoError(func() { k.ReqDgStartReyjaPlay(cms.FI64Id(time.Now().Unix())) })
	k.ContinueOnNoError(func() { k.ReqDgEndReyjaPlay(int32(winCount)) })
}

func checkInAndValidateNewMail(k *kaiju.FKaiju, rankingType cms.ERankingType, t *testing.T) error {
	k.ContinueOnNoError(func() { k.CheckInStatus() })
	k.ContinueOnNoError(func() { k.MailStatus() })
	if k.GetLastErr() != nil {
		return fmt.Errorf("check in and mail status: %v", k.GetLastErr())
	}

	status := k.GetLastCheckInStatus()
	if !status.RefreshMail {
		return fmt.Errorf("refresh mail should be true")
	}

	if !hasRankingRewardMail(k, rankingType, t) {
		return fmt.Errorf("no ranking reward mail")
	}

	return tryClearMailbox(k)
}

func triggerSettleAdvAndValidateEnd(t *testing.T) error {
	settleKey := wredis.MakeAdvRankingSettleKey(1)
	world.IncResetCounter(cms.ResetContentAdvWeekly)

	t.Logf("%v sleeping %v to wait for settlement", nowString(), gconf.AdvRanking.RefreshInterval)
	time.Sleep(gconf.AdvRanking.RefreshInterval)

	redisRc, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	resetCounter := world.ResetCounter(cms.ResetContentAdvWeekly)
	if redisRc != resetCounter || err != nil {
		return fmt.Errorf("reset counter mismatch: %v != %v error %v", redisRc, resetCounter, err)
	}

	return nil
}

func triggerSettleAntAndValidateEnd(antPackNo cms.FDgAntPackNo, t *testing.T) error {
	settleKey := wredis.MakeAntRankingSettleKey(1, antPackNo)
	world.IncResetCounter(cms.ResetContentDgWeekly)

	t.Logf("%v sleeping %v to wait for settlement", nowString(), gconf.AntRanking.RefreshInterval)
	time.Sleep(gconf.AntRanking.RefreshInterval)

	redisRc, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if redisRc != resetCounter || err != nil {
		return fmt.Errorf("reset counter mismatch: %v != %v error %v", redisRc, resetCounter, err)
	}

	return nil
}

func triggerSettleGuildReyjaAndValidateEnd(t *testing.T) error {
	settleKey1 := wredis.MakeGuildReyjaRankingSettleKey(1)
	settleKey2 := wredis.MakeRankingSettleKeyByName(
		wredis.MakeClusterRankingName(cms.RankingTypeGuildMemberReyja))
	world.IncResetCounter(cms.ResetContentDgWeekly)

	t.Logf("%v sleeping %v to wait for settlement", nowString(), gconf.ClusterRanking.RefreshInterval)
	time.Sleep(gconf.ClusterRanking.RefreshInterval)

	redisRc1, err := wredis.HGetInt(settleKey1, wredis.GResetCounterField)
	if err != nil {
		return fmt.Errorf("failed to get redis counter %s: %w", settleKey1, err)
	}
	redisRc2, err := wredis.HGetInt(settleKey2, wredis.GResetCounterField)
	if err != nil {
		return fmt.Errorf("failed to get redis counter %s: %w", settleKey2, err)
	}

	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if redisRc1 != resetCounter {
		return fmt.Errorf("guild reset counter mismatch: %v != %v", redisRc1, resetCounter)
	}
	if redisRc2 != resetCounter {
		return fmt.Errorf("member reset counter mismatch: %v != %v", redisRc2, resetCounter)
	}

	return nil
}

func triggerSettleFestivalAndValidateEnd(t *testing.T, resetContent cms.EResetContent,
	serverId cms.FServerId) error {

	settleKey := wredis.MakeRankingSettleKey(wredis.MakeFestivalRankingName(resetContent), serverId)
	world.IncServerResetCounter(serverId, resetContent)

	t.Logf("%v sleeping %v to wait for settlement", nowString(), gconf.FestivalRanking.RefreshInterval)
	time.Sleep(gconf.FestivalRanking.RefreshInterval)

	redisRc, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	resetCounter := world.ServerResetCounter(serverId, resetContent)
	if redisRc != resetCounter || err != nil {
		return fmt.Errorf("reset counter mismatch: %v != %v error %v", redisRc, resetCounter, err)
	}

	return nil
}

func hasRankingRewardMail(k *kaiju.FKaiju, rankingType cms.ERankingType, t *testing.T) bool {
	t.Logf("%v account: %d total mails: %d", nowString(), k.AccountId(),
		k.Store().Mailbox.Mails.Len())

	for elem := k.Store().Mailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value

		packRow := cms.RankingPackRowsByType[rankingType]
		for _, row := range packRow.RankingRewardNoRows {
			if row.MailTitleTextNo == mail.HeaderTextNo {
				t.Logf("%v account: %d | mail body: %v | items: %v", nowString(),
					k.AccountId(), cms.Text[mail.BodyTextNo].Text, mail.AttachedItems)
				return true
			}
		}
	}

	return false
}

func validateCombatPreset(k *kaiju.FKaiju, masekiSlot int32) error {
	myHero := k.GetHero()

	if myHero.CombatPreset.Entries[1].SubPresets[cms.CpSubTypeGirlSkill] != 2 {
		return fmt.Errorf("preset set sub type failed")
	}
	if myHero.CpContents[cms.CpContentAdv] != 9 {
		return fmt.Errorf("preset set content failed")
	}
	cp0 := myHero.CombatPreset.Entries[0]
	if cp0.Name != "카이주1번설정입니다" {
		return fmt.Errorf("preset set name failed")
	}
	cp9 := myHero.CombatPreset.Entries[9]
	if cp0.SubPresets[cms.CpSubTypeGirlWeaponLook] != cp9.SubPresets[cms.CpSubTypeGirlWeaponLook] {
		return fmt.Errorf("girl weapon look preset not copied")
	}
	if cp0.SubPresets[cms.CpSubTypeLordWeaponLook] != cp9.SubPresets[cms.CpSubTypeLordWeaponLook] {
		return fmt.Errorf("lord weapon look preset not copied")
	}

	item := kaiju.PickFirstOwnedMasekiItem(k)
	if myHero.MasekiPresets.Presets[3].Slots[masekiSlot] != item.GetId() {
		return fmt.Errorf("preset bind maseki failed")
	}
	if myHero.MasekiPresets.Presets[2].Name != "마세키2번" {
		return fmt.Errorf("preset set maseki name failed")
	}

	if myHero.Lumi.Presets[9].Name != "루미9번" {
		return fmt.Errorf("preset set lumi name failed")
	}

	return nil
}

func validateLookupPlayer(k *kaiju.FKaiju) error {
	lp := k.LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if lp.RegServer.ServerId != k.GetHero().RegServer.ServerId {
		return fmt.Errorf("unexpected server: %v != %v", lp.RegServer.ServerId, k.GetHero().RegServer.ServerId)
	}
	if len(lp.Preset.CombatPresets) != int(cms.PresetMax) {
		return fmt.Errorf("unexpected preset count: %v", len(lp.Preset.CombatPresets))
	}
	if lp.Preset.CombatPresets[0].SubPresets[cms.CpSubTypeLordSkill] != cms.PresetLordOffset {
		return fmt.Errorf("unexpected sub preset lord skill")
	}

	talentCount := 0
	for i := range lp.Talent.TalentPresets {
		tp := &lp.Talent.TalentPresets[i]
		for j := range tp.Talents {
			t := &tp.Talents[j]
			if !t.No.IsInvalid() {
				talentCount++
			}
		}
	}
	if talentCount != 1 {
		return fmt.Errorf("unexpected talent count: %v", talentCount)
	}

	wmType := cms.WeaponMasteryTypeMagic
	wmSlotInfo := lp.Mastery.WmSlots[wmType].Slots[0]
	if wmSlotInfo.Lv != 2 {
		return fmt.Errorf("unexpected weapon mastery level")
	}

	if lp.Equip.Slots[cms.EquipSlotTypeWeaponP].EffectNo != world.PhysicalDefaultEquip.No {
		return fmt.Errorf("no effect physicalDefaultEquip found in the equipment")
	}
	equipItemFound := false
	for _, item := range lp.Equip.Items {
		if item.No == world.PhysicalDefaultEquip.ItemNo {
			equipItemFound = true
			break
		}
	}
	if !equipItemFound {
		return fmt.Errorf("no basic physicalDefaultEquipItem found in the equipment")
	}

	skillItemNo := cms.SkillItemArr[0].ItemNo
	skillItemFound := false
	for _, item := range lp.Skill.Items {
		if item.No == skillItemNo {
			skillItemFound = true
			break
		}
	}
	if !skillItemFound {
		return fmt.Errorf("no skill item found in the skill")
	}

	if lp.Job.GirlJobNo != cms.InitialGirlJobRow.No || lp.Job.LordJobNo != cms.InitialLordJobRow.No {
		return fmt.Errorf("invalid initial job")
	}

	if lp.Maseki.AlchemyGrade != 1 {
		return fmt.Errorf("invalid alchemy grade: %d", lp.Maseki.AlchemyGrade)
	}
	if len(lp.Maseki.Presets[0].Slots) != int(cms.MasekiSlotMax) {
		return fmt.Errorf("invalid maseki preset slot count")
	}

	if lp.Mastery.HuntTraining.Grade != 1 {
		return fmt.Errorf("invalid hunt training grade: %d", lp.Mastery.HuntTraining.Grade)
	}

	if !lp.IsOnline {
		return fmt.Errorf("myself should be online")
	}

	if lp.Basic.LastLogoutUs != cms.FI64Id(cms.DateTimeZeroUs) {
		return fmt.Errorf("last logout should be time zero: %d", lp.Basic.LastLogoutUs)
	}

	if len(lp.Mate.Mates) == 0 {
		return fmt.Errorf("no mate found")
	}

	if lp.Mate.Mates[0].GearLvSlots[0] != 1 {
		return fmt.Errorf("invalid mate gear lv")
	}

	if lp.Mate.Lv == 0 {
		return fmt.Errorf("invalid mate lv")
	}

	if lp.Mate.DuelLv == 0 {
		return fmt.Errorf("invalid mate duel lv")
	}

	return nil
}

func removeTestServers(lastServer *server.FServerExpose) {
	wdb.GetDbe().Modify("DELETE FROM servers WHERE server_id > ?", lastServer.ServerId)
	wdb.GetDbe().Modify("UPDATE servers SET population = ? WHERE server_id = ?",
		lastServer.Population, lastServer.ServerId)
}

func accumFestivalScore(t *testing.T, festivalType cms.EFestivalType, k *kaiju.FKaiju) {
	summonCategoryType, isSummon := cms.MapFestivalTypeToSummonCategory(festivalType)
	if isSummon {
		summonWasPackRow := cms.SummonWasPackByType[summonCategoryType]
		costRow := random.PickItem(summonWasPackRow.SummonCostNoRows)
		testSummonPackBtn(t, k, summonWasPackRow, costRow)
	} else if festivalType == cms.FestivalTypeStage {
		if k.GetAdv().CurrentStageRow == nil {
			k.AdvCreate()
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("create adv: %v"), k.GetLastErr())
			}
		}
		k.AdvWin(k.GetAdv().CurrentStageRow.No, false)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("adv win: %v"), k.GetLastErr())
		}
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("accumulate festival score: %v"), k.GetLastErr())
	}
}

func TestShouldReset(t *testing.T) {
	loc := time.Now().Location()
	base := time.Date(2025, 5, 21, 0, 0, 0, 0, loc)

	tests := []struct {
		name         string
		cycle        cms.EResetCycle
		lastReset    time.Time
		now          time.Time
		resetHour    int
		resetWeekday time.Weekday
		resetDay     int
		want         bool
	}{
		// Daily
		{"daily_not_missed_before_reset", cms.ResetCycleDaily, base.AddDate(0, 0, -1).Add(11 * time.Hour), base.Add(10 * time.Hour), 11, 0, 0, false},
		{"daily_missed_yesterday_before_reset", cms.ResetCycleDaily, base.AddDate(0, 0, -2).Add(10 * time.Hour), base.Add(10 * time.Hour), 11, 0, 0, true},
		{"daily_after_reset", cms.ResetCycleDaily, base.Add(10 * time.Hour), base.Add(12 * time.Hour), 11, 0, 0, true},
		{"daily_already_reset_today", cms.ResetCycleDaily, base.Add(12 * time.Hour), base.Add(13 * time.Hour), 11, 0, 0, false},
		{"daily_equal_last_reset", cms.ResetCycleDaily, base.Add(11 * time.Hour), base.Add(11 * time.Hour), 11, 0, 0, false},
		// Weekly
		{"weekly_not_missed_before_reset", cms.ResetCycleWeekly, base.AddDate(0, 0, -7).Add(12 * time.Hour), base.Add(10 * time.Hour), 11, time.Wednesday, 0, false},
		{"weekly_missed_last_week_before_reset", cms.ResetCycleWeekly, base.AddDate(0, 0, -14).Add(10 * time.Hour), base.Add(10 * time.Hour), 11, time.Wednesday, 0, true},
		{"weekly_after_reset", cms.ResetCycleWeekly, base.AddDate(0, 0, -7).Add(10 * time.Hour), base.Add(12 * time.Hour), 11, time.Wednesday, 0, true},
		{"weekly_already_reset_this_week", cms.ResetCycleWeekly, base.Add(12 * time.Hour), base.Add(13 * time.Hour), 11, time.Wednesday, 0, false},
		{"weekly_equal_last_reset", cms.ResetCycleWeekly, time.Date(2025, 5, 21, 11, 0, 0, 0, loc), time.Date(2025, 5, 21, 12, 0, 0, 0, loc), 11, time.Wednesday, 0, false},
		{"weekly_sunday_missed", cms.ResetCycleWeekly, time.Date(2025, 5, 18, 10, 0, 0, 0, loc), time.Date(2025, 5, 25, 10, 0, 0, 0, loc), 9, time.Sunday, 0, true},
		{"weekly_sunday_equal", cms.ResetCycleWeekly, time.Date(2025, 5, 25, 9, 0, 0, 0, loc), time.Date(2025, 5, 25, 10, 0, 0, 0, loc), 9, time.Sunday, 0, false},
		{"weekly_future_missed", cms.ResetCycleWeekly, time.Date(2025, 5, 15, 9, 0, 0, 0, loc), time.Date(2025, 5, 21, 10, 0, 0, 0, loc), 9, time.Friday, 0, true},
		{"weekly_future_not_missed", cms.ResetCycleWeekly, time.Date(2025, 5, 16, 9, 0, 0, 0, loc), time.Date(2025, 5, 21, 10, 0, 0, 0, loc), 9, time.Friday, 0, false},
		// Monthly
		{"monthly_not_missed_before_reset", cms.ResetCycleMonthly, time.Date(2025, 4, 15, 12, 0, 0, 0, loc), time.Date(2025, 5, 14, 10, 0, 0, 0, loc), 11, 0, 15, false},
		{"monthly_missed_last_month_before_reset", cms.ResetCycleMonthly, time.Date(2025, 3, 15, 10, 0, 0, 0, loc), time.Date(2025, 5, 14, 10, 0, 0, 0, loc), 11, 0, 15, true},
		{"monthly_after_reset", cms.ResetCycleMonthly, time.Date(2025, 5, 14, 10, 0, 0, 0, loc), time.Date(2025, 5, 15, 12, 0, 0, 0, loc), 11, 0, 15, true},
		{"monthly_already_reset_this_month", cms.ResetCycleMonthly, time.Date(2025, 5, 15, 12, 0, 0, 0, loc), time.Date(2025, 5, 16, 9, 0, 0, 0, loc), 11, 0, 15, false},
		{"monthly_equal_last_reset", cms.ResetCycleMonthly, time.Date(2025, 5, 15, 11, 0, 0, 0, loc), time.Date(2025, 5, 16, 9, 0, 0, 0, loc), 11, 0, 15, false},
		{"monthly_before_reset_missed", cms.ResetCycleMonthly, time.Date(2025, 4, 15, 10, 0, 0, 0, loc), time.Date(2025, 5, 10, 10, 0, 0, 0, loc), 11, 0, 15, true},
		{"monthly_before_reset_not_missed", cms.ResetCycleMonthly, time.Date(2025, 4, 16, 10, 0, 0, 0, loc), time.Date(2025, 5, 10, 10, 0, 0, 0, loc), 11, 0, 15, false},
		{"non_leap_feb_end", cms.ResetCycleMonthly, time.Date(2025, 1, 28, 10, 0, 0, 0, loc), time.Date(2025, 2, 27, 10, 0, 0, 0, loc), 11, 0, 30, true},
		{"leap_feb_end", cms.ResetCycleMonthly, time.Date(2024, 1, 28, 10, 0, 0, 0, loc), time.Date(2024, 2, 27, 10, 0, 0, 0, loc), 11, 0, 30, true},
		{"monthly_april_fallback_missed", cms.ResetCycleMonthly, time.Date(2025, 3, 31, 10, 0, 0, 0, loc), time.Date(2025, 4, 30, 10, 0, 0, 0, loc), 9, 0, 31, true},
		{"monthly_april_fallback_not_missed", cms.ResetCycleMonthly, time.Date(2025, 4, 30, 9, 0, 0, 0, loc), time.Date(2025, 4, 30, 10, 0, 0, 0, loc), 9, 0, 31, false},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if got := cms.ShouldReset(tc.cycle, tc.lastReset, tc.now, tc.resetHour, tc.resetWeekday, tc.resetDay); got != tc.want {
				t.Errorf("%s: ShouldReset(cycle=%v, lastReset=%v, now=%v, resetHour=%d, resetWeekday=%v, resetDay=%d) = %v; want %v",
					tc.name, tc.cycle, tc.lastReset, tc.now, tc.resetHour, tc.resetWeekday, tc.resetDay, got, tc.want)
			}
		})
	}
}

func filterValidFestivalSchedules(t *testing.T) map[cms.EFestivalType]*cms.FFestivalScheduleRow {
	const testOnlyStage = false

	notImplemented := []cms.EFestivalType{
		cms.FestivalTypeLumi,
		cms.FestivalTypeDgTraining,
		cms.FestivalTypeWeaponMasteryMagic,
		cms.FestivalTypeWeaponMasteryPhysical,
	}

	validSchedules := make(map[cms.EFestivalType]*cms.FFestivalScheduleRow)
	for festivalType, scheduleRow := range cms.FestivalScheduleByType {
		rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)
		rankingPackRow := cms.RankingPackRowsByType[rankingType]
		if rankingPackRow == nil {
			t.Logf("%v festival type %v release has no ranking pack, skipping", nowString(),
				festivalType)
			continue
		}

		if slices.Contains(notImplemented, festivalType) {
			// 기획상 아직 미구현
			t.Logf("%v festival type %v not implemented yet, skipping", nowString(),
				festivalType)
			continue
		}

		if testOnlyStage && festivalType != cms.FestivalTypeStage {
			t.Logf("%v festival type %v release is not stage, skipping", nowString(),
				festivalType)
			continue
		}

		validSchedules[festivalType] = scheduleRow
	}

	return validSchedules
}

func logGuildRank(t *testing.T, msg string, rank *co.FGuildRank) {
	t.Logf("%v %s: guildId %d, guildName %s, serverId %d, rank %d, score %.0f, time %v",
		nowString(), msg, rank.GuildId, rank.Name, rank.ServerId, rank.Rank, rank.Score,
		time.Unix(int64(rank.WinTimeUs), 0))
}

func testRouletteOfQuestPack(t *testing.T, k *kaiju.FKaiju, packRow *cms.FRoulettePackRow) {
	myCheckIn := k.GetCheckIn()

	ticket := myCheckIn.MapByItemTicket[packRow.ContentTicketNo]
	if ticket == nil {
		t.Fatalf(color.Red("no roulette ticket: %d"), packRow.ContentTicketNo)
	}

	t.Logf("%v roulette ticket: %d", nowString(), ticket.GetAmount())

	tryCount := ticket.GetAmount()

	k.CheatItem(ticket.Item.Row.No, 5)
	tryCount += 5

	for i := range tryCount {
		k.CheckInSpinRoulette(packRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("%v"), k.GetLastErr())
		}
		packet := k.LastL2cPacket().(*l2c.FCheckInSpinRoulette)
		t.Logf("%v %d roulette result: dice(%d) %v", nowString(), i+1,
			packet.RouletteIndex, packet.DisplayResults)
	}

	content, _ := cms.TicketResetCycleToResetContent(ticket.Row.ResetCycle)
	world.IncResetCounter(content)

	k.CheatItem(ticket.Item.Row.No, 5)
	tryCount = 5

	t.Logf("%v roulette ticket after reset: %d", nowString(), ticket.GetAmount())

	for i := range tryCount {
		k.CheckInSpinRoulette(packRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("%v"), k.GetLastErr())
		}
		packet := k.LastL2cPacket().(*l2c.FCheckInSpinRoulette)
		t.Logf("%v %d roulette result: dice(%d) %v", nowString(), i+1,
			packet.RouletteIndex, packet.DisplayResults)
	}
}

*/