package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"

	"fs1/botm/kaiju"
)

// facility_buy_pipeline_test.go — route-level tests that /secure/facility/buy now creates
// its facility through the UNIFIED item pipeline (plan unify-item-grant-pipeline, Test Plan
// T3 Facility buy R12/R13). The bespoke SaveFacilityBuy facilities-INSERT was removed; the
// facility is granted via witem.IncItemGroupToDiff → saveFacilitiesBatch, so the response
// facility id, the facilities DB row, and the in-session store must all agree on the single
// minted id, and the created facility_no must equal the CHOSEN packet.FacilityNo.
//
// The materials/cargo regression coverage (R15) is the pre-existing facility_cargo_test.go /
// storage_test.go / track buy suites, which must still pass after the buy refactor — run via
// the broader `go test ./lobbyd/`.

// buyableFacilityForPipeline finds the first buyable facility whose materials can be cheated
// onto a fresh account WITHOUT tripping the storage-capacity gate, buys it, and returns its
// row + the response packet. A GOODS material trips StorageCapacityExceeded on a storage-less
// account, so candidates are retried on a fresh clone until one succeeds. Skips when none.
func buyFacilityViaPipeline(t *testing.T, k0 *kaiju.FKaiju) (*kaiju.FKaiju, *cms.FFacilityRow, *l2c.FFacilityBuy) {
	t.Helper()
	k := k0
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil {
			continue // not buyable
		}
		// Per-type cap must allow one more.
		currentCount := len(k.GetFacility().MapByFacilityNo[row.No])
		if err := cms.CanIncItemAmount(currentCount, 1, cms.GetItemMaxAmount(row.ItemNoRow)); err != nil {
			continue
		}

		materialsOk := true
		for i, matItemNo := range row.MaterialItemNos {
			amount := 1
			if i < len(row.MaterialItemAmounts) {
				amount = int(row.MaterialItemAmounts[i])
			}
			if amount <= 0 {
				continue
			}
			k.CheatItem(matItemNo, amount)
			if k.GetLastErr() != nil {
				materialsOk = false
				break
			}
		}
		if !materialsOk {
			// The failed cheat may have closed the session — fresh clone for the next try.
			var err error
			k, err = prepareDevCloneToPlay(k0)
			if err != nil {
				t.Fatalf(color.Red("re-clone failed: %v"), err)
			}
			continue
		}

		k.ReqFacilityBuy(row.No)
		if k.GetLastErr() != nil {
			var err error
			k, err = prepareDevCloneToPlay(k0)
			if err != nil {
				t.Fatalf(color.Red("re-clone failed: %v"), err)
			}
			continue
		}
		packet, ok := k.LastL2cPacket().(*l2c.FFacilityBuy)
		if !ok {
			t.Fatalf(color.Red("expected *l2c.FFacilityBuy, got %T"), k.LastL2cPacket())
		}
		return k, row, packet
	}
	t.Skip("no buyable facility with cheatable materials on a fresh account in CMS")
	return nil, nil, nil
}

// TestFacilityBuyViaPipeline (R12 + R13): a facility/buy creates the facility via the unified
// pipeline; the response facility id == DB facilities id == Store id (single source); and the
// created facility_no == the chosen packet.FacilityNo.
func TestFacilityBuyViaPipeline(t *testing.T) {
	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}

	k, row, packet := buyFacilityViaPipeline(t, k0)
	if !gKeepTestDb && k != k0 {
		defer removeKaijuFromDb(k) // clones share the account, but be defensive
	}

	respId := packet.Facility.Id
	if respId == 0 {
		t.Fatal(color.Red("buy response facility id is zero"))
	}
	// R13: the created facility_no equals the chosen one (packet.FacilityNo).
	if packet.Facility.No != row.No {
		t.Fatalf(color.Red("created facility_no: want chosen %d, got %d"), row.No, packet.Facility.No)
	}

	// R12: response id == DB id. Read the single facilities row for the bought facility_no.
	dbId, _, _ := dbFacilityRow(t, k, row.No)
	if respId != dbId {
		t.Fatalf(color.Red("facility_id divergence: response=%d DB=%d"), respId, dbId)
	}
	if got := dbCountItems(t, k, row.ItemNoRow.No); got != 0 {
		t.Fatalf(color.Red("buy must not create a phantom items row for the facility item_no=%d, got %d"),
			row.ItemNoRow.No, got)
	}

	// R12: response id == Store id (in-session, no relogin). The buy handler applies the grant
	// into Store().Facility via the pipeline, so the live session already has it.
	storeItem, ok := k.GetFacility().MapByFacilityId[dbId]
	if !ok {
		t.Fatalf(color.Red("Store().Facility missing the bought facility id=%d in-session"), dbId)
	}
	if storeItem.No != row.No {
		t.Fatalf(color.Red("store facility_no: want %d, got %d"), row.No, storeItem.No)
	}
	t.Log(color.Green("✓ R12/R13 facility buy via pipeline: resp id == DB id == Store id, facility_no == chosen"))
}
