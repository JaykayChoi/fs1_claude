package serr

import (
	"fs1/common/zapper"
	"os"
	"testing"
)

func TestMain(m *testing.M) {
	// Get() warns via zapper on an unknown code, which needs zapper globals set.
	zapper.InitForTest()
	os.Exit(m.Run())
}

// TestGet_UnknownCode_PreservesCodeAndDoesNotClose verifies T-11: an out-of-range
// code must keep its own numeric value and resolve to a non-closing toast handle,
// instead of collapsing to the old CodeGeneral (which was HandleClose and dropped
// the player's connection).
func TestGet_UnknownCode_PreservesCodeAndDoesNotClose(t *testing.T) {
	unknown := ECodeType(60000)

	e := Get(unknown)

	if e.Code() != unknown {
		t.Fatalf("expected preserved code %d, got %d", unknown, e.Code())
	}
	if e.handle != HandleToast {
		t.Fatalf("expected HandleToast, got %v", e.handle)
	}
	if got := e.HttpCode(); ShouldClose(got) {
		t.Fatalf("unknown code must not be close-class, got http %d", got)
	}
	if e.Unwrap() == nil {
		t.Fatalf("expected a wrapped error describing the unknown code")
	}
}

// TestInternalErrorCodes_AreToastNotClose verifies the per-operation internal
// failure codes that replaced the old CodeGeneral are non-closing toast handles
// (a transient DB error must no longer force-close / log out the player).
func TestInternalErrorCodes_AreToastNotClose(t *testing.T) {
	for _, code := range []ECodeType{
		CodeFleetLoadFailed, CodeFleetSaveFailed,
		CodeMailSaveFailed, CodeTrackSaveFailed,
		CodeLoginFailed, CodeChatRegisterFailed,
	} {
		e := Get(code)
		if e.handle != HandleToast {
			t.Fatalf("%v must be HandleToast, got %v", code, e.handle)
		}
		if ShouldClose(e.HttpCode()) {
			t.Fatalf("%v must not be close-class, got http %d", code, e.HttpCode())
		}
	}
}

// TestTablesConsistent re-asserts the init() drift invariant from a test so a
// codegen mismatch is caught even outside a running binary.
func TestTablesConsistent(t *testing.T) {
	if int(CodeMax) != len(gErrorList) || int(CodeMax) != len(gStrsCode) {
		t.Fatalf("table drift: CodeMax=%d gErrorList=%d gStrsCode=%d",
			CodeMax, len(gErrorList), len(gStrsCode))
	}
}
