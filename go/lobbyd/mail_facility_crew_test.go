package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"

	"fs1/botm/kaiju"
)

// mail_facility_crew_test.go — route-level (server + dev DB) tests for the unified
// item-grant pipeline via MAIL attachments (plan unify-item-grant-pipeline, Test Plan
// T3 Mail R8–R10).
//
// A facility/crew item delivered as a mail attachment must route through the SAME
// pipeline as cheat/buy: the attachment JSON ([]co.FStackDropItem,
// [{"No":<facilityOrCrewItemNo>,"Amount":1}]) resolves through IncItemGroupToDiff, so
// receiving lands the grant in the facilities / crews table (never items) and the
// l2c.FMailReceive / FMailReceiveAll response carries the new Facility / Crew arrays.
//
// Seeding: ReqCheatMail(cmsId, title, body, attachment, expirationSec) — attachment is
// the JSON [{"No":"<itemNo>","Amount":"<n>"}] form the existing TestMailReceive uses;
// the server unmarshals the string-quoted numbers into co.FStackDropItem.

// cheatMailAndGetId creates a direct mail carrying `attachment` and returns its mail id.
func cheatMailAndGetId(t *testing.T, k *kaiju.FKaiju, title, attachment string) cms.FMailId {
	t.Helper()
	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}
	k.ReqCheatMail(mailNo, title, "Body", attachment, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}
	cheat, ok := k.LastL2cPacket().(*l2c.FCheatMail)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatMail, got %T"), k.LastL2cPacket())
	}
	if cheat.Mail.MailId == 0 {
		t.Fatal(color.Red("cheat/mail returned zero mail id"))
	}
	return cms.FMailId(cheat.Mail.MailId)
}

// TestMailReceiveFacility (R8): mail with a facility-item attachment → receive → response
// Facility carries it; facilities row present, NO items row; a status reload reconstructs
// the facility into the store.
func TestMailReceiveFacility(t *testing.T) {
	itemRow, facilityNo := findFacilityTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"1"}]`, itemRow.No)
	mailId := cheatMailAndGetId(t, k, "Facility Mail", attachment)

	k.ReqMailReceive(mailId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive facility failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FMailReceive)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FMailReceive, got %T"), k.LastL2cPacket())
	}
	if len(resp.Facility) != 1 {
		t.Fatalf(color.Red("response Facility len: want 1, got %d"), len(resp.Facility))
	}
	if resp.Facility[0].Id == 0 {
		t.Fatal(color.Red("response facility id is zero"))
	}
	for _, it := range resp.ItemStatus {
		if it.No == itemRow.No {
			t.Fatalf(color.Red("facility attachment must NOT appear as co.FItem, got item_no=%d"), it.No)
		}
	}

	if got := dbCountFacilities(t, k, facilityNo); got != 1 {
		t.Fatalf(color.Red("facilities rows: want 1, got %d"), got)
	}
	if got := dbCountItems(t, k, itemRow.No); got != 0 {
		t.Fatalf(color.Red("items rows for a facility mail grant: want 0, got %d"), got)
	}
	dbId, _, _ := dbFacilityRow(t, k, facilityNo)
	if resp.Facility[0].Id != dbId {
		t.Fatalf(color.Red("facility_id divergence: response=%d DB=%d"), resp.Facility[0].Id, dbId)
	}

	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status reload failed: %v"), k.GetLastErr())
	}
	if _, ok := k.GetFacility().MapByFacilityId[dbId]; !ok {
		t.Fatalf(color.Red("Store().Facility missing the mail-granted facility id=%d"), dbId)
	}
	t.Log(color.Green("✓ R8 mail receive facility: resp.Facility, facilities row, no items row, Store has it"))
}

// TestMailReceiveCrew (R9): mail with a crew-item attachment → receive → response Crew
// carries it; crews row present, NO items row; status reload has the crew_no.
func TestMailReceiveCrew(t *testing.T) {
	itemRow, crewNo := findCrewTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if crew := k.GetCrew(); crew != nil {
		if _, owned := crew.Map[crewNo]; owned {
			t.Skipf("crew %d already owned via default seed — cannot test a fresh mail grant", crewNo)
		}
	}

	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"1"}]`, itemRow.No)
	mailId := cheatMailAndGetId(t, k, "Crew Mail", attachment)

	k.ReqMailReceive(mailId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive crew failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FMailReceive)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FMailReceive, got %T"), k.LastL2cPacket())
	}
	if len(resp.Crew) != 1 {
		t.Fatalf(color.Red("response Crew len: want 1, got %d"), len(resp.Crew))
	}
	if resp.Crew[0].No != crewNo {
		t.Fatalf(color.Red("response crew_no: want %d, got %d"), crewNo, resp.Crew[0].No)
	}
	for _, it := range resp.ItemStatus {
		if it.No == itemRow.No {
			t.Fatalf(color.Red("crew attachment must NOT appear as co.FItem, got item_no=%d"), it.No)
		}
	}

	if got := dbCountCrews(t, k, crewNo); got != 1 {
		t.Fatalf(color.Red("crews rows: want 1, got %d"), got)
	}
	if got := dbCountItems(t, k, itemRow.No); got != 0 {
		t.Fatalf(color.Red("items rows for a crew mail grant: want 0, got %d"), got)
	}

	k.ReqCrewStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status reload failed: %v"), k.GetLastErr())
	}
	if _, ok := k.GetCrew().Map[crewNo]; !ok {
		t.Fatalf(color.Red("Store().Crew missing the mail-granted crew_no=%d"), crewNo)
	}
	t.Log(color.Green("✓ R9 mail receive crew: resp.Crew, crews row, no items row, Store has it"))
}

// TestMailReceiveAllMixed (R10): three mails — facility + crew + goods — received with
// receiveAll. Each lands in its correct table (facilities / crews / items|vaults) and the
// response aggregates the facility and crew grants.
func TestMailReceiveAllMixed(t *testing.T) {
	facItemRow, facilityNo := findFacilityTypeItem(t)
	crewItemRow, crewNo := findCrewTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if crew := k.GetCrew(); crew != nil {
		if _, owned := crew.Map[crewNo]; owned {
			t.Skipf("crew %d already owned via default seed — cannot test a fresh mail grant", crewNo)
		}
	}

	// Drain any default-seeded mails FIRST so this test's receiveAll collects only the three
	// mails it seeds (a fresh account carries welcome mails whose gold attachments would
	// otherwise inflate the vault delta). Ignore errors — an empty mailbox is fine.
	k.ReqMailReceiveAll()

	// Gold is a Money/vault currency (IsVaultType) — it lands in the vaults table, not the
	// inven mirror, so assert it via the vaults read-back (CountItem only sees inven items).
	// Using a vault currency for the "goods" leg also sidesteps the storage-capacity gate a
	// plain Goods item would hit on a storage-less fresh account.
	goldBefore := dbVaultAmount(t, k, cms.ItemNoGold)
	const goldGrant = 70

	// Seed three mails: facility, crew, goods (gold currency).
	cheatMailAndGetId(t, k, "Mix Facility", fmt.Sprintf(`[{"No":"%d","Amount":"1"}]`, facItemRow.No))
	cheatMailAndGetId(t, k, "Mix Crew", fmt.Sprintf(`[{"No":"%d","Amount":"1"}]`, crewItemRow.No))
	cheatMailAndGetId(t, k, "Mix Goods", fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, cms.ItemNoGold, goldGrant))

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FMailReceiveAll)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FMailReceiveAll, got %T"), k.LastL2cPacket())
	}

	// Response aggregates the facility + crew grants.
	foundFacility := false
	for _, f := range resp.Facility {
		if f.No == facilityNo && f.Id != 0 {
			foundFacility = true
		}
	}
	if !foundFacility {
		t.Fatalf(color.Red("receiveAll response Facility missing facility_no=%d: %+v"), facilityNo, resp.Facility)
	}
	foundCrew := false
	for _, c := range resp.Crew {
		if c.No == crewNo {
			foundCrew = true
		}
	}
	if !foundCrew {
		t.Fatalf(color.Red("receiveAll response Crew missing crew_no=%d: %+v"), crewNo, resp.Crew)
	}

	// Each grant landed in its correct table.
	if got := dbCountFacilities(t, k, facilityNo); got != 1 {
		t.Fatalf(color.Red("facilities rows: want 1, got %d"), got)
	}
	if got := dbCountCrews(t, k, crewNo); got != 1 {
		t.Fatalf(color.Red("crews rows: want 1, got %d"), got)
	}
	if got := dbCountItems(t, k, facItemRow.No); got != 0 {
		t.Fatalf(color.Red("facility attachment leaked into items: want 0, got %d"), got)
	}
	if got := dbCountItems(t, k, crewItemRow.No); got != 0 {
		t.Fatalf(color.Red("crew attachment leaked into items: want 0, got %d"), got)
	}
	// Goods (gold currency) landed in vaults, not facilities/crews/items.
	if got := dbVaultAmount(t, k, cms.ItemNoGold); got != goldBefore+goldGrant {
		t.Fatalf(color.Red("gold (vaults) after receiveAll: want %d, got %d"), goldBefore+goldGrant, got)
	}
	t.Log(color.Green("✓ R10 mail receiveAll mixed: facility→facilities, crew→crews, goods→vaults; response aggregates"))
}
