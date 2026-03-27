package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/lobbyd/aid"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"testing"

	"github.com/google/uuid"
)

var gHeroInitialItemsOri = []gconf.FItem{}

func TestBatchFail(t *testing.T) {
	dbe := wdb.GetDbe()
	batch, err := dbe.NewBatch()
	if err != nil {
		t.Fatalf("%v", err)
	}

	accountId := aid.New()
	deviceId := uuid.New()

	query := "INSERT INTO guests(device_id, account_id) VALUES (?, ?)"

	cdid, err := deviceId.MarshalBinary()
	if err != nil {
		t.Fatalf("%v", err)
	}

	old := dbe.GetBatchInTransaction()
	defer dbe.SetBatchInTransaction(old)

	dbe.SetBatchInTransaction(true)

	batch.ModifySingle(query, cdid, accountId)
	batch.ModifySingle(query, cdid, accountId)
	if err = batch.End(); err == nil {
		t.Fatalf("should fail")
	}

	dbe.SetBatchInTransaction(false)

	if err = batch.End(); err == nil {
		t.Fatalf("should fail")
	}

	query2 := "DELETE FROM guests WHERE account_id = ?"
	if err = dbe.ModifySingle(query2, accountId); err != nil {
		t.Fatalf("%v", err)
	}
}

func TestRedisAdvRankingPrecision(t *testing.T) {
	maxDifficulty := int(wdb.AdvScoreMaxDifficulty)
	maxStage := cms.FAdvStageNo(wdb.AdvScoreMaxStage)
	score := wdb.ConvertToAdvScore(maxDifficulty, maxStage)

	// replace timestamp with max value
	score = score | wdb.AdvScoreMaxTimestamp

	if err := wredis.ZAdd("test_ranking", cms.FUserId(1), score); err != nil {
		t.Fatalf("%v", err)
	}

	defer func() {
		wredis.Del("test_ranking")
	}()

	rs, err := wredis.ZRevRankWithScore("test_ranking", cms.FUserId(1))
	if err != nil {
		t.Fatalf("%v", err)
	}

	loadedScore := uint64(rs.Score)
	if loadedScore != score {
		t.Fatalf("score mismatch: %d != %d", loadedScore, score)
	}

	loadedDifficulty, loadedStage := wdb.ConvertFromAdvScore(uint64(rs.Score))
	if loadedDifficulty != maxDifficulty || loadedStage != maxStage {
		t.Fatalf("difficulty/stage mismatch: %d/%d != %d/%d",
			loadedDifficulty, loadedStage, maxDifficulty, maxStage)
	}
}

func createTestAccount() (cms.FAccountId, cms.FUserId, error) {
	id := aid.New()
	if id == 0 {
		return 0, 0, fmt.Errorf("aid shutdown")
	}

	param := &wdb.FAccountToCreate{
		Id:          id,
		Platform:    "Bot",
		DeviceId:    uuid.New(),
		AccountType: cms.AccountTypeDeveloper,
	}

	err := wdb.CreateGuestAccount(param)
	if err != nil {
		return 0, 0, fmt.Errorf("create test account: %w", err)
	}
	err = wdb.CreateUser(id, testServerId)
	if err != nil {
		return 0, 0, fmt.Errorf("create user: %w", err)
	}

	user, err := wdb.GetUserAnyServer(id)

	return id, user.Id, err
}

func DisableHeroInitialItems() {
	gHeroInitialItemsOri = gconf.HeroInitialItems
	gconf.HeroInitialItems = []gconf.FItem{}
}

func RestoreHeroInitialItems() {
	if gHeroInitialItemsOri != nil {
		gconf.HeroInitialItems = gHeroInitialItemsOri
	}
}

func removeKaijuFromDb(k *kaiju.FKaiju) {
	accountId := k.AccountId()
	userId := k.UserId()

	removeTestAccount(accountId, userId)
}

func removeKaijuFromDbUsingDeviceId(deviceId string) {
	var dbAccount *wdb.FAccount
	var err error

	if dbAccount, err = wdb.GetGuestAccount(uuid.MustParse(deviceId)); err != nil {
		return
	}

	userId := cms.UserIdInvalid
	if user, err := wdb.GetUser(dbAccount.Id, dbAccount.LastLoginServerId); err == nil {
		userId = user.Id
	}

	removeTestAccount(dbAccount.Id, userId)
}

func removeKaijuFromDbUsingDevAccount(accountStr string) {
	var dbAccount *wdb.FAccount
	var err error

	if dbAccount, err = wdb.GetDevAccount(accountStr); err != nil {
		return
	}

	userId := cms.UserIdInvalid
	if user, err := wdb.GetUser(dbAccount.Id, dbAccount.LastLoginServerId); err == nil {
		userId = user.Id
	}

	removeTestAccount(dbAccount.Id, userId)
}

func removeTestAccount(accountId cms.FAccountId, userId cms.FUserId) {
	wdb.GetDbe().Modify("DELETE FROM accounts WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM users WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guests WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM nicknames WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM adventures WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mate_adventures WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM rank_candidates WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM ranking_rewards WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM hunts WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM found_monsters WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM items WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM dp_transformed_items WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM vaults WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM heroes WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM talents WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM combat_presets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM hunt_rewards WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM equips WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM summon_wass WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM summon_lvs WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM summon_events WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM summon_globals WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM jobs WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM job_awaks WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM weapon_masteries WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM maseki_alchemies WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM lumis WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM collections WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM skills WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM talent_presets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mails WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mail_histories WHERE user_id = ?", userId)
	if !userId.IsInvalid() {
		wdb.GetDbe().Modify("DELETE FROM gm_mails WHERE user_id = ?", userId)
	}
	wdb.GetDbe().Modify("DELETE FROM maseki_presets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mate_commons WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mate_presets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mates WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM shops WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM public_coupons WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM vip_coupons WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM dg_ants WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM daily_check_ins WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM online_check_ins WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM ad_tickets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM item_tickets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM dg_trainings WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM dg_facilities WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM dg_shelters WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM apple_receipts WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM google_receipts WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM festivals WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM passes WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM dg_events WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM hunt_trainings WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM quests WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM play_tracks WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guide_quests WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM day_missions WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM hunt_wanted_quests WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM achievements WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM roulettes WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM apple_accounts WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM google_accounts WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM friends WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guilds WHERE master_user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM detected_hacks WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM hot_deals WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM domino_deals WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM email_accounts WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM guild_raid_users WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guild_raid_clear_rewards WHERE user_id = ?", userId)

	wredis.Del(wredis.MakeHeroKey(userId))
	lastServer := server.GetLast()
	for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
		wredis.ZRem(wredis.MakeAdvRankingKey(serverId), userId)
		wredis.ZRem(wredis.MakeMateAdvRankingKey(serverId), userId)
	}

	nowArenaResetCounter := world.ResetCounter(cms.ResetContentArenaWeekly)
	for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
		counter := gInitialResetCounter[cms.ResetContentArenaWeekly]
		for ; counter <= nowArenaResetCounter; counter++ {
			wredis.ZRem(wredis.MakeArenaGirlRankingKey(clusterId, counter), userId)
			wredis.ZRem(wredis.MakeArenaLordRankingKey(clusterId, counter), userId)
		}

		wredis.ZRem(wredis.MakeMateAdvRankingKeyInCluster(clusterId), userId)
	}

	nowDgWeeklyResetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
		counter := gInitialResetCounter[cms.ResetContentDgWeekly]
		for ; counter <= nowDgWeeklyResetCounter; counter++ {
			wredis.ZRem(wredis.MakeAntRankingKey(serverId, cms.FreyjaMAntPackNo, counter), userId)
			wredis.ZRem(wredis.MakeAntRankingKey(serverId, cms.FreyjaPAntPackNo, counter), userId)

			for _, row := range cms.DgMainCategory {
				if row.RankingPackNoRow == nil {
					continue
				}
				wredis.ZRem(wredis.MakeDgMainRankingKey(serverId, row.RankingPackNoRow.RankingType, counter), userId)
			}
		}
	}

	nowGuildRaidResetCounter := world.ResetCounter(cms.ResetContentGuildRaid)
	for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
		counter := gInitialResetCounter[cms.ResetContentGuildRaid]
		for ; counter <= nowGuildRaidResetCounter; counter++ {
			wredis.ZRem(wredis.MakeGuildRaidUserRankingKey(clusterId, counter), userId)
		}
	}

	for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
		if !cms.IsFestivalResetContent(e) {
			continue
		}

		for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
			nowResetCounter := world.ServerResetCounter(serverId, e)
			counter := gInitialServerResetCounter[serverId][e]
			for ; counter <= nowResetCounter; counter++ {
				wredis.ZRem(wredis.MakeFestivalRankingKey(serverId, e, counter), userId)
			}
		}
	}

	for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
		if !cms.IsEventResetContent(e) {
			continue
		}

		nowResetCounter := world.ResetCounter(e)
		for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
			counter := gInitialResetCounter[e]
			for ; counter <= nowResetCounter; counter++ {
				for i := 0; i < int(cms.RankingTypeMax); i++ {
					if !cms.IsEventRankingType(cms.ERankingType(i)) {
						continue
					}
					wredis.ZRem(wredis.MakeEventRankingKey(serverId, cms.ERankingType(i), counter), userId)
				}
			}
		}
	}
}

func removeRedisHashGuildRaidRanking(guildId cms.FGuildId) {
	lastServer := server.GetLast()

	wredis.Del(wredis.MakeGuildKey(guildId))
	nowGuildRaidResetCounter := world.ResetCounter(cms.ResetContentGuildRaid)
	for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
		counter := gInitialResetCounter[cms.ResetContentGuildRaid]
		for ; counter <= nowGuildRaidResetCounter; counter++ {
			wredis.ZRemByGuildId(wredis.MakeGuildRaidRankingKey(clusterId, counter), guildId)
		}
	}
}
*/
