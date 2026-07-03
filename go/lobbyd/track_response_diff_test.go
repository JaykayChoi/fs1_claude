package main

// TrackResponse* — the embedded-TrackDiff acceptance suite.
//
// The shipped track pipeline accumulates GetItem/UsePlayTrack progress on every
// item-acquisition write API and commits it in the SAME transaction as the grant
// (GO_RULE.md §GetItem Accumulation). Each acquisition L2C response now ALSO carries
// that just-accumulated delta inline as `TrackDiff co.FTrackDiff`, so the client
// applies progress WITHOUT a follow-up track/status round trip. The route attaches it
// only when `trackDiff.HasChange()` is true (no-change diffs are left off the wire so
// the client skips them — the omitempty-equivalent contract).
//
// track_test.go already verifies that accumulation lands by re-reading the SEPARATE
// track/status response. What was untested — and what this file fills — is the
// TrackDiff carried IN the acquisition response itself, for all six acquisition paths
// (CheatItem, FacilityBuy, FacilityGetProducedItems, FacilityGetAllProducedItems,
// MailReceive, MailReceiveAll) plus the no-change empty-diff path and the play-track
// pre-accumulation path. Where a kaiju Req* helper does not expose the response,
// k.LastL2cPacket() is type-asserted — the acquisition response IS the last packet.
//
// In-process kaiju pattern (GO_TEST_POLICY.md): swapMainQuestCms injects fake CMS rows
// (the real CMS lacks GetItem/UsePlayTrack quests on the items we need), prepareDevToPlay
// boots a bot that shares the server's cms globals, and the defer restore() reverts them.
// t.Parallel is forbidden here because every test mutates the cms.MainQuest globals.

import (
	"fmt"
	"math"
	"testing"

	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// assertEmptyTrackDiff fails unless the wire diff is the "no change" marker: no main
// quest (No == 0, the zero value ToProtoMainQuest emits when MainQuest.Row is nil) AND
// no play tracks. This is the HasChange()==false contract the route relies on to leave
// the field off the wire — the client-side omitempty equivalent.
func assertEmptyTrackDiff(t *testing.T, td co.FTrackDiff, where string) {
	t.Helper()
	if td.MainQuest.No != 0 {
		t.Fatalf(color.Red("%s: expected empty TrackDiff but MainQuest.No=%d (count=%d)"),
			where, td.MainQuest.No, td.MainQuest.Count)
	}
	if len(td.PlayTracks) != 0 {
		t.Fatalf(color.Red("%s: expected empty TrackDiff but PlayTracks=%v"), where, td.PlayTracks)
	}
}

// TestTrackResponseCheatItemCarriesDiff — a CheatItem grant that matches the active
// GetItem quest must carry the accumulated MainQuest in its OWN response TrackDiff, and
// that inline diff must equal what a following track/status reports (the client must be
// able to trust the inline diff in lieu of a status re-fetch — consistency guard).
func TestTrackResponseCheatItemCarriesDiff(t *testing.T) {
	const questCount = int32(99)
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		// Active quest tracks Gold acquisition; QuestCount large so the cap never
		// clips the small grants below (a clipped count would mask the delta).
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: questCount},
	})
	defer restore()

	k, err := prepareDevToPlay() // full login sweep latches Track loaded → cheat passes ValidateStoreComplete
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const grant = 4
	k.CheatItem(cms.ItemNoGold, grant)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	// The cheat RESPONSE itself carries the accumulated quest progress inline.
	cheat := k.LastL2cPacket().(*l2c.FCheatItem)
	if cheat.TrackDiff.MainQuest.No != 1 {
		t.Fatalf(color.Red("cheat response TrackDiff.MainQuest.No expected 1 (active quest), got %d"),
			cheat.TrackDiff.MainQuest.No)
	}
	if cheat.TrackDiff.MainQuest.Count != grant {
		t.Fatalf(color.Red("cheat response TrackDiff.MainQuest.Count expected %d, got %d"),
			grant, cheat.TrackDiff.MainQuest.Count)
	}

	// Consistency: the inline diff must agree with the authoritative track/status — a
	// client that applies the inline diff must reach the same state status would report.
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	status := k.LastL2cPacket().(*l2c.FTrackStatus)
	if status.MainQuest.No != cheat.TrackDiff.MainQuest.No ||
		status.MainQuest.Count != cheat.TrackDiff.MainQuest.Count {
		t.Fatalf(color.Red("inline TrackDiff {no:%d count:%d} disagrees with track/status {no:%d count:%d}"),
			cheat.TrackDiff.MainQuest.No, cheat.TrackDiff.MainQuest.Count,
			status.MainQuest.No, status.MainQuest.Count)
	}
}

// TestTrackResponseNoChangeIsEmpty — an acquisition whose granted item matches NO active
// GetItem quest accumulates nothing, so the route leaves TrackDiff off the wire
// (HasChange()==false). The decoded response carries the zero-value diff (MainQuest.No==0,
// no PlayTracks). This is the key omitempty-equivalent assertion: present-but-empty must
// be indistinguishable from absent so the client skips applying it.
func TestTrackResponseNoChangeIsEmpty(t *testing.T) {
	// We grant GOLD (Money type → never capacity-gated, so a fresh storage-less bot can
	// receive it) but make the active quest track a DIFFERENT Money item, so the grant
	// matches no quest and nothing accumulates. A Goods item would trip the storage-cap
	// gate on a fresh bot (no storage placed → capacity 0), which is a separate failure.
	var otherMoney cms.FItemNo
	for _, row := range cms.ItemArr {
		if row.ItemType == cms.ItemTypeMoney && row.No != cms.ItemNoGold {
			otherMoney = row.No
			break
		}
	}
	if otherMoney == 0 {
		t.Skip("no second Money item in CMS to use as a non-matching quest condition")
	}

	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(otherMoney), QuestCount: 99},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Grant Gold — does not match the quest (which tracks otherMoney), so no accumulation.
	k.CheatItem(cms.ItemNoGold, 5)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	cheat := k.LastL2cPacket().(*l2c.FCheatItem)
	assertEmptyTrackDiff(t, cheat.TrackDiff, "cheat granting a non-tracked item")
}

// TestTrackResponseFacilityBuyCarriesDiff — mirrors TestMainQuestFacilityBuyHook but
// asserts the FFacilityBuy RESPONSE TrackDiff (not the separate track/status). facility
// buy keys accumulation on the facility's BACKING ItemNo (facilityRow.ItemNoRow.No),
// never the FacilityNo (GO_RULE D4), so the fake quest tracks that backing item.
func TestTrackResponseFacilityBuyCarriesDiff(t *testing.T) {
	// Choose a facility a fresh user can buy (currentCount 0 fits 1) — same selection as
	// TestMainQuestFacilityBuyHook.
	var targetRow *cms.FFacilityRow
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil {
			continue
		}
		if err := cms.CanIncItemAmount(0, 1, cms.GetItemMaxAmount(row.ItemNoRow)); err == nil {
			targetRow = row
			break
		}
	}
	if targetRow == nil {
		t.Skip("no buyable facility found in CMS")
	}

	// Fake quest condition = the facility's backing ItemNo. swap before login so lazy
	// quest grant picks up the fake row.
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(targetRow.ItemNoRow.No), QuestCount: 99},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Fund the buy. A material that happens to equal the backing item would accumulate
	// here too, so capture the quest baseline AFTER funding, immediately before the buy.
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

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	base := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	k.ReqFacilityBuy(targetRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy failed: %v"), k.GetLastErr())
	}

	// The buy RESPONSE carries the +1 backing-item accumulation inline.
	buy := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if buy.TrackDiff.MainQuest.No != 1 {
		t.Fatalf(color.Red("facility/buy response TrackDiff.MainQuest.No expected 1, got %d"),
			buy.TrackDiff.MainQuest.No)
	}
	if buy.TrackDiff.MainQuest.Count != base+1 {
		t.Fatalf(color.Red("facility/buy response TrackDiff should accumulate +1 on backing item %d: %d -> %d"),
			targetRow.ItemNoRow.No, base, buy.TrackDiff.MainQuest.Count)
	}
}

// TestTrackResponseMailReceiveCarriesDiff — mirrors TestMainQuestMailReceiveHooks but
// asserts the FMailReceive / FMailReceiveAll RESPONSE TrackDiff (not track/status). The
// attached Gold accumulates onto the active GetItem(Gold) quest; the inline diff carries
// the post-grant cumulative count (+7 for receive, +5 more for receiveAll).
func TestTrackResponseMailReceiveCarriesDiff(t *testing.T) {
	// QuestCount MUST exceed whatever the default join-mail drain accumulates — at the cap,
	// AccumulateToDiff early-returns and the response carries no MainQuest diff at all. The
	// default mail's gold attachment is CMS data and can grow arbitrarily (currently 1e8),
	// so pin the cap at the int32 maximum instead of a fixed constant.
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: math.MaxInt32},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Drain default join mails first; their Gold may accumulate but is absorbed into the
	// baseline read next (result ignored — there may be nothing to receive).
	k.ReqMailReceiveAll()

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	base := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// (1) mail/receive of a Gold x7 attachment → response TrackDiff carries +7.
	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"7"}]`, cms.ItemNoGold)
	k.ReqCheatMail(mailNo, "Resp Diff Test", "Body", attachment, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}
	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)

	k.ReqMailReceive(cms.FMailId(cheatPacket.Mail.MailId))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive failed: %v"), k.GetLastErr())
	}
	recv := k.LastL2cPacket().(*l2c.FMailReceive)
	if recv.TrackDiff.MainQuest.No != 1 {
		t.Fatalf(color.Red("mail/receive response TrackDiff.MainQuest.No expected 1, got %d"),
			recv.TrackDiff.MainQuest.No)
	}
	if recv.TrackDiff.MainQuest.Count != base+7 {
		t.Fatalf(color.Red("mail/receive response TrackDiff should carry +7: %d -> %d"),
			base, recv.TrackDiff.MainQuest.Count)
	}

	// (2) mail/receiveAll of an added Gold x5 attachment → response TrackDiff carries the
	// aggregated cumulative count (+5 more, base+12 total).
	attachment2 := fmt.Sprintf(`[{"No":"%d","Amount":"5"}]`, cms.ItemNoGold)
	k.ReqCheatMail(mailNo, "Resp Diff Test 2", "Body", attachment2, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}
	recvAll := k.LastL2cPacket().(*l2c.FMailReceiveAll)
	if recvAll.TrackDiff.MainQuest.No != 1 {
		t.Fatalf(color.Red("mail/receiveAll response TrackDiff.MainQuest.No expected 1, got %d"),
			recvAll.TrackDiff.MainQuest.No)
	}
	if recvAll.TrackDiff.MainQuest.Count != base+12 {
		t.Fatalf(color.Red("mail/receiveAll response TrackDiff should carry +5 more: %d -> %d (want %d)"),
			base, recvAll.TrackDiff.MainQuest.Count, base+12)
	}
}

// TestTrackResponseGetProducedItemsCarriesDiff — the single-facility collect
// (getProducedItems) is the one acquisition hook track_test never exercised. Drive a
// crop facility produce→collect with a fake GetItem quest on the product ItemNo, then
// assert the FFacilityGetProducedItems RESPONSE TrackDiff reflects the granted product
// accumulation. The collect keys on the granted product ItemNos with the PRE-zero
// produced_count (GO_RULE: get_produced_items.go), so a 3-cycle collect of a 1/cycle
// product accumulates +3.
func TestTrackResponseGetProducedItemsCarriesDiff(t *testing.T) {
	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	productNo := recipe.ProductItemNosRows[0].No

	// Fake GetItem quest on the crop PRODUCT item. swap before the production bot logs in
	// so the lazy grant picks up the fake quest.
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(productNo), QuestCount: 99},
	})
	defer restore()

	k, crewNo := prepareProductionBot(t) // MAX-level storage → product fits
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	const cycles = int32(3)
	accrueCropCycles(t, k, facA, recipe, crewNo, cycles)

	// Baseline: assignCrew/changeProduction/buy above grant NO product (output is only
	// granted at collect), so the quest count is still 0 here — but read it to be exact.
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	base := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	k.ReqFacilityGetProducedItems(facA)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getProducedItems failed: %v"), k.GetLastErr())
	}

	got := k.LastL2cPacket().(*l2c.FFacilityGetProducedItems)
	if got.TrackDiff.MainQuest.No != 1 {
		t.Fatalf(color.Red("getProducedItems response TrackDiff.MainQuest.No expected 1, got %d"),
			got.TrackDiff.MainQuest.No)
	}
	// 1/cycle product collected over `cycles` cycles → +cycles accumulation.
	if got.TrackDiff.MainQuest.Count != base+cycles {
		t.Fatalf(color.Red("getProducedItems response TrackDiff should carry +%d (cycles): %d -> %d"),
			cycles, base, got.TrackDiff.MainQuest.Count)
	}
}

// TestTrackResponsePlayTrackPreAccumulation — mirrors TestTrackPlayTrackPreAccumulation
// but asserts the play-track pre-accumulation lands in an ACQUISITION RESPONSE's
// TrackDiff.PlayTracks (not the separate track/status). A FUTURE UsePlayTrack quest
// pre-accumulates from the moment its key matches a grant, so a CheatItem(Gold) grant —
// while quest 1 (the current quest) is also Gold — produces a response whose
// TrackDiff.PlayTracks carries the future quest's pre-accumulated key.
func TestTrackResponsePlayTrackPreAccumulation(t *testing.T) {
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 99},
		// Future quest (not the active one) — UsePlayTrack so it pre-accumulates now.
		{No: 2, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(cms.ItemNoGold), QuestCount: 99, UsePlayTrack: true},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const grant = 4
	k.CheatItem(cms.ItemNoGold, grant)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item failed: %v"), k.GetLastErr())
	}

	cheat := k.LastL2cPacket().(*l2c.FCheatItem)

	// The future UsePlayTrack quest's key must be pre-accumulated in the RESPONSE's
	// TrackDiff.PlayTracks (keyed exactly as the status path keys it).
	wantKey := wtrack.GetPlayTrackKey(cms.TrackingTypeGetItem, int32(cms.ItemNoGold), 0)
	found := false
	for _, pt := range cheat.TrackDiff.PlayTracks {
		if pt.Key == wantKey {
			found = true
			if pt.Value != grant {
				t.Fatalf(color.Red("response play track %s expected %d, got %d"),
					wantKey, grant, pt.Value)
			}
		}
	}
	if !found {
		t.Fatalf(color.Red("play track key %s not found in response TrackDiff.PlayTracks %v"),
			wantKey, cheat.TrackDiff.PlayTracks)
	}
}
