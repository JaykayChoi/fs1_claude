package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/lobbyd/aid"
	"fs1/lobbyd/wdb"
	"testing"

	"github.com/google/uuid"
)

// initial items now come from cms.DefaultItemArr (no longer gconf)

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

// func TestRedisAdvRankingPrecision(t *testing.T) {
// 	maxDifficulty := int(wdb.AdvScoreMaxDifficulty)
// 	maxStage := cms.FAdvStageNo(wdb.AdvScoreMaxStage)
// 	score := wdb.ConvertToAdvScore(maxDifficulty, maxStage)

// 	// replace timestamp with max value
// 	score = score | wdb.AdvScoreMaxTimestamp

// 	if err := wredis.ZAdd("test_ranking", cms.FUserId(1), score); err != nil {
// 		t.Fatalf("%v", err)
// 	}

// 	defer func() {
// 		wredis.Del("test_ranking")
// 	}()

// 	rs, err := wredis.ZRevRankWithScore("test_ranking", cms.FUserId(1))
// 	if err != nil {
// 		t.Fatalf("%v", err)
// 	}

// 	loadedScore := uint64(rs.Score)
// 	if loadedScore != score {
// 		t.Fatalf("score mismatch: %d != %d", loadedScore, score)
// 	}

// 	loadedDifficulty, loadedStage := wdb.ConvertFromAdvScore(uint64(rs.Score))
// 	if loadedDifficulty != maxDifficulty || loadedStage != maxStage {
// 		t.Fatalf("difficulty/stage mismatch: %d/%d != %d/%d",
// 			loadedDifficulty, loadedStage, maxDifficulty, maxStage)
// 	}
// }

// func createTestAccount() (cms.FAccountId, cms.FUserId, error) {
// 	id := aid.New()
// 	if id == 0 {
// 		return 0, 0, fmt.Errorf("aid shutdown")
// 	}

// 	param := &wdb.FAccountToCreate{
// 		Id:          id,
// 		Platform:    "Bot",
// 		DeviceId:    uuid.New(),
// 		AccountType: cms.AccountTypeDeveloper,
// 	}

// 	err := wdb.CreateGuestAccount(param)
// 	if err != nil {
// 		return 0, 0, fmt.Errorf("create test account: %w", err)
// 	}
// 	err = wdb.CreateUser(id, testServerId)
// 	if err != nil {
// 		return 0, 0, fmt.Errorf("create user: %w", err)
// 	}

// 	user, err := wdb.GetUserAnyServer(id)

// 	return id, user.Id, err
// }

// DisableUserInitialItems / RestoreUserInitialItems removed:
// initial items now come from cms.DefaultItemArr at account creation time.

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
	wdb.GetDbe().Modify("DELETE FROM nicknames WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM items WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM vaults WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guests WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM apple_accounts WHERE account_id = ?", accountId)
	wdb.GetDbe().Modify("DELETE FROM google_accounts WHERE account_id = ?", accountId)
	// FS1-CLEANUP: walking-skeleton 신규 user-FK 테이블. `harness/cleanup.go` 의
	// `deleteTestRows` 와 sync 유지. 정책: `.claude/rules/GO_TEST_POLICY.md` §3.
	wdb.GetDbe().Modify("DELETE FROM facilities WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM crews WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM fleets WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM ships WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mails WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mail_pendings WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM main_quests WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM play_tracks WHERE user_id = ?", userId)

	// wredis.Del(wredis.MakeHeroKey(userId))
	// lastServer := server.GetLast()
	// for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
	// 	wredis.ZRem(wredis.MakeAdvRankingKey(serverId), userId)
	// 	wredis.ZRem(wredis.MakeMateAdvRankingKey(serverId), userId)
	// }

	// nowArenaResetCounter := world.ResetCounter(cms.ResetContentArenaWeekly)
	// for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
	// 	counter := gInitialResetCounter[cms.ResetContentArenaWeekly]
	// 	for ; counter <= nowArenaResetCounter; counter++ {
	// 		wredis.ZRem(wredis.MakeArenaGirlRankingKey(clusterId, counter), userId)
	// 		wredis.ZRem(wredis.MakeArenaLordRankingKey(clusterId, counter), userId)
	// 	}

	// 	wredis.ZRem(wredis.MakeMateAdvRankingKeyInCluster(clusterId), userId)
	// }

	// nowDgWeeklyResetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	// for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
	// 	counter := gInitialResetCounter[cms.ResetContentDgWeekly]
	// 	for ; counter <= nowDgWeeklyResetCounter; counter++ {
	// 		wredis.ZRem(wredis.MakeAntRankingKey(serverId, cms.FreyjaMAntPackNo, counter), userId)
	// 		wredis.ZRem(wredis.MakeAntRankingKey(serverId, cms.FreyjaPAntPackNo, counter), userId)

	// 		for _, row := range cms.DgMainCategory {
	// 			if row.RankingPackNoRow == nil {
	// 				continue
	// 			}
	// 			wredis.ZRem(wredis.MakeDgMainRankingKey(serverId, row.RankingPackNoRow.RankingType, counter), userId)
	// 		}
	// 	}
	// }

	// nowGuildRaidResetCounter := world.ResetCounter(cms.ResetContentGuildRaid)
	// for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
	// 	counter := gInitialResetCounter[cms.ResetContentGuildRaid]
	// 	for ; counter <= nowGuildRaidResetCounter; counter++ {
	// 		wredis.ZRem(wredis.MakeGuildRaidUserRankingKey(clusterId, counter), userId)
	// 	}
	// }

	// for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
	// 	if !cms.IsFestivalResetContent(e) {
	// 		continue
	// 	}

	// 	for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
	// 		nowResetCounter := world.ServerResetCounter(serverId, e)
	// 		counter := gInitialServerResetCounter[serverId][e]
	// 		for ; counter <= nowResetCounter; counter++ {
	// 			wredis.ZRem(wredis.MakeFestivalRankingKey(serverId, e, counter), userId)
	// 		}
	// 	}
	// }

	// for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
	// 	if !cms.IsEventResetContent(e) {
	// 		continue
	// 	}

	// 	nowResetCounter := world.ResetCounter(e)
	// 	for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
	// 		counter := gInitialResetCounter[e]
	// 		for ; counter <= nowResetCounter; counter++ {
	// 			for i := 0; i < int(cms.RankingTypeMax); i++ {
	// 				if !cms.IsEventRankingType(cms.ERankingType(i)) {
	// 					continue
	// 				}
	// 				wredis.ZRem(wredis.MakeEventRankingKey(serverId, cms.ERankingType(i), counter), userId)
	// 			}
	// 		}
	// 	}
	// }
}

// func removeRedisHashGuildRaidRanking(guildId cms.FGuildId) {
// 	lastServer := server.GetLast()

// 	wredis.Del(wredis.MakeGuildKey(guildId))
// 	nowGuildRaidResetCounter := world.ResetCounter(cms.ResetContentGuildRaid)
// 	for clusterId := cms.FClusterId(1); clusterId <= lastServer.ClusterId; clusterId++ {
// 		counter := gInitialResetCounter[cms.ResetContentGuildRaid]
// 		for ; counter <= nowGuildRaidResetCounter; counter++ {
// 			wredis.ZRemByGuildId(wredis.MakeGuildRaidRankingKey(clusterId, counter), guildId)
// 		}
// 	}
// }
