package main

import (
	"fs1/common/color"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"testing"
)

// TestExpandTileDbCasGuard — the users.homestead_expansion_count write is a
// compare-and-set: during a dup-login window (kick failure) two live sessions each derive
// next = N+1 from their own in-memory count, and unguarded BOTH sessions' cost spends
// would commit for ONE expansion (the count converges to N+1 either way — the loss is the
// double charge). Driven at the wdb layer (no in-memory store) to hit the guard directly:
// a stale replay of the same transition must fail its batch and roll back.
func TestExpandTileDbCasGuard(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Fresh user: count 0 → 1. The empty diff is fine — the guard under test is on the
	// users row, not the cost content.
	if err := wdb.SaveExpandTile(k.UserId(), 0, 1, genv.NewItemDiff()); err != nil {
		t.Fatalf(color.Red("first expand failed: %v"), err)
	}

	// Stale replay (a second session that also read count 0): the guarded UPDATE matches
	// 0 rows → ModifySingle fails the batch → the whole tx (count bump + cost) rolls back.
	// err == nil here means the double-charge backstop is gone.
	if err := wdb.SaveExpandTile(k.UserId(), 0, 1, genv.NewItemDiff()); err == nil {
		t.Fatal(color.Red("stale expand replay must fail on the count compare-and-set"))
	}

	// The next legitimate expansion (fresh read: 1 → 2) still passes.
	if err := wdb.SaveExpandTile(k.UserId(), 1, 2, genv.NewItemDiff()); err != nil {
		t.Fatalf(color.Red("second expand failed: %v"), err)
	}
}
