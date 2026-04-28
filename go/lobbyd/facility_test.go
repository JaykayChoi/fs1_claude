package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"
)

func TestFacilityStatus(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
	}

	facility := k.GetFacility()
	if facility == nil {
		t.Fatal(color.Red("facility store is nil after status"))
	}
	t.Logf("facility count: %d", facility.Count())
}

func TestFacilityPlaceAndStore(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
	}

	// Find an inventory facility to place.
	var targetId cms.FFacilityId
	for id, item := range k.GetFacility().MapByFacilityId {
		if item.State == cms.FacilityStateInventory {
			targetId = id
			break
		}
	}
	if targetId == 0 {
		t.Skip("no inventory facility to place")
	}

	const posX, posY int32 = 5, 5

	// Place
	k.ReqFacilityPlace(targetId, posX, posY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/place failed: %v"), k.GetLastErr())
	}

	item := k.GetFacility().MapByFacilityId[targetId]
	if item.State != cms.FacilityStatePlaced {
		t.Fatalf(color.Red("expected Placed state, got %v"), item.State)
	}
	if item.PosX != posX || item.PosY != posY {
		t.Fatalf(color.Red("position mismatch: got (%d,%d), want (%d,%d)"), item.PosX, item.PosY, posX, posY)
	}

	// Store
	k.ReqFacilityStore(targetId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/store failed: %v"), k.GetLastErr())
	}

	item = k.GetFacility().MapByFacilityId[targetId]
	if item.State != cms.FacilityStateInventory {
		t.Fatalf(color.Red("expected Inventory state after store, got %v"), item.State)
	}
	if item.PosX != 0 || item.PosY != 0 {
		t.Fatal(color.Red("position should be cleared after store"))
	}
}

func TestFacilityBuy(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
	}

	// Pick a buyable facility: first cms.Facility entry where max amount is not reached.
	var targetRow *cms.FFacilityRow
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil {
			continue
		}
		currentCount := len(k.GetFacility().MapByFacilityNo[row.No])
		maxAmount := cms.GetItemMaxAmount(row.ItemNoRow)
		if err2 := cms.CanIncItemAmount(currentCount, 1, maxAmount); err2 == nil {
			targetRow = row
			break
		}
	}
	if targetRow == nil {
		t.Skip("no buyable facility found in CMS")
	}
	t.Logf("buying facility_no=%d", targetRow.No)

	// Cheat materialitems.
	for i, matItemNo := range targetRow.MaterialItemNos {
		if i >= len(targetRow.MaterialItemAmounts) {
			break
		}
		amount := int(targetRow.MaterialItemAmounts[i])
		if amount <= 0 {
			continue
		}
		k.CheatItem(matItemNo, amount)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat material item %d failed: %v"), matItemNo, k.GetLastErr())
		}
	}

	countBefore := k.GetFacility().Count()

	k.ReqFacilityBuy(targetRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy failed: %v"), k.GetLastErr())
	}

	countAfter := k.GetFacility().Count()
	if countAfter != countBefore+1 {
		t.Fatalf(color.Red("facility count should increase by 1: before=%d after=%d"), countBefore, countAfter)
	}

	// Verify the new facility is in Inventory state.
	buyPacket, ok := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if !ok || buyPacket == nil {
		t.Fatal(color.Red("last packet is not FFacilityBuy"))
	}
	newItem := k.GetFacility().MapByFacilityId[buyPacket.Facility.Id]
	if newItem == nil {
		t.Fatal(color.Red("newly bought facility not found in store"))
	}
	if newItem.State != cms.FacilityStateInventory {
		t.Fatalf(color.Red("new facility state should be Inventory, got %v"), newItem.State)
	}
	if newItem.No != targetRow.No {
		t.Fatalf(color.Red("facility_no mismatch: got %d, want %d"), newItem.No, targetRow.No)
	}
}
