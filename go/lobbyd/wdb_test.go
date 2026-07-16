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

// DisableUserInitialItems / RestoreUserInitialItems removed:
// initial items now come from cms.DefaultItemArr at account creation time.

func removeKaijuFromDb(k *kaiju.FKaiju) {
	accountId := k.AccountId()
	userId := k.UserId()

	removeTestAccount(accountId, userId)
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
	wdb.GetDbe().Modify("DELETE FROM shipyards WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mails WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM mail_pendings WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM main_quests WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM play_tracks WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM ports WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM crew_unhired_records WHERE user_id = ?", userId)
	// auctions/auction_sales 는 global 테이블 (PK=id) — 이 test user 가 판 매물을 seller 축으로 정리.
	wdb.GetDbe().Modify("DELETE FROM auctions WHERE seller_user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM auction_sales WHERE seller_user_id = ?", userId)
	// FS1-CLEANUP: guild 테이블 (US-010 in-process test cleanup). guilds/guild_items 는 guild_id/
	// server_id 로 키잉되므로 이 test user 가 master 인 길드의 자식행(items/members/applicants)을
	// 먼저 지운 뒤 guilds 를 지우고, 이 user 가 다른 길드에 남긴 membership/application 도 정리한다.
	// (full FS1-CLEANUP double-registration in harness/cleanup.go 는 US-011.)
	wdb.GetDbe().Modify("DELETE FROM guild_items WHERE guild_id IN (SELECT guild_id FROM guilds WHERE master_user_id = ?)", userId)
	wdb.GetDbe().Modify("DELETE FROM guild_applicants WHERE guild_id IN (SELECT guild_id FROM guilds WHERE master_user_id = ?)", userId)
	wdb.GetDbe().Modify("DELETE FROM guild_members WHERE guild_id IN (SELECT guild_id FROM guilds WHERE master_user_id = ?)", userId)
	wdb.GetDbe().Modify("DELETE FROM guilds WHERE master_user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guild_members WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM guild_applicants WHERE user_id = ?", userId)
	// FS1-CLEANUP: friend_help 신규 user-FK 테이블 (friend_give_daily/friend_daily 는 user_id,
	// facility_help_boosts 는 시설 OWNER 의 user_id). `harness/cleanup.go` 의 deleteTestRows 와 sync
	// 유지. 정책: `.claude/rules/GO_TEST_POLICY.md` §3.
	wdb.GetDbe().Modify("DELETE FROM friend_give_daily WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM friend_daily WHERE user_id = ?", userId)
	wdb.GetDbe().Modify("DELETE FROM facility_help_boosts WHERE user_id = ?", userId)
}
