package main

import (
	"fs1/botm/kaiju"
	"fs1/common/random"
	"testing"
)

func TestItemStatus(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	// Use unique account ID to avoid test pollution
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	// Reap the freshly created dev account from the dev RDB at test end.
	// Without this defer the account/user/nickname/default rows leak: the
	// random dev_account matches no prefix, so neither the integration
	// `it-%` sweep (harness/cleanup.go) nor any later run ever reclaims it.
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// First ItemStatus call — for new account, should succeed
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf("ItemStatus failed: %v", k.GetLastErr())
	}

	inven := k.GetInven()
	if inven == nil {
		t.Fatal("inventory is nil after ItemStatus")
	}
	firstCount := len(inven.MapByItemId)
	t.Logf("ItemStatus: %d items in inventory", firstCount)

	// Second call — idempotency check
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf("second ItemStatus failed: %v", k.GetLastErr())
	}
	secondCount := len(k.GetInven().MapByItemId)
	if secondCount != firstCount {
		t.Fatalf("idempotency failed: first=%d second=%d", firstCount, secondCount)
	}
	t.Logf("Idempotency OK: both calls returned %d items", secondCount)
}
