package notifier

import (
	"encoding/json"
	"strings"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/proto/co"
	"fs1/proto/l2p"
)

// Guild push-notification unit tests (N1–N6). These assert that each SendGuild* notifier
// entry point RPCs to the OWNING pushd's `/gameEvent` endpoint with an l2p.FPersonalMsg whose
// Msg is the "<EGameEventType>:<JSON>" payload carrying the right event type + recipient — the
// exact contract TestSendNewMailNotification_RpcsToOwningPushdGameEvent proves for mail.
//
// They live in package notifier (NOT lobbyd/guild_test.go) because the request / fnGetNodeInfo /
// fnGetUserLastPushdIdByUserId seams are package-private: the swap helpers (swapRequest,
// swapRequestSequence, swapWdbWredis, swapUserLastPushdIdByUserId in request_test.go) can only
// rebind them from inside this package. The handler→SendGuild* wiring (which handler fires which
// N) is proven by the handlers in route/guild AND the end-to-end integration suite; here we pin
// that each notifier entry point routes to /gameEvent with the correct payload + recipient.

const (
	testGuildId     cms.FGuildId = 424242
	testApplicantId cms.FUserId  = 700
	testManagerA    cms.FUserId  = 800
	testManagerB    cms.FUserId  = 801
)

// swapGuildPushdResolvers wires the two lookups every per-user guild push needs: the
// user→owning-pushd-node map (by user id) and the node→addr map. Both resolve to the single
// test pushd node/addr so a captured request's addr is deterministic.
func swapGuildPushdResolvers(t *testing.T) {
	t.Helper()
	swapUserLastPushdIdByUserId(t, func(cms.FUserId) (int, error) { return testPushdNodeId, nil })
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{NodeId: nodeId, Addr: "10.0.9.9:9021"}, true, nil
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			t.Errorf("ListLive must not be called — per-user guild push routes by last_pushd_id (svc=%s)", svc)
			return nil, nil
		},
		nil, nil,
	)
}

// assertGuildGameEvent asserts a captured request is a /gameEvent RPC to `wantUserId` whose
// payload has the "<eventType>:" prefix, and returns the decoded JSON body for further checks.
func assertGuildGameEvent(t *testing.T, cap capturedRequest, eventType cms.EGameEventType,
	wantUserId cms.FUserId) []byte {
	t.Helper()
	if cap.path != "/gameEvent" {
		t.Errorf("path=%q, want /gameEvent", cap.path)
	}
	pkt, ok := cap.packet.(l2p.FPersonalMsg)
	if !ok {
		t.Fatalf("packet type = %T, want l2p.FPersonalMsg", cap.packet)
	}
	if pkt.UserId != wantUserId {
		t.Errorf("packet UserId = %d, want %d", pkt.UserId, wantUserId)
	}
	prefix := eventType.String() + ":"
	if !strings.HasPrefix(pkt.Msg, prefix) {
		t.Fatalf("packet Msg = %q, want prefix %q", pkt.Msg, prefix)
	}
	return []byte(strings.TrimPrefix(pkt.Msg, prefix))
}

// N1 — apply notifies EVERY manager (master + vices) with a GuildApplication game event.
func TestSendGuildApplicationNotification_NotifiesEveryManager(t *testing.T) {
	swapGuildPushdResolvers(t)
	_, all := swapRequestSequence(t, []error{nil, nil})

	managers := []cms.FUserId{testManagerA, testManagerB}
	if err := SendGuildApplicationNotification(managers, testGuildId, testApplicantId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if len(*all) != len(managers) {
		t.Fatalf("captured %d RPCs, want %d (one per manager)", len(*all), len(managers))
	}
	for i, mgr := range managers {
		body := assertGuildGameEvent(t, (*all)[i], cms.GameEventTypeGuildApplication, mgr)
		var msg co.FGuildApplicationMsg
		if err := json.Unmarshal(body, &msg); err != nil {
			t.Fatalf("payload[%d] not FGuildApplicationMsg JSON: %v", i, err)
		}
		if msg.GuildId != testGuildId || msg.ApplicantId != testApplicantId {
			t.Errorf("payload[%d] = %+v, want GuildId=%d ApplicantId=%d",
				i, msg, testGuildId, testApplicantId)
		}
	}
}

// N1 edge — no managers → no RPC (offline/empty manager set must not fabricate a send).
func TestSendGuildApplicationNotification_NoManagers_NoRPC(t *testing.T) {
	swapGuildPushdResolvers(t)
	calls, _ := swapRequestSequence(t, nil)

	if err := SendGuildApplicationNotification(nil, testGuildId, testApplicantId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got := calls.Load(); got != 0 {
		t.Errorf("request calls=%d, want 0 (no managers to notify)", got)
	}
}

// N2 — approve notifies the applicant with a GuildApproved game event.
func TestSendGuildApprovedNotification_NotifiesApplicant(t *testing.T) {
	swapGuildPushdResolvers(t)
	cap := swapRequest(t, nil)

	if err := SendGuildApprovedNotification(testApplicantId, testGuildId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	body := assertGuildGameEvent(t, *cap, cms.GameEventTypeGuildApproved, testApplicantId)
	var msg co.FGuildApprovedMsg
	if err := json.Unmarshal(body, &msg); err != nil {
		t.Fatalf("payload not FGuildApprovedMsg JSON: %v", err)
	}
	if msg.GuildId != testGuildId {
		t.Errorf("payload GuildId = %d, want %d", msg.GuildId, testGuildId)
	}
}

// N3 — reject notifies the applicant with a GuildRejected game event.
func TestSendGuildRejectedNotification_NotifiesApplicant(t *testing.T) {
	swapGuildPushdResolvers(t)
	cap := swapRequest(t, nil)

	if err := SendGuildRejectedNotification(testApplicantId, testGuildId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	assertGuildGameEvent(t, *cap, cms.GameEventTypeGuildRejected, testApplicantId)
}

// N4 — kick notifies the ejected member with a GuildKicked game event.
func TestSendGuildKickedNotification_NotifiesTarget(t *testing.T) {
	swapGuildPushdResolvers(t)
	cap := swapRequest(t, nil)

	if err := SendGuildKickedNotification(testApplicantId, testGuildId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	assertGuildGameEvent(t, *cap, cms.GameEventTypeGuildKicked, testApplicantId)
}

// N5 — transfer-master notifies the NEW master ONLY (not the old master) with a
// GuildMasterChanged game event carrying the old master's id.
func TestSendGuildMasterChangedNotification_NotifiesNewMasterOnly(t *testing.T) {
	swapGuildPushdResolvers(t)
	cap := swapRequest(t, nil)

	const newMasterId cms.FUserId = 900
	const oldMasterId cms.FUserId = 901
	if err := SendGuildMasterChangedNotification(newMasterId, testGuildId, oldMasterId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	body := assertGuildGameEvent(t, *cap, cms.GameEventTypeGuildMasterChanged, newMasterId)
	var msg co.FGuildMasterChangedMsg
	if err := json.Unmarshal(body, &msg); err != nil {
		t.Fatalf("payload not FGuildMasterChangedMsg JSON: %v", err)
	}
	if msg.GuildId != testGuildId || msg.OldMasterId != oldMasterId {
		t.Errorf("payload = %+v, want GuildId=%d OldMasterId=%d", msg, testGuildId, oldMasterId)
	}
}

// N6 — role-changed notifies the target on BOTH appoint (→ Vice) AND remove (→ Member) with a
// GuildRoleChanged game event carrying the new role (SF-2: both directions must fire).
func TestSendGuildRoleChangedNotification_AppointAndRemove(t *testing.T) {
	const targetId cms.FUserId = 950

	for _, tc := range []struct {
		name    string
		newRole cms.EGuildRole
	}{
		{"appoint-vice", cms.GuildRoleVice},
		{"remove-vice", cms.GuildRoleMember},
	} {
		t.Run(tc.name, func(t *testing.T) {
			swapGuildPushdResolvers(t)
			cap := swapRequest(t, nil)

			if err := SendGuildRoleChangedNotification(targetId, testGuildId, tc.newRole); err != nil {
				t.Fatalf("unexpected err: %v", err)
			}
			body := assertGuildGameEvent(t, *cap, cms.GameEventTypeGuildRoleChanged, targetId)
			var msg co.FGuildRoleChangedMsg
			if err := json.Unmarshal(body, &msg); err != nil {
				t.Fatalf("payload not FGuildRoleChangedMsg JSON: %v", err)
			}
			if msg.GuildId != testGuildId || msg.NewRole != tc.newRole {
				t.Errorf("payload = %+v, want GuildId=%d NewRole=%v", msg, testGuildId, tc.newRole)
			}
		})
	}
}
