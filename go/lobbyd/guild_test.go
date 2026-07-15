package main

// In-process guild handler tests (US-010) — real dev MySQL + httptest, driven through the
// kaiju bot (botm/kaiju/guild.go). Pattern: prepareDevToPlay + defer removeKaijuFromDb
// (GO_TEST_POLICY §1); error codes via k.GetLastSerr(); responses via
// k.LastL2cPacket().(*l2c.FGuildXxx); DB side effects verified via wdb.LoadGuild* + direct
// gDbe reads.
//
// The N1–N7 push-notification UNIT assertions live in
// lobbyd/subsys/notifier/guild_request_test.go: the notifier `request` seam is package-private,
// so it can only be swapped from inside package notifier (where the swapRequest/swapWdbWredis
// helpers live, exactly as SendNewMailNotification is unit-tested). Those tests pin that each
// SendGuild* entry point RPCs to /gameEvent with the right event type + recipient; the handlers
// below prove the handler→SendGuild* wiring compiles and the mutations commit. N7 (disband emits
// NO notification) is inherent — guild_disband.go makes no notifier call — and is exercised by
// TestGuildDisband.
//
// Large caps (member 30 / applicant 50 / storage-slot 50 at level 1) and cross-server guilds are
// simulated by seeding rows directly via gDbe rather than booting dozens of bots / a second
// server; every seeded row is keyed to the test master's guild so removeTestAccount reclaims it.

import (
	"testing"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wguild"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
)

// ------------------------------------------------------------------------------------------
// Helpers
// ------------------------------------------------------------------------------------------

// randGuildName returns a random 10-char name (rune length 10 ∈ [NicknameMinLength,
// NicknameMaxLength]). Random so a leaked row from a prior run can't collide on UNIQUE(name).
func randGuildName() string {
	return random.Alphabet(10)
}

// guildGoldBot boots a fresh bot and cheats it enough gold to pay the creation cost several
// times over (gold is Money → no storage gate on the cheat grant). Caller defers removeKaijuFromDb.
func guildGoldBot(t *testing.T) *kaiju.FKaiju {
	t.Helper()
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k.CheatItem(cms.ItemNoGold, int(cms.GuildCreateCost)*10)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}
	return k
}

// createGuild drives /guild/create and asserts success, returning the new guild id.
func createGuild(t *testing.T, k *kaiju.FKaiju, name string, policy cms.EGuildJoinPolicy) cms.FGuildId {
	t.Helper()
	k.ReqGuildCreate(name, policy)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("guild create failed: %v (serr=%v)"), k.GetLastErr(), k.GetLastSerr())
	}
	return k.LastL2cPacket().(*l2c.FGuildCreate).Guild.GuildId
}

// userGuildIdInDb reads the denormalized users.guild_id pointer straight from the row.
func userGuildIdInDb(t *testing.T, userId cms.FUserId) cms.FGuildId {
	t.Helper()
	var gid int64
	if err := wdb.GetDbe().QueryRow(
		"SELECT guild_id FROM users WHERE user_id = ?", userId).Scan(&gid); err != nil {
		t.Fatalf(color.Red("read users.guild_id failed: %v"), err)
	}
	return cms.FGuildId(gid)
}

// roleInDb returns (role, true) if userId is a member of guildId, else (0, false).
func roleInDb(t *testing.T, guildId cms.FGuildId, userId cms.FUserId) (cms.EGuildRole, bool) {
	t.Helper()
	members, err := wdb.LoadGuildMembers(guildId)
	if err != nil {
		t.Fatalf(color.Red("LoadGuildMembers failed: %v"), err)
	}
	return wguild.RoleOf(members, userId)
}

// goldOf reads the bot's live gold balance straight from the vaults table (fresh, not cached).
func goldOf(t *testing.T, userId cms.FUserId) int64 {
	t.Helper()
	var amount int64
	err := wdb.GetDbe().QueryRow(
		"SELECT COALESCE(SUM(amount),0) FROM vaults WHERE user_id = ? AND item_no = ?",
		userId, cms.ItemNoGold).Scan(&amount)
	if err != nil {
		t.Fatalf(color.Red("read gold failed: %v"), err)
	}
	return amount
}

// seedGuildMembers inserts n dummy member rows (fake user ids) with the given role, simulating a
// near-full roster without booting real bots. Rows are keyed to guildId so removeTestAccount
// (which deletes guild_members for guilds the test master owns) reclaims them.
func seedGuildMembers(t *testing.T, guildId cms.FGuildId, serverId cms.FServerId, n int,
	role cms.EGuildRole) {
	t.Helper()
	for i := 0; i < n; i++ {
		fakeUserId := 1_900_000_000 + int(guildId%1000)*10_000 + i
		if _, err := wdb.GetDbe().Modify(
			"INSERT INTO guild_members (guild_id, user_id, server_id, role) VALUES (?, ?, ?, ?)",
			guildId, fakeUserId, serverId, role); err != nil {
			t.Fatalf(color.Red("seed dummy member failed: %v"), err)
		}
	}
}

// seedGuildApplicants inserts n dummy applicant rows (fake user ids) to fill the applicant cap.
func seedGuildApplicants(t *testing.T, guildId cms.FGuildId, serverId cms.FServerId, n int) {
	t.Helper()
	for i := 0; i < n; i++ {
		fakeUserId := 1_800_000_000 + int(guildId%1000)*10_000 + i
		if _, err := wdb.GetDbe().Modify(
			"INSERT INTO guild_applicants (guild_id, user_id, server_id) VALUES (?, ?, ?)",
			guildId, fakeUserId, serverId); err != nil {
			t.Fatalf(color.Red("seed dummy applicant failed: %v"), err)
		}
	}
}

// seedGuildItemSlots inserts n dummy vault slots (fake item_nos) to fill the storage-slot cap.
func seedGuildItemSlots(t *testing.T, guildId cms.FGuildId, serverId cms.FServerId, n int) {
	t.Helper()
	for i := 0; i < n; i++ {
		fakeItemNo := 900_000 + i
		if _, err := wdb.GetDbe().Modify(
			"INSERT INTO guild_items (guild_id, item_no, server_id, amount) VALUES (?, ?, ?, ?)",
			guildId, fakeItemNo, serverId, 1); err != nil {
			t.Fatalf(color.Red("seed dummy vault slot failed: %v"), err)
		}
	}
}

// seedSyntheticGuild inserts a guild row on a DIFFERENT (synthetic) server with a fake master, to
// exercise the cross-server visibility rules + global name uniqueness without a second real
// server. Returns a cleanup func the caller must defer (it is NOT tied to any test bot).
func seedSyntheticGuild(t *testing.T, serverId cms.FServerId, masterUserId int, name string) (cms.FGuildId, func()) {
	t.Helper()
	guildId := wguild.GenId()
	if _, err := wdb.GetDbe().Modify(
		`INSERT INTO guilds (guild_id, server_id, master_user_id, name, join_policy, exp, emblem_no)
		 VALUES (?, ?, ?, ?, ?, 0, 1)`,
		guildId, serverId, masterUserId, name, cms.GuildJoinPolicyAuto); err != nil {
		t.Fatalf(color.Red("seed synthetic guild failed: %v"), err)
	}
	return guildId, func() {
		wdb.GetDbe().Modify("DELETE FROM guild_items WHERE guild_id = ?", guildId)
		wdb.GetDbe().Modify("DELETE FROM guild_members WHERE guild_id = ?", guildId)
		wdb.GetDbe().Modify("DELETE FROM guild_applicants WHERE guild_id = ?", guildId)
		wdb.GetDbe().Modify("DELETE FROM guilds WHERE guild_id = ?", guildId)
	}
}

func guildItemAmount(items []co.FGuildItem, itemNo cms.FItemNo) int64 {
	for _, it := range items {
		if it.ItemNo == itemNo {
			return it.Amount
		}
	}
	return 0
}

// findUniqueItemNo returns a unique-type (instanced) item number from CMS, or skips.
func findUniqueItemNo(t *testing.T) cms.FItemNo {
	t.Helper()
	for _, row := range cms.ItemArr {
		if cms.IsUniqueType(row.ItemType) {
			return row.No
		}
	}
	t.Skip("no unique-type item in CMS")
	return 0
}

// ------------------------------------------------------------------------------------------
// Create (AC-5..AC-8, AC-24)
// ------------------------------------------------------------------------------------------

func TestGuildCreate(t *testing.T) {
	k := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	goldBefore := goldOf(t, k.UserId())
	name := randGuildName()
	guildId := createGuild(t, k, name, cms.GuildJoinPolicyAuto)

	// Response snapshot. NOTE: the bot-side k.ServerId() is unpopulated in-process (the session's
	// server rides the login response, which the in-process bot store does not cache), so server-id
	// is asserted for self-consistency (response == DB) + non-zero, not against k.ServerId().
	resp := k.LastL2cPacket().(*l2c.FGuildCreate)
	if resp.Guild.Name != name || resp.Guild.MasterUserId != k.UserId() || resp.Guild.ServerId == 0 {
		t.Fatalf(color.Red("create response guild mismatch: %+v"), resp.Guild)
	}
	if len(resp.Members) != 1 || resp.Members[0].UserId != k.UserId() ||
		resp.Members[0].Role != cms.GuildRoleMaster {
		t.Fatalf(color.Red("create response members mismatch: %+v"), resp.Members)
	}
	// Cost item diff: the gold spend of exactly GuildCreateCost.
	if got := itemDeltaOf(resp.ItemDiff, cms.ItemNoGold); got != -int64(cms.GuildCreateCost) {
		t.Fatalf(color.Red("cost item diff: want %d, got %d"), -cms.GuildCreateCost, got)
	}

	// DB: guild row, master member row, users.guild_id pointer, and the deducted balance.
	guild, err := wdb.LoadGuild(guildId)
	if err != nil || guild == nil {
		t.Fatalf(color.Red("LoadGuild(%d) failed: %v"), guildId, err)
	}
	if guild.Name != name || guild.MasterUserId != k.UserId() || guild.ServerId != resp.Guild.ServerId {
		t.Fatalf(color.Red("DB guild mismatch: %+v (resp server %d)"), guild, resp.Guild.ServerId)
	}
	if role, ok := roleInDb(t, guildId, k.UserId()); !ok || role != cms.GuildRoleMaster {
		t.Fatalf(color.Red("creator not master in DB: role=%v ok=%v"), role, ok)
	}
	if got := userGuildIdInDb(t, k.UserId()); got != guildId {
		t.Fatalf(color.Red("users.guild_id = %d, want %d"), got, guildId)
	}
	if got := goldOf(t, k.UserId()); got != goldBefore-int64(cms.GuildCreateCost) {
		t.Fatalf(color.Red("gold after create: want %d, got %d"), goldBefore-int64(cms.GuildCreateCost), got)
	}
}

func TestGuildCreateDuplicateName(t *testing.T) {
	k1 := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k1)
	}
	k2 := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	name := randGuildName()
	createGuild(t, k1, name, cms.GuildJoinPolicyAuto)

	// Same-server duplicate → global UNIQUE(name) at the INSERT → CodeGuildNameAlreadyExists.
	k2.ReqGuildCreate(name, cms.GuildJoinPolicyAuto)
	if k2.GetLastSerr() != serr.CodeGuildNameAlreadyExists {
		t.Fatalf(color.Red("dup name: want CodeGuildNameAlreadyExists, got %v"), k2.GetLastSerr())
	}
	// The failed create must not have joined k2 to any guild (users.guild_id stays 0).
	if got := userGuildIdInDb(t, k2.UserId()); got != 0 {
		t.Fatalf(color.Red("k2.guild_id after failed create = %d, want 0"), got)
	}
}

// Cross-server global name uniqueness: a guild with name X on ANOTHER server_id still blocks a
// same-name create here (name is globally unique — the uwo trap is avoided for names).
func TestGuildCreateDuplicateNameCrossServer(t *testing.T) {
	k := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	name := randGuildName()
	const otherServer cms.FServerId = 940871
	_, cleanup := seedSyntheticGuild(t, otherServer, 1_700_000_001, name)
	defer cleanup()

	k.ReqGuildCreate(name, cms.GuildJoinPolicyAuto)
	if k.GetLastSerr() != serr.CodeGuildNameAlreadyExists {
		t.Fatalf(color.Red("cross-server dup name: want CodeGuildNameAlreadyExists, got %v"), k.GetLastSerr())
	}
}

func TestGuildCreateAlreadyInGuild(t *testing.T) {
	k := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	createGuild(t, k, randGuildName(), cms.GuildJoinPolicyAuto)

	k.ReqGuildCreate(randGuildName(), cms.GuildJoinPolicyAuto)
	if k.GetLastSerr() != serr.CodeGuildAlreadyJoinedAnotherGuild {
		t.Fatalf(color.Red("second create: want CodeGuildAlreadyJoinedAnotherGuild, got %v"), k.GetLastSerr())
	}
}

func TestGuildCreateInvalidName(t *testing.T) {
	k := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqGuildCreate("a", cms.GuildJoinPolicyAuto) // 1 rune < NicknameMinLength(2)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("too-short name: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// Transactional failure (AC-24): a create that cannot pay the cost must leave ZERO guild/member
// rows AND the balance unchanged. The server caches the inventory in a process-wide store keyed by
// user, so a direct DB drain is invisible in-session — gold can only drop via a real spend. The
// creation cost itself is the sink: create+disband floor(gold/cost) times drains the balance below
// the cost through the live store, so the next create exercises the genuine CodeInsufficientItem
// path (mirroring how the server actually reaches insufficiency), then we assert full rollback.
func TestGuildCreateInsufficientCostAtomic(t *testing.T) {
	if cms.GuildCreateCost <= 0 {
		t.Skip("free guild creation — no insufficiency path to exercise")
	}
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Drain the balance below the cost by spending it through create (each create commits a
	// -GuildCreateCost gold spend; disband frees the user to create again).
	startGold := goldOf(t, k.UserId())
	drainRounds := int(startGold / int64(cms.GuildCreateCost))
	for i := 0; i < drainRounds; i++ {
		createGuild(t, k, randGuildName(), cms.GuildJoinPolicyAuto)
		k.ReqGuildDisband()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("drain disband %d failed: %v (serr=%v)"), i, k.GetLastErr(), k.GetLastSerr())
		}
	}

	remaining := goldOf(t, k.UserId())
	if remaining >= int64(cms.GuildCreateCost) {
		t.Fatalf(color.Red("drain left %d gold ≥ cost %d — cannot force cost-fail"), remaining, cms.GuildCreateCost)
	}

	// The next create cannot afford the cost → CodeInsufficientItem, and NOTHING is written.
	k.ReqGuildCreate(randGuildName(), cms.GuildJoinPolicyAuto)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("insufficient cost: want CodeInsufficientItem, got %v"), k.GetLastSerr())
	}
	if g, _ := wdb.LoadGuildByUser(k.UserId()); g != nil {
		t.Fatalf(color.Red("cost-fail left a guild: %+v"), g)
	}
	if got := userGuildIdInDb(t, k.UserId()); got != 0 {
		t.Fatalf(color.Red("cost-fail left users.guild_id = %d, want 0"), got)
	}
	if got := goldOf(t, k.UserId()); got != remaining {
		t.Fatalf(color.Red("cost-fail changed balance: want %d, got %d"), remaining, got)
	}
}

// ------------------------------------------------------------------------------------------
// Join — auto / approval + caps (AC-9, AC-10, AC-13)
// ------------------------------------------------------------------------------------------

func TestGuildJoinAuto(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	joiner, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(joiner)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)

	joiner.ReqGuildJoin(guildId)
	if joiner.GetLastErr() != nil {
		t.Fatalf(color.Red("auto join failed: %v (serr=%v)"), joiner.GetLastErr(), joiner.GetLastSerr())
	}
	if role, ok := roleInDb(t, guildId, joiner.UserId()); !ok || role != cms.GuildRoleMember {
		t.Fatalf(color.Red("joiner not a member in DB: role=%v ok=%v"), role, ok)
	}
	if got := userGuildIdInDb(t, joiner.UserId()); got != guildId {
		t.Fatalf(color.Red("joiner users.guild_id = %d, want %d"), got, guildId)
	}
}

func TestGuildJoinApprovalCreatesApplicantNotMember(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	applicant, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(applicant)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyApproval)

	applicant.ReqGuildJoin(guildId)
	if applicant.GetLastErr() != nil {
		t.Fatalf(color.Red("apply failed: %v (serr=%v)"), applicant.GetLastErr(), applicant.GetLastSerr())
	}
	// Applicant row exists, but the applicant is NOT a member and has no pointer yet.
	apps, err := wdb.LoadGuildApplicants(guildId)
	if err != nil {
		t.Fatalf(color.Red("LoadGuildApplicants failed: %v"), err)
	}
	if !containsUserId(apps, applicant.UserId()) {
		t.Fatal(color.Red("applicant row missing after apply"))
	}
	if _, ok := roleInDb(t, guildId, applicant.UserId()); ok {
		t.Fatal(color.Red("applicant became a member before approval"))
	}
	if got := userGuildIdInDb(t, applicant.UserId()); got != 0 {
		t.Fatalf(color.Red("applicant users.guild_id = %d, want 0 (not a member yet)"), got)
	}
}

func TestGuildJoinMemberCapExceeded(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	joiner, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(joiner)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	// Fill the roster to the level-1 member cap (the master is already 1 member).
	memberCap := int(wguild.MaxMembers(wguild.CalcLevel(0)))
	seedGuildMembers(t, guildId, master.ServerId(), memberCap-1, cms.GuildRoleMember)

	joiner.ReqGuildJoin(guildId)
	if joiner.GetLastSerr() != serr.CodeGuildMemberLimitExceeded {
		t.Fatalf(color.Red("full guild join: want CodeGuildMemberLimitExceeded, got %v"), joiner.GetLastSerr())
	}
}

func TestGuildJoinApplicantCapExceeded(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	applicant, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(applicant)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyApproval)
	seedGuildApplicants(t, guildId, master.ServerId(), int(cms.GuildMaxApplicants))

	applicant.ReqGuildJoin(guildId)
	if applicant.GetLastSerr() != serr.CodeGuildApplicantLimitExceeded {
		t.Fatalf(color.Red("full applicant list: want CodeGuildApplicantLimitExceeded, got %v"), applicant.GetLastSerr())
	}
}

// Cross-server join (AC-13): a guild on another server is invisible → CodeGuildNotFound (no
// cross-server existence leak).
func TestGuildJoinCrossServerNotFound(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const otherServer cms.FServerId = 940872
	guildId, cleanup := seedSyntheticGuild(t, otherServer, 1_700_000_002, randGuildName())
	defer cleanup()

	k.ReqGuildJoin(guildId)
	if k.GetLastSerr() != serr.CodeGuildNotFound {
		t.Fatalf(color.Red("cross-server join: want CodeGuildNotFound, got %v"), k.GetLastSerr())
	}
}

// ------------------------------------------------------------------------------------------
// Approve / Reject (AC-11, AC-12)
// ------------------------------------------------------------------------------------------

func TestGuildApprove(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	applicant, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(applicant)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyApproval)
	applicant.ReqGuildJoin(guildId)
	if applicant.GetLastErr() != nil {
		t.Fatalf(color.Red("apply failed: %v"), applicant.GetLastErr())
	}

	// Non-manager cannot approve (the applicant themselves is not a manager).
	applicant.ReqGuildApprove(guildId, applicant.UserId())
	if applicant.GetLastSerr() != serr.CodeGuildNotManager {
		t.Fatalf(color.Red("applicant approve: want CodeGuildNotManager, got %v"), applicant.GetLastSerr())
	}
	// Approving a non-applicant is rejected.
	master.ReqGuildApprove(guildId, master.UserId())
	if master.GetLastSerr() != serr.CodeGuildNotApplicant {
		t.Fatalf(color.Red("approve non-applicant: want CodeGuildNotApplicant, got %v"), master.GetLastSerr())
	}

	// Happy approve: applicant → member, applicant row cleared.
	master.ReqGuildApprove(guildId, applicant.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("approve failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if role, ok := roleInDb(t, guildId, applicant.UserId()); !ok || role != cms.GuildRoleMember {
		t.Fatalf(color.Red("approved user not a member: role=%v ok=%v"), role, ok)
	}
	if got := userGuildIdInDb(t, applicant.UserId()); got != guildId {
		t.Fatalf(color.Red("approved user pointer = %d, want %d"), got, guildId)
	}
	apps, _ := wdb.LoadGuildApplicants(guildId)
	if containsUserId(apps, applicant.UserId()) {
		t.Fatal(color.Red("applicant row not cleared after approve"))
	}
}

func TestGuildReject(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	applicant, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(applicant)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyApproval)
	applicant.ReqGuildJoin(guildId)
	if applicant.GetLastErr() != nil {
		t.Fatalf(color.Red("apply failed: %v"), applicant.GetLastErr())
	}

	master.ReqGuildReject(guildId, applicant.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("reject failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	apps, _ := wdb.LoadGuildApplicants(guildId)
	if containsUserId(apps, applicant.UserId()) {
		t.Fatal(color.Red("applicant row not removed after reject"))
	}
	if _, ok := roleInDb(t, guildId, applicant.UserId()); ok {
		t.Fatal(color.Red("rejected applicant became a member"))
	}
}

// ------------------------------------------------------------------------------------------
// Leave / Kick / Transfer (AC-14..AC-17)
// ------------------------------------------------------------------------------------------

func TestGuildLeave(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)

	// A user in no guild cannot leave.
	member.ReqGuildLeave()
	if member.GetLastSerr() != serr.CodeGuildNotMember {
		t.Fatalf(color.Red("non-member leave: want CodeGuildNotMember, got %v"), member.GetLastSerr())
	}
	// The master cannot leave (must transfer / disband).
	master.ReqGuildLeave()
	if master.GetLastSerr() != serr.CodeGuildMasterCannotLeave {
		t.Fatalf(color.Red("master leave: want CodeGuildMasterCannotLeave, got %v"), master.GetLastSerr())
	}

	// A plain member leaves cleanly: member row gone, pointer cleared.
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}
	member.ReqGuildLeave()
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("leave failed: %v (serr=%v)"), member.GetLastErr(), member.GetLastSerr())
	}
	if _, ok := roleInDb(t, guildId, member.UserId()); ok {
		t.Fatal(color.Red("member row survived leave"))
	}
	if got := userGuildIdInDb(t, member.UserId()); got != 0 {
		t.Fatalf(color.Red("pointer not cleared after leave: %d"), got)
	}
}

func TestGuildKick(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}
	outsider, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(outsider)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}

	// A non-manager cannot kick.
	member.ReqGuildKick(master.UserId())
	if member.GetLastSerr() != serr.CodeGuildNotManager {
		t.Fatalf(color.Red("member kick: want CodeGuildNotManager, got %v"), member.GetLastSerr())
	}
	// The master cannot be kicked.
	master.ReqGuildKick(master.UserId())
	if master.GetLastSerr() != serr.CodeGuildCannotTargetMaster {
		t.Fatalf(color.Red("kick master: want CodeGuildCannotTargetMaster, got %v"), master.GetLastSerr())
	}
	// A non-member target is rejected.
	master.ReqGuildKick(outsider.UserId())
	if master.GetLastSerr() != serr.CodeGuildNotMember {
		t.Fatalf(color.Red("kick non-member: want CodeGuildNotMember, got %v"), master.GetLastSerr())
	}

	// Happy kick.
	master.ReqGuildKick(member.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("kick failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if _, ok := roleInDb(t, guildId, member.UserId()); ok {
		t.Fatal(color.Red("kicked member row survived"))
	}
	if got := userGuildIdInDb(t, member.UserId()); got != 0 {
		t.Fatalf(color.Red("kicked member pointer not cleared: %d"), got)
	}
}

func TestGuildTransferMaster(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}
	outsider, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(outsider)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}

	// A non-master cannot transfer.
	member.ReqGuildTransferMaster(master.UserId())
	if member.GetLastSerr() != serr.CodeGuildNotMaster {
		t.Fatalf(color.Red("member transfer: want CodeGuildNotMaster, got %v"), member.GetLastSerr())
	}
	// Target must be a member.
	master.ReqGuildTransferMaster(outsider.UserId())
	if master.GetLastSerr() != serr.CodeGuildNotMember {
		t.Fatalf(color.Red("transfer to non-member: want CodeGuildNotMember, got %v"), master.GetLastSerr())
	}

	// Happy transfer: roles swap, guilds.master_user_id moves.
	master.ReqGuildTransferMaster(member.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("transfer failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if role, _ := roleInDb(t, guildId, member.UserId()); role != cms.GuildRoleMaster {
		t.Fatalf(color.Red("new master role = %v, want Master"), role)
	}
	if role, _ := roleInDb(t, guildId, master.UserId()); role != cms.GuildRoleMember {
		t.Fatalf(color.Red("old master role = %v, want Member"), role)
	}
	g, _ := wdb.LoadGuild(guildId)
	if g == nil || g.MasterUserId != member.UserId() {
		t.Fatalf(color.Red("guilds.master_user_id not moved: %+v"), g)
	}
}

// ------------------------------------------------------------------------------------------
// Vice appoint / remove + cap (AC-18)
// ------------------------------------------------------------------------------------------

func TestGuildVice(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}

	// A non-master cannot appoint.
	member.ReqGuildAppointVice(master.UserId())
	if member.GetLastSerr() != serr.CodeGuildNotMaster {
		t.Fatalf(color.Red("member appoint: want CodeGuildNotMaster, got %v"), member.GetLastSerr())
	}

	// Appoint → Vice, then remove → Member.
	master.ReqGuildAppointVice(member.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("appoint vice failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if role, _ := roleInDb(t, guildId, member.UserId()); role != cms.GuildRoleVice {
		t.Fatalf(color.Red("appointed role = %v, want Vice"), role)
	}
	master.ReqGuildRemoveVice(member.UserId())
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("remove vice failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if role, _ := roleInDb(t, guildId, member.UserId()); role != cms.GuildRoleMember {
		t.Fatalf(color.Red("removed role = %v, want Member"), role)
	}
}

func TestGuildViceCapExceeded(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}
	// Fill the vice cap with dummy vice-role members, then a real appoint must overflow.
	viceCap := int(wguild.MaxVices(wguild.CalcLevel(0)))
	seedGuildMembers(t, guildId, master.ServerId(), viceCap, cms.GuildRoleVice)

	master.ReqGuildAppointVice(member.UserId())
	if master.GetLastSerr() != serr.CodeGuildViceUserLimitExceeded {
		t.Fatalf(color.Red("over-cap appoint: want CodeGuildViceUserLimitExceeded, got %v"), master.GetLastSerr())
	}
}

// ------------------------------------------------------------------------------------------
// Disband (AC-19) — N7 = no notification (disband makes no notifier call)
// ------------------------------------------------------------------------------------------

func TestGuildDisband(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)

	// A guild with other members cannot be disbanded (solo-only).
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}
	master.ReqGuildDisband()
	if master.GetLastSerr() != serr.CodeGuildHasMembers {
		t.Fatalf(color.Red("disband with members: want CodeGuildHasMembers, got %v"), master.GetLastSerr())
	}

	// Solo disband succeeds: guild + master pointer gone.
	member.ReqGuildLeave()
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("member leave failed: %v"), member.GetLastErr())
	}
	master.ReqGuildDisband()
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("solo disband failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	if g, _ := wdb.LoadGuild(guildId); g != nil {
		t.Fatalf(color.Red("guild survived disband: %+v"), g)
	}
	if got := userGuildIdInDb(t, master.UserId()); got != 0 {
		t.Fatalf(color.Red("master pointer not cleared after disband: %d"), got)
	}
}

// ------------------------------------------------------------------------------------------
// Read APIs — status / members / search + cross-server scope (AC-21..AC-23)
// ------------------------------------------------------------------------------------------

func TestGuildStatusAndMembers(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)

	master.ReqGuildStatus()
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("status failed: %v"), master.GetLastErr())
	}
	st := master.LastL2cPacket().(*l2c.FGuildStatus)
	if st.Guild.GuildId != guildId || len(st.Members) != 1 {
		t.Fatalf(color.Red("status mismatch: guild=%d members=%d"), st.Guild.GuildId, len(st.Members))
	}

	master.ReqGuildMembers(guildId)
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("members failed: %v"), master.GetLastErr())
	}
	mem := master.LastL2cPacket().(*l2c.FGuildMembers)
	if len(mem.Members) != 1 || mem.Members[0].Role != cms.GuildRoleMaster {
		t.Fatalf(color.Red("members list mismatch: %+v"), mem.Members)
	}

	// A guild on another server is not found via /guild/members (no cross-server leak).
	otherId, cleanup := seedSyntheticGuild(t, 940873, 1_700_000_003, randGuildName())
	defer cleanup()
	master.ReqGuildMembers(otherId)
	if master.GetLastSerr() != serr.CodeGuildNotFound {
		t.Fatalf(color.Red("cross-server members: want CodeGuildNotFound, got %v"), master.GetLastSerr())
	}
}

func TestGuildSearchServerScoped(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}

	name := randGuildName()
	createGuild(t, master, name, cms.GuildJoinPolicyAuto)

	// Same-server substring search finds it.
	master.ReqGuildSearch(name[:4])
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("search failed: %v"), master.GetLastErr())
	}
	res := master.LastL2cPacket().(*l2c.FGuildSearch)
	if !searchHasName(res.Guilds, name) {
		t.Fatal(color.Red("own-server guild missing from search results"))
	}

	// A guild with a distinct name on another server must NOT appear in this server's search.
	otherName := randGuildName()
	_, cleanup := seedSyntheticGuild(t, 940874, 1_700_000_004, otherName)
	defer cleanup()
	master.ReqGuildSearch(otherName)
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("search2 failed: %v"), master.GetLastErr())
	}
	res2 := master.LastL2cPacket().(*l2c.FGuildSearch)
	if searchHasName(res2.Guilds, otherName) {
		t.Fatal(color.Red("cross-server guild leaked into search results"))
	}
}

// ------------------------------------------------------------------------------------------
// Emblem (AC-39, AC-40) — ungated
// ------------------------------------------------------------------------------------------

func TestGuildSetEmblem(t *testing.T) {
	master := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(master)
	}
	member, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(member)
	}

	guildId := createGuild(t, master, randGuildName(), cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if member.GetLastErr() != nil {
		t.Fatalf(color.Red("join failed: %v"), member.GetLastErr())
	}

	// Pick any existing emblem (ungated — no level check).
	emblemNo := anyEmblemNo(t)
	master.ReqGuildSetEmblem(emblemNo)
	if master.GetLastErr() != nil {
		t.Fatalf(color.Red("set emblem failed: %v (serr=%v)"), master.GetLastErr(), master.GetLastSerr())
	}
	g, _ := wdb.LoadGuild(guildId)
	if g == nil || g.EmblemNo != emblemNo {
		t.Fatalf(color.Red("emblem not persisted: %+v"), g)
	}

	// A non-existent emblem → CodeGuildEmblemNotFound.
	master.ReqGuildSetEmblem(999999)
	if master.GetLastSerr() != serr.CodeGuildEmblemNotFound {
		t.Fatalf(color.Red("bad emblem: want CodeGuildEmblemNotFound, got %v"), master.GetLastSerr())
	}
	// A plain member (non-manager) cannot set the emblem.
	member.ReqGuildSetEmblem(emblemNo)
	if member.GetLastSerr() != serr.CodeGuildNotManager {
		t.Fatalf(color.Red("member set emblem: want CodeGuildNotManager, got %v"), member.GetLastSerr())
	}
}

// ------------------------------------------------------------------------------------------
// Storage (AC-41..AC-44, AC-53)
// ------------------------------------------------------------------------------------------

// guildStorageBot boots a docked bot with a placed storage, cheats it gold + `amount` of a goods
// item, and creates a guild it masters. Returns (bot, fleetIdx, goodsNo, guildId).
func guildStorageBot(t *testing.T, goodsAmount int) (*kaiju.FKaiju, cms.FDefaultFleetNo, cms.FItemNo, cms.FGuildId) {
	t.Helper()
	k, idx := dockedBotWithStorage(t)
	k.CheatItem(cms.ItemNoGold, int(cms.GuildCreateCost)*10)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}
	goodsNo := findGoodsItemNos(t, 1)[0]
	k.CheatItem(goodsNo, goodsAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	guildId := createGuild(t, k, randGuildName(), cms.GuildJoinPolicyAuto)
	return k, idx, goodsNo, guildId
}

func TestGuildStorageDepositWithdraw(t *testing.T) {
	k, _, goodsNo, guildId := guildStorageBot(t, 20)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Deposit 10 → vault holds 10, inventory debited by 10.
	k.ReqGuildStorageDeposit(goodsNo, 10)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("deposit failed: %v (serr=%v)"), k.GetLastErr(), k.GetLastSerr())
	}
	dep := k.LastL2cPacket().(*l2c.FGuildStorageDeposit)
	if got := itemDeltaOf(dep.ItemDiff, goodsNo); got != -10 {
		t.Fatalf(color.Red("deposit item diff: want -10, got %d"), got)
	}
	items, _ := wdb.LoadGuildItems(guildId)
	if got := guildItemAmount(items, goodsNo); got != 10 {
		t.Fatalf(color.Red("vault after deposit: want 10, got %d"), got)
	}
	k.ItemStatus()
	if got := k.CountItem(goodsNo); got != 10 {
		t.Fatalf(color.Red("inventory after deposit: want 10, got %d"), got)
	}

	// Withdraw 4 → vault holds 6, inventory back to 14.
	k.ReqGuildStorageWithdraw(goodsNo, 4)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("withdraw failed: %v (serr=%v)"), k.GetLastErr(), k.GetLastSerr())
	}
	wd := k.LastL2cPacket().(*l2c.FGuildStorageWithdraw)
	if got := itemDeltaOf(wd.ItemDiff, goodsNo); got != 4 {
		t.Fatalf(color.Red("withdraw item diff: want 4, got %d"), got)
	}
	items2, _ := wdb.LoadGuildItems(guildId)
	if got := guildItemAmount(items2, goodsNo); got != 6 {
		t.Fatalf(color.Red("vault after withdraw: want 6, got %d"), got)
	}
	k.ItemStatus()
	if got := k.CountItem(goodsNo); got != 14 {
		t.Fatalf(color.Red("inventory after withdraw: want 14, got %d"), got)
	}

	// Over-withdraw (more than held) → CodeGuildStorageInsufficient, vault unchanged.
	k.ReqGuildStorageWithdraw(goodsNo, 1000)
	if k.GetLastSerr() != serr.CodeGuildStorageInsufficient {
		t.Fatalf(color.Red("over-withdraw: want CodeGuildStorageInsufficient, got %v"), k.GetLastSerr())
	}
	items3, _ := wdb.LoadGuildItems(guildId)
	if got := guildItemAmount(items3, goodsNo); got != 6 {
		t.Fatalf(color.Red("vault mutated by failed withdraw: %d"), got)
	}
}

// AC-44: deposit AND withdraw require the first fleet docked at the homestead. Undocking (starting
// a voyage) must reject both with CodePortTooFar.
func TestGuildStorageFleetGate(t *testing.T) {
	k, idx, goodsNo, guildId := guildStorageBot(t, 20)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Seed one vault slot so the withdraw's stock check would otherwise pass (isolating the gate).
	k.ReqGuildStorageDeposit(goodsNo, 5)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("seed deposit failed: %v"), k.GetLastErr())
	}
	_ = guildId

	// Undock: start a voyage to a reachable dock without arriving → fleet is moving.
	_, _, dx, dy := findReachableTradablePort(t)
	if dx == 0 && dy == 0 {
		t.Skip("no navigable dock tile to start a voyage")
	}
	k.ReqFleetStatus()
	k.ReqFleetTarget(idx, dx, dy)
	if k.GetLastErr() != nil {
		t.Skipf("cannot target dock (%d,%d): %v", dx, dy, k.GetLastErr())
	}

	k.ReqGuildStorageDeposit(goodsNo, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("undocked deposit: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
	k.ReqGuildStorageWithdraw(goodsNo, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("undocked withdraw: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
}

// AC-53: a unique/instanced item can never occupy a (guild_id, item_no) slot, so a deposit of one
// is rejected up front with CodeGuildStorageItemNotStackable and mutates nothing.
func TestGuildStorageStackableGuard(t *testing.T) {
	k, _, _, guildId := guildStorageBot(t, 20)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	uniqueNo := findUniqueItemNo(t)

	k.ReqGuildStorageDeposit(uniqueNo, 1)
	if k.GetLastSerr() != serr.CodeGuildStorageItemNotStackable {
		t.Fatalf(color.Red("unique deposit: want CodeGuildStorageItemNotStackable, got %v"), k.GetLastSerr())
	}
	items, _ := wdb.LoadGuildItems(guildId)
	if len(items) != 0 {
		t.Fatalf(color.Red("rejected unique deposit mutated the vault: %+v"), items)
	}
}

// AC-42: a deposit that would open a NEW distinct slot on a full vault → CodeGuildStorageFull. The
// vault is filled to the level-1 slot cap with dummy slots.
func TestGuildStorageFull(t *testing.T) {
	k, _, goodsNo, guildId := guildStorageBot(t, 20)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	slotCap := int(wguild.MaxStorageSlots(wguild.CalcLevel(0)))
	seedGuildItemSlots(t, guildId, k.ServerId(), slotCap)

	// goodsNo is not among the dummy slots, so depositing it needs a new slot → full.
	k.ReqGuildStorageDeposit(goodsNo, 1)
	if k.GetLastSerr() != serr.CodeGuildStorageFull {
		t.Fatalf(color.Red("full-vault deposit: want CodeGuildStorageFull, got %v"), k.GetLastSerr())
	}
}

// storage-get is member-gated but NOT fleet-gated: a member can always inspect the vault.
func TestGuildStorageGetMemberGate(t *testing.T) {
	k := guildGoldBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	outsider, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(outsider)
	}

	createGuild(t, k, randGuildName(), cms.GuildJoinPolicyAuto)

	k.ReqGuildStorageGet()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("member storage-get failed: %v (serr=%v)"), k.GetLastErr(), k.GetLastSerr())
	}
	outsider.ReqGuildStorageGet()
	if outsider.GetLastSerr() != serr.CodeGuildNotMember {
		t.Fatalf(color.Red("non-member storage-get: want CodeGuildNotMember, got %v"), outsider.GetLastSerr())
	}
}

// ------------------------------------------------------------------------------------------
// Small shared assertion helpers
// ------------------------------------------------------------------------------------------

func containsUserId(list []co.FGuildMember, userId cms.FUserId) bool {
	for i := range list {
		if list[i].UserId == userId {
			return true
		}
	}
	return false
}

func searchHasName(guilds []co.FGuild, name string) bool {
	for i := range guilds {
		if guilds[i].Name == name {
			return true
		}
	}
	return false
}

func anyEmblemNo(t *testing.T) int32 {
	t.Helper()
	for no := range cms.GuildEmblem {
		return int32(no)
	}
	t.Skip("no GuildEmblem rows in CMS")
	return 0
}
