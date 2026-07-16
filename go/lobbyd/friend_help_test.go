package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/timeop"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
	"time"
)

// friend/helpFacility end-to-end suite. Two bots on the same server: A (the HELPER, a plain bot) and
// B (the OWNER, a production bot with one producing facility). A helps B's facility → A is granted a
// heart with GetItem progress, both intimacy edges +1, A's give counters +1, B's receive +1, and B's
// facility gets a boost window. All assertions read straight from the DB (authoritative), never the
// lossy client mirror.

// ---- DB probe helpers ---------------------------------------------------------------------------

func heartVaultAmount(t *testing.T, userId cms.FUserId) int64 {
	t.Helper()
	var amount int64
	err := wdb.GetDbe().QueryRow(
		`SELECT COALESCE(SUM(amount), 0) FROM vaults WHERE user_id = ? AND item_no = ?`,
		userId, cms.ItemNoHeart).Scan(&amount)
	if err != nil {
		t.Fatalf(color.Red("heartVaultAmount(user=%d) failed: %v"), userId, err)
	}
	return amount
}

func edgeIntimacy(t *testing.T, self, other cms.FUserId) int32 {
	t.Helper()
	var intimacy int32
	err := wdb.GetDbe().QueryRow(
		`SELECT intimacy FROM friends WHERE user_id = ? AND friend_user_id = ?`, self, other).Scan(&intimacy)
	if err != nil {
		t.Fatalf(color.Red("edgeIntimacy(%d->%d) failed: %v"), self, other, err)
	}
	return intimacy
}

func giveDailyCnt(t *testing.T, self, friend cms.FUserId) int32 {
	t.Helper()
	cnt, _, err := wdb.LoadFriendGiveDaily(self, friend)
	if err != nil {
		t.Fatalf(color.Red("LoadFriendGiveDaily(%d,%d) failed: %v"), self, friend, err)
	}
	return cnt
}

func dailyTotals(t *testing.T, userId cms.FUserId) (give, receive int32) {
	t.Helper()
	give, receive, _, err := wdb.LoadFriendDaily(userId)
	if err != nil {
		t.Fatalf(color.Red("LoadFriendDaily(%d) failed: %v"), userId, err)
	}
	return give, receive
}

func boostExpire(t *testing.T, userId cms.FUserId, facilityId cms.FFacilityId) time.Time {
	t.Helper()
	b, err := wdb.LoadFacilityHelpBoost(userId, facilityId)
	if err != nil {
		t.Fatalf(color.Red("LoadFacilityHelpBoost(%d,%d) failed: %v"), userId, facilityId, err)
	}
	return b.ExpireTime
}

// prepareFriendHelpPair sets up A (helper) and B (owner). B owns ONE placed, crewed, recipe-running
// (cropRecipe1, material-free) facility with a backdated clock — a producing facility worth
// boosting. A and B are made friends directly at the wdb level. Returns (A, B, B's facilityId). The
// caller defers removeKaijuFromDb on BOTH bots.
func prepareFriendHelpPair(t *testing.T) (helper, owner *kaiju.FKaiju, facilityId cms.FFacilityId) {
	t.Helper()

	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1; CMS drift")
	}

	owner, crewNo := prepareProductionBot(t)

	facilityId = buyAndPlaceProductionFacility(t, owner, cropRow, 10, 10)
	owner.ReqFacilityAssignCrew(facilityId, crewNo)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("owner assignCrew failed: %v"), owner.GetLastErr())
	}
	owner.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("owner changeProduction failed: %v"), owner.GetLastErr())
	}
	// Backdate the clock a couple of cycles so it is unambiguously mid-run (not strictly required by
	// the help gate, which only checks recipe + crew, but it makes B a realistic producing facility).
	owner.ReqCheatFacilityProducingStart(facilityId, 2*recipe.DurationSec)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("owner cheat elapsed failed: %v"), owner.GetLastErr())
	}

	helper, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("helper login failed: %v"), err)
	}

	if helper.ServerId() != owner.ServerId() {
		removeKaijuFromDb(helper)
		removeKaijuFromDb(owner)
		t.Skipf("helper server %d != owner server %d — friendship is server-scoped",
			helper.ServerId(), owner.ServerId())
	}

	// Make them friends (both symmetric edges) directly.
	if err := wdb.SaveFriendAccept(helper.UserId(), owner.UserId(), helper.ServerId()); err != nil {
		removeKaijuFromDb(helper)
		removeKaijuFromDb(owner)
		t.Fatalf(color.Red("SaveFriendAccept failed: %v"), err)
	}

	return helper, owner, facilityId
}

// TestFriendHelpFacilityCrossUser — the full happy path + a second help proving the boost top-up.
func TestFriendHelpFacilityCrossUser(t *testing.T) {
	helper, owner, facilityId := prepareFriendHelpPair(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(helper)
		defer removeKaijuFromDb(owner)
	}

	heartBefore := heartVaultAmount(t, helper.UserId())
	now := timeop.UnixSecNow()

	helper.ReqFriendHelpFacility(owner.UserId(), facilityId)
	if helper.GetLastErr() != nil {
		t.Fatalf(color.Red("helpFacility failed: %v"), helper.GetLastErr())
	}
	resp, ok := helper.LastL2cPacket().(*l2c.FFriendHelpFacility)
	if !ok {
		t.Fatalf(color.Red("last packet not FFriendHelpFacility, got %T"), helper.LastL2cPacket())
	}

	// Heart granted to the HELPER (money-type → vaults).
	if got := heartVaultAmount(t, helper.UserId()) - heartBefore; got != int64(cms.FriendHelpHeartPerHelp) {
		t.Fatalf(color.Red("helper heart delta = %d, want %d"), got, cms.FriendHelpHeartPerHelp)
	}
	// Response ItemDiff carries the heart grant.
	var heartInDiff int64
	for _, it := range resp.ItemDiff {
		if it.No == cms.ItemNoHeart {
			heartInDiff += int64(it.Amount)
		}
	}
	if heartInDiff != int64(cms.FriendHelpHeartPerHelp) {
		t.Fatalf(color.Red("response ItemDiff heart = %d, want %d"), heartInDiff, cms.FriendHelpHeartPerHelp)
	}

	// Intimacy +1 on BOTH edges.
	if got := edgeIntimacy(t, helper.UserId(), owner.UserId()); got != cms.FriendIntimacyPerHelp {
		t.Fatalf(color.Red("helper->owner intimacy = %d, want %d"), got, cms.FriendIntimacyPerHelp)
	}
	if got := edgeIntimacy(t, owner.UserId(), helper.UserId()); got != cms.FriendIntimacyPerHelp {
		t.Fatalf(color.Red("owner->helper intimacy = %d, want %d"), got, cms.FriendIntimacyPerHelp)
	}
	// Response Friend summary shows the bumped intimacy.
	if resp.Friend.Intimacy != cms.FriendIntimacyPerHelp {
		t.Fatalf(color.Red("response Friend.Intimacy = %d, want %d"), resp.Friend.Intimacy, cms.FriendIntimacyPerHelp)
	}

	// Give/receive counters.
	if got := giveDailyCnt(t, helper.UserId(), owner.UserId()); got != 1 {
		t.Fatalf(color.Red("helper give cnt = %d, want 1"), got)
	}
	if give, _ := dailyTotals(t, helper.UserId()); give != 1 {
		t.Fatalf(color.Red("helper give_total = %d, want 1"), give)
	}
	if _, receive := dailyTotals(t, owner.UserId()); receive != 1 {
		t.Fatalf(color.Red("owner receive_total = %d, want 1"), receive)
	}

	// Boost window on the OWNER's facility: fresh streak ≈ now + Unit.
	wantExpire := now.Unix() + int64(cms.FriendHelpBuffUnitSec)
	if resp.HelpBoostExpireUnixSec < cms.FI64Id(wantExpire-5) || resp.HelpBoostExpireUnixSec > cms.FI64Id(wantExpire+5) {
		t.Fatalf(color.Red("response expire = %d, want ≈ %d (now+Unit)"), resp.HelpBoostExpireUnixSec, wantExpire)
	}
	firstExpire := boostExpire(t, owner.UserId(), facilityId)
	if firstExpire.Unix() != int64(resp.HelpBoostExpireUnixSec) {
		t.Fatalf(color.Red("DB boost expire %d != response %d"), firstExpire.Unix(), resp.HelpBoostExpireUnixSec)
	}

	// Second help: active top-up — expire advances by one Unit (clamped to Max), give cnt → 2.
	helper.ReqFriendHelpFacility(owner.UserId(), facilityId)
	if helper.GetLastErr() != nil {
		t.Fatalf(color.Red("second helpFacility failed: %v"), helper.GetLastErr())
	}
	resp2 := helper.LastL2cPacket().(*l2c.FFriendHelpFacility)
	if int64(resp2.HelpBoostExpireUnixSec) <= firstExpire.Unix() {
		t.Fatalf(color.Red("top-up expire %d must exceed first %d"), resp2.HelpBoostExpireUnixSec, firstExpire.Unix())
	}
	// The top-up adds one Unit on top of the previous expiry (well under Max here).
	wantTopUp := firstExpire.Unix() + int64(cms.FriendHelpBuffUnitSec)
	if int64(resp2.HelpBoostExpireUnixSec) < wantTopUp-5 || int64(resp2.HelpBoostExpireUnixSec) > wantTopUp+5 {
		t.Fatalf(color.Red("top-up expire = %d, want ≈ %d (prevExpire+Unit)"), resp2.HelpBoostExpireUnixSec, wantTopUp)
	}
	if got := giveDailyCnt(t, helper.UserId(), owner.UserId()); got != 2 {
		t.Fatalf(color.Red("helper give cnt after 2 helps = %d, want 2"), got)
	}

	t.Log(color.Green("✓ friend/helpFacility: 하트 지급+GetItem, 양방향 친밀도+1, give/receive 카운터, 부스트 창(신규+탑업)"))
}

// TestFriendHelpBoostFull — a facility whose remaining boost already exceeds the accept threshold
// (Max−Unit=28800) rejects with CodeFriendHelpBoostFull, mutating nothing.
func TestFriendHelpBoostFull(t *testing.T) {
	helper, owner, facilityId := prepareFriendHelpPair(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(helper)
		defer removeKaijuFromDb(owner)
	}

	// Seed a near-cap boost window on the owner's facility: remaining ≈ Max (> 28800 threshold).
	now := timeop.UnixSecNow()
	start := now
	expire := now.Add(time.Duration(cms.FriendHelpBuffMaxSec) * time.Second)
	if _, err := wdb.GetDbe().Modify(
		`INSERT INTO facility_help_boosts (user_id, facility_id, server_id, boost_start_dt, expire_dt)
		 VALUES (?, ?, ?, ?, ?)`,
		owner.UserId(), facilityId, owner.ServerId(), start, expire); err != nil {
		t.Fatalf(color.Red("seed boost failed: %v"), err)
	}

	heartBefore := heartVaultAmount(t, helper.UserId())
	helper.ReqFriendHelpFacility(owner.UserId(), facilityId)
	if helper.GetLastSerr() != serr.CodeFriendHelpBoostFull {
		t.Fatalf(color.Red("want CodeFriendHelpBoostFull, got %v"), helper.GetLastSerr())
	}
	// No mutation: no heart, no give counter.
	if got := heartVaultAmount(t, helper.UserId()); got != heartBefore {
		t.Fatalf(color.Red("boost-full reject granted a heart: %d -> %d"), heartBefore, got)
	}
	if got := giveDailyCnt(t, helper.UserId(), owner.UserId()); got != 0 {
		t.Fatalf(color.Red("boost-full reject bumped give cnt to %d"), got)
	}
	t.Log(color.Green("✓ friend/helpFacility: 잔여 부스트 상한 초과 시 BoostFull 거절, 무변경"))
}

// TestFriendHelpGiveLimit — the per-friend give cap (FriendHelpGivePerFriendDaily) rejects with
// CodeFriendHelpGiveLimit once reached.
func TestFriendHelpGiveLimit(t *testing.T) {
	helper, owner, facilityId := prepareFriendHelpPair(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(helper)
		defer removeKaijuFromDb(owner)
	}

	// Seed the per-friend give counter AT the cap, stamped at the current boundary (not lapsed).
	now := timeop.UnixSecNow()
	if _, err := wdb.GetDbe().Modify(
		`INSERT INTO friend_give_daily (user_id, friend_user_id, server_id, cnt, reset_dt)
		 VALUES (?, ?, ?, ?, ?)`,
		helper.UserId(), owner.UserId(), helper.ServerId(), cms.FriendHelpGivePerFriendDaily, now); err != nil {
		t.Fatalf(color.Red("seed give cap failed: %v"), err)
	}

	helper.ReqFriendHelpFacility(owner.UserId(), facilityId)
	if helper.GetLastSerr() != serr.CodeFriendHelpGiveLimit {
		t.Fatalf(color.Red("want CodeFriendHelpGiveLimit, got %v"), helper.GetLastSerr())
	}
	t.Log(color.Green("✓ friend/helpFacility: 친구당 일일 give 상한 도달 시 GiveLimit 거절"))
}

// TestFriendHelpNotProducing — helping a facility that has a recipe but NO crew (not actually
// producing) rejects with CodeFriendHelpNotProducing.
func TestFriendHelpNotProducing(t *testing.T) {
	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1; CMS drift")
	}

	owner, _ := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(owner)
	}
	// A placed facility with a recipe set but NO crew (production_no != 0, crewless → not producing).
	facilityId := buyAndPlaceProductionFacility(t, owner, cropRow, 11, 11)
	owner.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("owner changeProduction (crewless) failed: %v"), owner.GetLastErr())
	}

	helper, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("helper login failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(helper)
	}
	if helper.ServerId() != owner.ServerId() {
		t.Skip("helper/owner on different servers")
	}
	if err := wdb.SaveFriendAccept(helper.UserId(), owner.UserId(), helper.ServerId()); err != nil {
		t.Fatalf(color.Red("SaveFriendAccept failed: %v"), err)
	}

	helper.ReqFriendHelpFacility(owner.UserId(), facilityId)
	if helper.GetLastSerr() != serr.CodeFriendHelpNotProducing {
		t.Fatalf(color.Red("crewless facility: want CodeFriendHelpNotProducing, got %v"), helper.GetLastSerr())
	}
	t.Log(color.Green("✓ friend/helpFacility: 크루 없는(생산 아님) 시설 도움 시 NotProducing 거절"))
}

// TestFriendHelpSelfAndNotFriend — the self-target and non-friend gates.
func TestFriendHelpSelfAndNotFriend(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("login failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	other, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("login (other) failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(other)
	}

	// Self-target.
	k.ReqFriendHelpFacility(k.UserId(), cms.FFacilityId(1))
	if k.GetLastSerr() != serr.CodeFriendSelf {
		t.Fatalf(color.Red("self-target: want CodeFriendSelf, got %v"), k.GetLastSerr())
	}
	// Not a friend.
	if k.ServerId() == other.ServerId() {
		k.ReqFriendHelpFacility(other.UserId(), cms.FFacilityId(1))
		if k.GetLastSerr() != serr.CodeFriendNotFound {
			t.Fatalf(color.Red("non-friend: want CodeFriendNotFound, got %v"), k.GetLastSerr())
		}
	}
	t.Log(color.Green("✓ friend/helpFacility: self→FriendSelf, 비친구→FriendNotFound"))
}

// TestFacilityStatusHelpBoostOverlay — the OWNER's facility/status overlays HelpBoostExpireUnixSec
// from the facility_help_boosts side table.
func TestFacilityStatusHelpBoostOverlay(t *testing.T) {
	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1; CMS drift")
	}

	owner, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(owner)
	}
	facilityId := buyAndPlaceProductionFacility(t, owner, cropRow, 12, 12)
	owner.ReqFacilityAssignCrew(facilityId, crewNo)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), owner.GetLastErr())
	}
	owner.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), owner.GetLastErr())
	}

	// Seed a boost window directly on the owner's facility.
	now := timeop.UnixSecNow()
	expire := now.Add(time.Duration(cms.FriendHelpBuffUnitSec) * time.Second)
	if _, err := wdb.GetDbe().Modify(
		`INSERT INTO facility_help_boosts (user_id, facility_id, server_id, boost_start_dt, expire_dt)
		 VALUES (?, ?, ?, ?, ?)`,
		owner.UserId(), facilityId, owner.ServerId(), now, expire); err != nil {
		t.Fatalf(color.Red("seed boost failed: %v"), err)
	}

	owner.ReqFacilityStatus()
	if owner.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), owner.GetLastErr())
	}
	pkt, ok := owner.LastL2cPacket().(*l2c.FFacilityStatus)
	if !ok {
		t.Fatalf(color.Red("last packet not FFacilityStatus, got %T"), owner.LastL2cPacket())
	}
	var found bool
	for _, f := range pkt.Facilities {
		if f.Id == facilityId {
			found = true
			if int64(f.HelpBoostExpireUnixSec) != expire.Unix() {
				t.Fatalf(color.Red("overlay expire = %d, want %d"), f.HelpBoostExpireUnixSec, expire.Unix())
			}
		}
	}
	if !found {
		t.Fatalf(color.Red("facility %d missing from status response"), facilityId)
	}
	t.Log(color.Green("✓ facility/status: 소유자 부스트 만료 오버레이 HelpBoostExpireUnixSec 반영"))
}
