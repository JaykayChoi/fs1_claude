package main

import (
	"fs1/cms"
	"fs1/common/color"
	"testing"
)

func TestCheatItem(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// FS1: cms.ItemNoMonCore 미구현 → cms.ItemNoGold 사용
	countBefore := k.CountItem(cms.ItemNoGold)

	k.CheatItem(cms.ItemNoGold, 123)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	countAfter := k.CountItem(cms.ItemNoGold)
	if countAfter != countBefore+123 {
		t.Fatalf(color.Red("cheat/item inc unexpected: %v"), k.GetLastErr())
	}

	countBefore = countAfter

	k.CheatItem(cms.ItemNoGold, -9)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item dec req failed: %v"), k.GetLastErr())
	}

	countAfter = k.CountItem(cms.ItemNoGold)
	if countAfter != countBefore-9 {
		t.Fatalf(color.Red("cheat/item dec unexpected: %v"), k.GetLastErr())
	}

}

func TestCheatItemBigAmount(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	testItemNo := cms.ItemArr[0].No
	countBefore := k.CountItem(testItemNo)
	// Fill exactly to the item's MaxAmount cap. The original math.MaxInt64-1000
	// amount relied on the old lenient cap semantics (a single grant could cross
	// MaxAmount); CanIncItemAmount now enforces owned+amount <= max (storage AC1
	// uniqueness fix), so the biggest grantable amount is cap - owned. Still an
	// int64-scale value (9e17 for vault items) — the big-amount round-trip intent
	// (no int32/float truncation through cheat -> DB -> memory) is preserved.
	testAmount := cms.GetItemMaxAmount(cms.Item[testItemNo]) - countBefore

	k.CheatItem(testItemNo, testAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item amount %d failed: %v"), testAmount, k.GetLastErr())
	}

	countAfter := k.CountItem(testItemNo)
	if countAfter != countBefore+testAmount {
		t.Fatalf(color.Red("cheat/item amount unexpected: %v"), k.GetLastErr())
	}
}

