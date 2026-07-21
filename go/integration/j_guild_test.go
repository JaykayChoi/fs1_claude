//go:build integration

package integration

import (
	"database/sql"
	"encoding/json"
	"fmt"
	"strings"
	"testing"
	"time"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/random"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/proto/co"
	"fs1/proto/l2c"

	_ "github.com/go-sql-driver/mysql"
)

// Guild multi-process E2E — real lobbyd + real pushd, driven through the kaiju bot
// (botm/kaiju/guild.go). This is the end-to-end tier for the guild feature (US-011): it proves
// each guild mutation delivers its push notification (N1–N6) all the way to the recipient bot's
// pushd /fetch, and that membership/role state survives a relogin.
//
// Push-delivery contract (mirrors i1_pushd_per_user_rpc / i5_personal_msg_delivery): every bot
// that must RECEIVE an event is booted via harness.PrepareDevToPlayWithChat (registers with pushd
// and stamps users.last_pushd_id) and then ReqPushdStatus BEFORE the triggering action — pushd
// drops a WriteMessage to a not-yet-open session, so opening the session first is what lets the
// event buffer. The recipient then polls pushd /fetch (ReqFetchPushd + LastPushdEvents) and
// asserts a Category=Game / Type=GameEventTypeGuild* event arrives (delivery is asynchronous —
// the notifier RPC lands just after the mutation's 200, hence assertEventually).
//
// Guild is an on-demand domain, NOT part of the login status sweep (see the header on
// botm/kaiju/guild.go and kaiju.ReqStatus) — so relogin persistence is checked by an explicit
// ReqGuildStatus on the reconnected clone, not by the sweep.
//
// The Push Matrix mapping (plan §5-D / Push Matrix): N1 GuildApplication (→ managers), N2
// GuildApproved (→ applicant), N3 GuildRejected (→ applicant), N4 GuildKicked (→ target), N5
// GuildMasterChanged (→ new master only), N6 GuildRoleChanged (→ target, on BOTH appoint AND
// remove), N7 disband = no notification.

// guildDevDSN — same dev MySQL the harness/prereq + db_helper use. Direct probes verify "what the
// DB actually holds" from outside the server, exactly like queryLastLobbydId.
const guildDevDSN = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"

// ------------------------------------------------------------------------------------------
// Bot / guild setup helpers
// ------------------------------------------------------------------------------------------

// guildChatBot boots a bot that is registered with pushd AND has its pushd session opened, so it
// can receive guild game events. Caller defers harness.RemoveKaijuFromDb.
func guildChatBot(t *testing.T, lobbydURL string) *kaiju.FKaiju {
	t.Helper()
	k, err := harness.PrepareDevToPlayWithChat(lobbydURL)
	if err != nil {
		t.Fatalf("PrepareDevToPlayWithChat: %v", err)
	}
	// Open the pushd session (OnConnected) before any event is triggered — pushd drops pushes to a
	// Closed session, so a skipped /status means later events never buffer.
	k.ReqPushdStatus()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqPushdStatus for %s: %v", k.DevAccount(), err)
	}
	return k
}

// guildCreate cheats the master enough gold to cover the creation cost, then creates a guild with
// the given join policy and returns the new guild id. Fails the test on any error.
func guildCreate(t *testing.T, k *kaiju.FKaiju, policy cms.EGuildJoinPolicy) cms.FGuildId {
	t.Helper()
	// A fresh account holds exactly the creation cost (Gold 1000); cheat a comfortable margin so a
	// prior partial spend can't starve the create. Gold is Money → no storage gate on the grant.
	k.CheatItem(cms.ItemNoGold, int(cms.GuildCreateCost)*10)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("cheat gold for %s: %v", k.DevAccount(), err)
	}
	// 10-char alpha name — random so a leaked row from a prior run can't collide on UNIQUE(name).
	k.ReqGuildCreate(random.Alphabet(10), policy, 1)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("guild create for %s: %v (serr=%v)", k.DevAccount(), err, k.GetLastSerr())
	}
	return k.LastL2cPacket().(*l2c.FGuildCreate).Guild.GuildId
}

// ------------------------------------------------------------------------------------------
// Push-event poll helpers
// ------------------------------------------------------------------------------------------

// pollGuildEvent polls the bot's pushd /fetch until a Category=Game event of the wanted guild
// event type arrives, or the deadline passes. Delivery is asynchronous (the notifier RPC lands
// just after the mutation's 200), hence the retry.
func pollGuildEvent(t *testing.T, k *kaiju.FKaiju, want cms.EGameEventType, label string) {
	t.Helper()
	assertEventually(t, 8*time.Second, label, func() error {
		k.ReqFetchPushd(1)
		if err := k.GetLastErr(); err != nil {
			return fmt.Errorf("fetch: %w", err)
		}
		for _, ev := range k.LastPushdEvents() {
			if ev.Category == cms.PushdCategoryGame && ev.Type == int8(want) {
				return nil
			}
		}
		return fmt.Errorf("%s (%v) not among %d fetched events", label, want, len(k.LastPushdEvents()))
	})
}

// pollGuildRoleChanged polls for a GuildRoleChanged event carrying the wanted NewRole. N6 fires on
// BOTH appoint (→ Vice) AND remove (→ Member) with the SAME event type, so the two are told apart
// by decoding the payload role (the payload is "GuildRoleChanged:<json>" — the pushd game-event
// prefix, see BroadcastPersonalGameEvent).
func pollGuildRoleChanged(t *testing.T, k *kaiju.FKaiju, wantRole cms.EGuildRole, label string) {
	t.Helper()
	prefix := cms.GameEventTypeGuildRoleChanged.String() + ":"
	assertEventually(t, 8*time.Second, label, func() error {
		k.ReqFetchPushd(1)
		if err := k.GetLastErr(); err != nil {
			return fmt.Errorf("fetch: %w", err)
		}
		for _, ev := range k.LastPushdEvents() {
			if ev.Category != cms.PushdCategoryGame || ev.Type != int8(cms.GameEventTypeGuildRoleChanged) {
				continue
			}
			var msg co.FGuildRoleChangedMsg
			if err := json.Unmarshal([]byte(strings.TrimPrefix(ev.Msg.Payload, prefix)), &msg); err != nil {
				continue
			}
			if msg.NewRole == wantRole {
				return nil
			}
		}
		return fmt.Errorf("%s (role %v) not among %d fetched events", label, wantRole, len(k.LastPushdEvents()))
	})
}

// ------------------------------------------------------------------------------------------
// Direct DB probes (dev MySQL) — verify server-external "what the DB holds"
// ------------------------------------------------------------------------------------------

func openGuildDB(t *testing.T) *sql.DB {
	t.Helper()
	db, err := sql.Open("mysql", guildDevDSN)
	if err != nil {
		t.Fatalf("sql.Open guild DB: %v", err)
	}
	return db
}

// guildRoleInDb returns (role, true) if the user is a member of ANY guild (guild_members PK is
// user_id — a user is in at most one guild), else (0, false).
func guildRoleInDb(t *testing.T, userId int) (int, bool) {
	t.Helper()
	db := openGuildDB(t)
	defer db.Close()
	var role int
	err := db.QueryRow("SELECT role FROM guild_members WHERE user_id = ?", userId).Scan(&role)
	if err == sql.ErrNoRows {
		return 0, false
	}
	if err != nil {
		t.Fatalf("guildRoleInDb(%d): %v", userId, err)
	}
	return role, true
}

// guildMasterInDb returns guilds.master_user_id for the guild (0 if the guild no longer exists).
func guildMasterInDb(t *testing.T, guildId cms.FGuildId) int {
	t.Helper()
	db := openGuildDB(t)
	defer db.Close()
	var master int
	err := db.QueryRow("SELECT master_user_id FROM guilds WHERE guild_id = ?", int64(guildId)).Scan(&master)
	if err == sql.ErrNoRows {
		return 0
	}
	if err != nil {
		t.Fatalf("guildMasterInDb(%d): %v", guildId, err)
	}
	return master
}

// guildMemberCountInDb returns how many member rows the guild has.
func guildMemberCountInDb(t *testing.T, guildId cms.FGuildId) int {
	t.Helper()
	db := openGuildDB(t)
	defer db.Close()
	var n int
	if err := db.QueryRow("SELECT COUNT(*) FROM guild_members WHERE guild_id = ?", int64(guildId)).Scan(&n); err != nil {
		t.Fatalf("guildMemberCountInDb(%d): %v", guildId, err)
	}
	return n
}

// guildApplicantExistsInDb reports whether a pending applicant row exists for (guild, user).
func guildApplicantExistsInDb(t *testing.T, guildId cms.FGuildId, userId int) bool {
	t.Helper()
	db := openGuildDB(t)
	defer db.Close()
	var n int
	if err := db.QueryRow(
		"SELECT COUNT(*) FROM guild_applicants WHERE guild_id = ? AND user_id = ?",
		int64(guildId), userId).Scan(&n); err != nil {
		t.Fatalf("guildApplicantExistsInDb(%d,%d): %v", guildId, userId, err)
	}
	return n > 0
}

// assertGuildFullyGone asserts every guild table has zero rows for the guild — the post-disband
// leak check (guilds / guild_members / guild_applicants / guild_items). Also the proof the
// FS1-CLEANUP tables are cleaned: a disband must leave nothing behind.
func assertGuildFullyGone(t *testing.T, guildId cms.FGuildId) {
	t.Helper()
	db := openGuildDB(t)
	defer db.Close()
	for _, tbl := range []string{"guilds", "guild_members", "guild_applicants", "guild_items"} {
		var n int
		q := fmt.Sprintf("SELECT COUNT(*) FROM %s WHERE guild_id = ?", tbl)
		if err := db.QueryRow(q, int64(guildId)).Scan(&n); err != nil {
			t.Fatalf("count %s for guild %d: %v", tbl, guildId, err)
		}
		if n != 0 {
			t.Fatalf("guild %d leaked %d rows in %s after disband", guildId, n, tbl)
		}
	}
}

// ------------------------------------------------------------------------------------------
// N1+N2 — apply → approve (with relogin persistence)
// ------------------------------------------------------------------------------------------

// TestGuildApplyApprove — approval-apply fires N1 to the master; approve fires N2 to the
// applicant; after a relogin the applicant's membership persists (guild is on-demand, so this
// checks the reconnected clone's guild/status).
func TestGuildApplyApprove(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	applicant := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, applicant)

	guildId := guildCreate(t, master, cms.GuildJoinPolicyApproval)

	// applicant applies → N1 to master.
	applicant.ReqGuildJoin(guildId)
	if err := applicant.GetLastErr(); err != nil {
		t.Fatalf("applicant join(apply): %v (serr=%v)", err, applicant.GetLastSerr())
	}
	if !guildApplicantExistsInDb(t, guildId, applicant.NumUserId()) {
		t.Fatalf("applicant row missing after apply")
	}
	pollGuildEvent(t, master, cms.GameEventTypeGuildApplication, "master receives GuildApplication (N1)")

	// master approves → N2 to applicant.
	master.ReqGuildApprove(guildId, applicant.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("approve: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, applicant, cms.GameEventTypeGuildApproved, "applicant receives GuildApproved (N2)")

	if role, ok := guildRoleInDb(t, applicant.NumUserId()); !ok || role != int(cms.GuildRoleMember) {
		t.Fatalf("applicant DB role after approve = (%d,%v), want member(%d)", role, ok, cms.GuildRoleMember)
	}

	// Relogin (new session) — guild membership must reload and get-my-guild show it.
	clone, err := harness.PrepareDevCloneToPlay(url, applicant)
	if err != nil {
		t.Fatalf("relogin applicant: %v", err)
	}
	clone.ReqGuildStatus()
	if err := clone.GetLastErr(); err != nil {
		t.Fatalf("clone ReqGuildStatus: %v", err)
	}
	if got := clone.LastL2cPacket().(*l2c.FGuildStatus).Guild.GuildId; got != guildId {
		t.Fatalf("after relogin get-my-guild = %d, want %d (membership not persisted)", got, guildId)
	}
	t.Logf("apply→approve: N1+N2 delivered; membership persisted across relogin")
}

// ------------------------------------------------------------------------------------------
// N3 — reject
// ------------------------------------------------------------------------------------------

// TestGuildReject — approval-apply then master rejects; applicant receives N3 and is NOT a member.
func TestGuildReject(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	applicant := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, applicant)

	guildId := guildCreate(t, master, cms.GuildJoinPolicyApproval)

	applicant.ReqGuildJoin(guildId)
	if err := applicant.GetLastErr(); err != nil {
		t.Fatalf("applicant join(apply): %v (serr=%v)", err, applicant.GetLastSerr())
	}
	pollGuildEvent(t, master, cms.GameEventTypeGuildApplication, "master receives GuildApplication (N1)")

	master.ReqGuildReject(guildId, applicant.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("reject: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, applicant, cms.GameEventTypeGuildRejected, "applicant receives GuildRejected (N3)")

	if guildApplicantExistsInDb(t, guildId, applicant.NumUserId()) {
		t.Fatalf("applicant row still present after reject")
	}
	if _, ok := guildRoleInDb(t, applicant.NumUserId()); ok {
		t.Fatalf("rejected applicant must not be a member")
	}
	t.Logf("reject: N3 delivered; applicant is not a member")
}

// ------------------------------------------------------------------------------------------
// N4 — kick (with relogin gone-check)
// ------------------------------------------------------------------------------------------

// TestGuildKick — member auto-joins; master kicks; kicked bot receives N4 and is gone after relogin.
func TestGuildKick(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	member := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, member)

	guildId := guildCreate(t, master, cms.GuildJoinPolicyAuto)

	member.ReqGuildJoin(guildId) // auto policy → immediate member
	if err := member.GetLastErr(); err != nil {
		t.Fatalf("member auto-join: %v (serr=%v)", err, member.GetLastSerr())
	}
	if role, ok := guildRoleInDb(t, member.NumUserId()); !ok || role != int(cms.GuildRoleMember) {
		t.Fatalf("member DB role after join = (%d,%v), want member", role, ok)
	}

	master.ReqGuildKick(member.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("kick: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, member, cms.GameEventTypeGuildKicked, "kicked member receives GuildKicked (N4)")

	if _, ok := guildRoleInDb(t, member.NumUserId()); ok {
		t.Fatalf("kicked member still in guild_members")
	}

	// Relogin — the kicked bot's get-my-guild must be empty (no stale membership).
	clone, err := harness.PrepareDevCloneToPlay(url, member)
	if err != nil {
		t.Fatalf("relogin kicked member: %v", err)
	}
	clone.ReqGuildStatus()
	if err := clone.GetLastErr(); err != nil {
		t.Fatalf("clone ReqGuildStatus: %v", err)
	}
	if got := clone.LastL2cPacket().(*l2c.FGuildStatus).Guild.GuildId; got != 0 {
		t.Fatalf("after kick+relogin get-my-guild = %d, want 0 (empty)", got)
	}
	t.Logf("kick: N4 delivered; membership gone after relogin")
}

// ------------------------------------------------------------------------------------------
// N5 — transfer master (with relogin role-check)
// ------------------------------------------------------------------------------------------

// TestGuildTransferMaster — master transfers to a member; the NEW master receives N5; roles are
// correct in the DB and after the new master relogins.
func TestGuildTransferMaster(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	member := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, member)

	guildId := guildCreate(t, master, cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if err := member.GetLastErr(); err != nil {
		t.Fatalf("member auto-join: %v (serr=%v)", err, member.GetLastSerr())
	}

	master.ReqGuildTransferMaster(member.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("transferMaster: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, member, cms.GameEventTypeGuildMasterChanged, "new master receives GuildMasterChanged (N5)")

	// DB: master pointer moved, roles swapped (new=master, old=member).
	if got := guildMasterInDb(t, guildId); got != member.NumUserId() {
		t.Fatalf("guilds.master_user_id = %d, want new master %d", got, member.NumUserId())
	}
	if role, ok := guildRoleInDb(t, member.NumUserId()); !ok || role != int(cms.GuildRoleMaster) {
		t.Fatalf("new master DB role = (%d,%v), want master", role, ok)
	}
	if role, ok := guildRoleInDb(t, master.NumUserId()); !ok || role != int(cms.GuildRoleMember) {
		t.Fatalf("old master DB role = (%d,%v), want member", role, ok)
	}

	// Relogin the new master — role must reload as master.
	clone, err := harness.PrepareDevCloneToPlay(url, member)
	if err != nil {
		t.Fatalf("relogin new master: %v", err)
	}
	clone.ReqGuildStatus()
	if err := clone.GetLastErr(); err != nil {
		t.Fatalf("clone ReqGuildStatus: %v", err)
	}
	status := clone.LastL2cPacket().(*l2c.FGuildStatus)
	if status.Guild.GuildId != guildId || status.Guild.MasterUserId != member.UserId() {
		t.Fatalf("after transfer+relogin guild=%d master=%d, want guild=%d master=%d",
			status.Guild.GuildId, status.Guild.MasterUserId, guildId, member.UserId())
	}
	t.Logf("transfer: N5 delivered to new master; roles correct after relogin")
}

// ------------------------------------------------------------------------------------------
// N6 — vice appoint AND remove (SF-2: both directions emit GuildRoleChanged)
// ------------------------------------------------------------------------------------------

// TestGuildViceAppointRemove — master appoints a member as vice (N6 → Vice), then removes the vice
// (N6 → Member); the same bot receives BOTH GuildRoleChanged events, distinguished by NewRole.
func TestGuildViceAppointRemove(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	member := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, member)

	guildId := guildCreate(t, master, cms.GuildJoinPolicyAuto)
	member.ReqGuildJoin(guildId)
	if err := member.GetLastErr(); err != nil {
		t.Fatalf("member auto-join: %v (serr=%v)", err, member.GetLastSerr())
	}

	// Appoint → N6 (Vice).
	master.ReqGuildAppointVice(member.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("appointVice: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildRoleChanged(t, member, cms.GuildRoleVice, "member receives GuildRoleChanged→Vice (N6 appoint)")
	if role, ok := guildRoleInDb(t, member.NumUserId()); !ok || role != int(cms.GuildRoleVice) {
		t.Fatalf("member DB role after appoint = (%d,%v), want vice", role, ok)
	}

	// Remove → N6 (Member) — SF-2: remove must ALSO emit GuildRoleChanged.
	master.ReqGuildRemoveVice(member.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("removeVice: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildRoleChanged(t, member, cms.GuildRoleMember, "member receives GuildRoleChanged→Member (N6 remove)")
	if role, ok := guildRoleInDb(t, member.NumUserId()); !ok || role != int(cms.GuildRoleMember) {
		t.Fatalf("member DB role after remove = (%d,%v), want member", role, ok)
	}
	t.Logf("vice: N6 delivered on BOTH appoint (→Vice) and remove (→Member)")
}

// ------------------------------------------------------------------------------------------
// Full-lifecycle e2e — every mutation + its notification, ending in a leak-free disband
// ------------------------------------------------------------------------------------------

// TestGuildFullLifecycleE2E drives the whole guild lifecycle through real lobbyd + pushd,
// asserting BOTH the DB state AND the expected notification at each step:
//
//	create → 3 approval joins (apply+approve, N1+N2) → appoint vice (N6→Vice) → remove vice
//	(N6→Member) → kick (N4) → member leave (no N) → transfer master (N5) → old master leave (to
//	reach solo) → disband (N7 = none), then assert every guild table is empty (leak check).
//
// The guild uses ONE join policy (Approval) — a single guild cannot mix auto and approval joins,
// so the plan's "auto-joins" are realized as approval joins here; the pure auto-join path is
// covered by TestGuildKick / TestGuildTransferMaster / TestGuildViceAppointRemove.
func TestGuildFullLifecycleE2E(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 1})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	// The client bot decodes cheat/guild responses against the CMS in THIS (test) process — load it
	// (mirrors every j-series test). Servers load their own CMS in their child processes.
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	url := cl.LobbydURL(0)

	master := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, master)
	b2 := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, b2)
	b3 := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, b3)
	b4 := guildChatBot(t, url)
	defer harness.RemoveKaijuFromDb(t, b4)

	// create (master, Approval policy).
	guildId := guildCreate(t, master, cms.GuildJoinPolicyApproval)
	if got := guildMasterInDb(t, guildId); got != master.NumUserId() {
		t.Fatalf("created guild master = %d, want %d", got, master.NumUserId())
	}

	// 3 joins via apply+approve. Each apply fires N1 to the master; each approve fires N2 to the
	// applicant. (approve clears only the approved user's own pending set, not the whole guild's.)
	for _, applicant := range []*kaiju.FKaiju{b2, b3, b4} {
		applicant.ReqGuildJoin(guildId)
		if err := applicant.GetLastErr(); err != nil {
			t.Fatalf("apply: %v (serr=%v)", err, applicant.GetLastSerr())
		}
		pollGuildEvent(t, master, cms.GameEventTypeGuildApplication, "master receives GuildApplication (N1)")

		master.ReqGuildApprove(guildId, applicant.UserId())
		if err := master.GetLastErr(); err != nil {
			t.Fatalf("approve: %v (serr=%v)", err, master.GetLastSerr())
		}
		pollGuildEvent(t, applicant, cms.GameEventTypeGuildApproved, "applicant receives GuildApproved (N2)")
	}
	if got := guildMemberCountInDb(t, guildId); got != 4 {
		t.Fatalf("member count after 3 joins = %d, want 4 (master + 3)", got)
	}

	// appoint b2 vice (N6 → Vice), then remove (N6 → Member).
	master.ReqGuildAppointVice(b2.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("appointVice: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildRoleChanged(t, b2, cms.GuildRoleVice, "b2 GuildRoleChanged→Vice (N6 appoint)")
	if role, ok := guildRoleInDb(t, b2.NumUserId()); !ok || role != int(cms.GuildRoleVice) {
		t.Fatalf("b2 role after appoint = (%d,%v), want vice", role, ok)
	}

	master.ReqGuildRemoveVice(b2.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("removeVice: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildRoleChanged(t, b2, cms.GuildRoleMember, "b2 GuildRoleChanged→Member (N6 remove)")
	if role, ok := guildRoleInDb(t, b2.NumUserId()); !ok || role != int(cms.GuildRoleMember) {
		t.Fatalf("b2 role after remove = (%d,%v), want member", role, ok)
	}

	// kick b3 (N4).
	master.ReqGuildKick(b3.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("kick b3: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, b3, cms.GameEventTypeGuildKicked, "b3 receives GuildKicked (N4)")
	if _, ok := guildRoleInDb(t, b3.NumUserId()); ok {
		t.Fatalf("kicked b3 still in guild")
	}

	// b4 leaves (no notification).
	b4.ReqGuildLeave()
	if err := b4.GetLastErr(); err != nil {
		t.Fatalf("b4 leave: %v (serr=%v)", err, b4.GetLastSerr())
	}
	if _, ok := guildRoleInDb(t, b4.NumUserId()); ok {
		t.Fatalf("b4 still in guild after leave")
	}

	// transfer master → b2 (N5). Guild is now master=b2, member=old master (2 members).
	master.ReqGuildTransferMaster(b2.UserId())
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("transferMaster: %v (serr=%v)", err, master.GetLastSerr())
	}
	pollGuildEvent(t, b2, cms.GameEventTypeGuildMasterChanged, "b2 receives GuildMasterChanged (N5)")
	if got := guildMasterInDb(t, guildId); got != b2.NumUserId() {
		t.Fatalf("master after transfer = %d, want b2 %d", got, b2.NumUserId())
	}

	// old master leaves so the new master (b2) is solo — disband requires solo.
	master.ReqGuildLeave()
	if err := master.GetLastErr(); err != nil {
		t.Fatalf("old master leave: %v (serr=%v)", err, master.GetLastSerr())
	}
	if got := guildMemberCountInDb(t, guildId); got != 1 {
		t.Fatalf("member count before disband = %d, want 1 (solo b2)", got)
	}

	// disband (solo). N7 = no notification.
	b2.ReqGuildDisband()
	if err := b2.GetLastErr(); err != nil {
		t.Fatalf("disband: %v (serr=%v)", err, b2.GetLastSerr())
	}
	// Leak check — every guild table empty after disband (proves FS1-CLEANUP tables are cleaned).
	assertGuildFullyGone(t, guildId)
	t.Logf("e2e: create→3 joins→vice appoint/remove→kick→leave→transfer→disband; notifications + DB verified; no leaks")
}
