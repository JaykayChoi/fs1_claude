package main

import (
	"testing"
)

// TestMainQuestStatus verifies that a freshly-created account can call the
// mainquest/status endpoint without error.
//
// ReqStatus() (called by prepareDevToPlay via kaiju.go) now includes
// ReqMainQuestStatus() — so a passing prepareDevToPlay is sufficient proof
// that the endpoint is reachable and returns a valid response for a new user.
//
// Cleanup: removeKaijuFromDb deletes the main_quests row (FS1-CLEANUP: main_quests).
func TestMainQuestStatus(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf("prepareDevToPlay: %v", err)
	}
	defer removeKaijuFromDb(k)

	// prepareDevToPlay calls ReqStatus() which includes ReqMainQuestStatus().
	// If that call failed, GetLastErr() would be non-nil and prepareDevToPlay
	// would have returned an error above. This assertion is a belt-and-suspenders
	// check to surface any deferred error accumulation.
	if k.GetLastErr() != nil {
		t.Fatalf("unexpected error after ReqStatus: %v", k.GetLastErr())
	}
}
