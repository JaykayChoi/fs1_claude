package localepro

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// These tests lock the two behaviors that previously broke silently:
//   1. CRLF-serialized Unity .asset files (the on-disk reality on Windows) must round-trip
//      through updateSharedData / updateLocaleFile — the bug was an exact "== marker" line
//      compare that never matched "  m_Entries:\r", so Sync() logged "Add: N" while writing
//      the file back unchanged.
//   2. A file missing its section marker must FAIL LOUD (the fail-loud guard), not no-op.

// writeTemp writes content to a fresh temp file and returns its path.
func writeTemp(t *testing.T, name, content string) string {
	t.Helper()
	p := filepath.Join(t.TempDir(), name)
	if err := os.WriteFile(p, []byte(content), 0644); err != nil {
		t.Fatalf("writeTemp: %v", err)
	}
	return p
}

// sharedAsset builds a minimal ServerError "Shared Data" asset body with one entry,
// using the given end-of-line sequence.
func sharedAsset(eol string) string {
	lines := []string{
		"MonoBehaviour:",
		"  m_Name: ServerError",
		"  m_Entries:",
		"  - m_Id: 1",
		"    m_Key: General",
		"    m_Metadata:",
		"      m_Items: []",
		"  references:",
		"    version: 2",
		"",
	}
	return strings.Join(lines, eol)
}

// localeAsset builds a minimal locale-table asset body (m_TableData) with one translated entry.
func localeAsset(eol string) string {
	lines := []string{
		"MonoBehaviour:",
		"  m_Name: ServerError_ko",
		"  m_TableData:",
		"  - m_Id: 1",
		`    m_Localized: "안녕"`,
		"    m_Metadata:",
		"      m_Items: []",
		"  references:",
		"    version: 2",
		"",
	}
	return strings.Join(lines, eol)
}

func TestUpdateSharedData_CRLFRoundTripAddsEntryAndPreservesEol(t *testing.T) {
	path := writeTemp(t, "ServerError Shared Data.asset", sharedAsset("\r\n"))

	existing, maxID, err := parseSharedEntries(path)
	if err != nil {
		t.Fatalf("parseSharedEntries: %v", err)
	}
	if len(existing) != 1 || existing[0].key != "General" || maxID != 1 {
		t.Fatalf("parse: got %d entries, key=%q maxID=%d", len(existing), existing[0].key, maxID)
	}

	newEntries := []fSharedEntry{{id: maxID + 1, key: "StorageCapacityExceeded"}}
	if err := updateSharedData(path, existing, map[int]bool{}, newEntries); err != nil {
		t.Fatalf("updateSharedData: %v", err)
	}

	out, _ := os.ReadFile(path)
	s := string(out)
	if !strings.Contains(s, "    m_Key: StorageCapacityExceeded") {
		t.Fatalf("new key not inserted:\n%s", s)
	}
	if !strings.Contains(s, "    m_Key: General") {
		t.Fatal("existing key was dropped")
	}
	if !strings.Contains(s, "\r\n") {
		t.Fatal("CRLF line endings were not preserved on write")
	}
	// The new entry must be parseable on a re-read (the real Sync() idempotency contract).
	again, _, err := parseSharedEntries(path)
	if err != nil {
		t.Fatalf("re-parse: %v", err)
	}
	if len(again) != 2 {
		t.Fatalf("re-parse: expected 2 entries, got %d", len(again))
	}
}

func TestUpdateSharedData_LFInputStaysLF(t *testing.T) {
	path := writeTemp(t, "ServerError Shared Data.asset", sharedAsset("\n"))
	existing, maxID, err := parseSharedEntries(path)
	if err != nil {
		t.Fatalf("parseSharedEntries: %v", err)
	}
	if err := updateSharedData(path, existing, map[int]bool{},
		[]fSharedEntry{{id: maxID + 1, key: "NewKey"}}); err != nil {
		t.Fatalf("updateSharedData: %v", err)
	}
	out, _ := os.ReadFile(path)
	if strings.Contains(string(out), "\r") {
		t.Fatal("LF-only input must not gain CR on write")
	}
	if !strings.Contains(string(out), "    m_Key: NewKey") {
		t.Fatal("new key not inserted for LF file")
	}
}

func TestUpdateSharedData_MissingMarkerFailsLoud(t *testing.T) {
	// No "  m_Entries:" line — the fail-loud guard must error instead of silently no-op-ing.
	path := writeTemp(t, "broken.asset", "MonoBehaviour:\r\n  m_Name: ServerError\r\n  references:\r\n")
	err := updateSharedData(path, nil, map[int]bool{}, []fSharedEntry{{id: 1, key: "X"}})
	if err == nil {
		t.Fatal("expected an error when m_Entries marker is absent, got nil")
	}
	if !strings.Contains(err.Error(), "m_Entries marker not found") {
		t.Fatalf("unexpected error: %v", err)
	}
}

func TestUpdateLocaleFile_CRLFRoundTripAddsEmptyEntry(t *testing.T) {
	path := writeTemp(t, "ServerError_ko.asset", localeAsset("\r\n"))
	if err := updateLocaleFile(path, map[int]bool{}, []int{2}); err != nil {
		t.Fatalf("updateLocaleFile: %v", err)
	}
	out, _ := os.ReadFile(path)
	s := string(out)
	if !strings.Contains(s, "  - m_Id: 2") {
		t.Fatalf("new locale id 2 not inserted:\n%s", s)
	}
	if !strings.Contains(s, `    m_Localized: "안녕"`) {
		t.Fatal("existing translated entry was not preserved")
	}
	if !strings.Contains(s, "\r\n") {
		t.Fatal("CRLF not preserved in locale file")
	}
}

func TestUpdateLocaleFile_MissingMarkerFailsLoud(t *testing.T) {
	path := writeTemp(t, "broken_ko.asset", "MonoBehaviour:\r\n  m_Name: ServerError_ko\r\n")
	err := updateLocaleFile(path, map[int]bool{}, []int{2})
	if err == nil {
		t.Fatal("expected an error when m_TableData marker is absent, got nil")
	}
	if !strings.Contains(err.Error(), "m_TableData marker not found") {
		t.Fatalf("unexpected error: %v", err)
	}
}

// sharedAsset2 / localeAsset2: two-entry fixtures for the removed-id path.
func sharedAsset2(eol string) string {
	lines := []string{
		"MonoBehaviour:", "  m_Name: ServerError", "  m_Entries:",
		"  - m_Id: 1", "    m_Key: General", "    m_Metadata:", "      m_Items: []",
		"  - m_Id: 2", "    m_Key: Panic", "    m_Metadata:", "      m_Items: []",
		"  references:", "    version: 2", "",
	}
	return strings.Join(lines, eol)
}

func localeAsset2(eol string) string {
	lines := []string{
		"MonoBehaviour:", "  m_Name: ServerError_ko", "  m_TableData:",
		"  - m_Id: 1", `    m_Localized: "first"`, "    m_Metadata:", "      m_Items: []",
		"  - m_Id: 2", `    m_Localized: "second"`, "    m_Metadata:", "      m_Items: []",
		"  references:", "    version: 2", "",
	}
	return strings.Join(lines, eol)
}

func TestUpdateSharedData_RemovedIDDropsEntry(t *testing.T) {
	path := writeTemp(t, "ServerError Shared Data.asset", sharedAsset2("\r\n"))
	existing, _, err := parseSharedEntries(path)
	if err != nil {
		t.Fatalf("parseSharedEntries: %v", err)
	}
	if len(existing) != 2 {
		t.Fatalf("expected 2 entries, got %d", len(existing))
	}
	// Remove id 1 (General); add nothing. id 2 (Panic) must survive.
	if err := updateSharedData(path, existing, map[int]bool{1: true}, nil); err != nil {
		t.Fatalf("updateSharedData: %v", err)
	}
	out, _ := os.ReadFile(path)
	s := string(out)
	if strings.Contains(s, "    m_Key: General") {
		t.Fatal("removed entry (General) still present")
	}
	if !strings.Contains(s, "    m_Key: Panic") {
		t.Fatal("surviving entry (Panic) was dropped")
	}
	if !strings.Contains(s, "\r\n") {
		t.Fatal("CRLF not preserved on a removal-only update")
	}
}

func TestUpdateLocaleFile_RemovedIDDropsEntry(t *testing.T) {
	path := writeTemp(t, "ServerError_ko.asset", localeAsset2("\r\n"))
	if err := updateLocaleFile(path, map[int]bool{1: true}, nil); err != nil {
		t.Fatalf("updateLocaleFile: %v", err)
	}
	out, _ := os.ReadFile(path)
	s := string(out)
	if strings.Contains(s, `"first"`) {
		t.Fatal("removed locale entry (id 1) still present")
	}
	if !strings.Contains(s, `"second"`) {
		t.Fatal("surviving locale entry (id 2) was dropped")
	}
}

func TestUpdateSharedData_MixedEOLNormalizedToCRLF(t *testing.T) {
	// A mixed-EOL input (one CRLF among LFs): because the input holds CRLF, the whole file is
	// re-emitted uniformly CRLF (documented normalization, not per-line preservation).
	mixed := strings.Replace(sharedAsset("\n"), "\n", "\r\n", 1)
	if !strings.Contains(mixed, "\r\n") || strings.Count(mixed, "\n") == strings.Count(mixed, "\r\n") {
		t.Fatalf("fixture is not mixed-EOL as intended")
	}
	path := writeTemp(t, "ServerError Shared Data.asset", mixed)

	existing, maxID, err := parseSharedEntries(path)
	if err != nil {
		t.Fatalf("parseSharedEntries: %v", err)
	}
	if err := updateSharedData(path, existing, map[int]bool{},
		[]fSharedEntry{{id: maxID + 1, key: "NewKey"}}); err != nil {
		t.Fatalf("updateSharedData: %v", err)
	}
	out, _ := os.ReadFile(path)
	s := string(out)
	if !strings.Contains(s, "    m_Key: NewKey") {
		t.Fatal("new key not inserted for mixed-EOL input")
	}
	// Uniform CRLF: every \n is part of a \r\n.
	if strings.Count(s, "\n") != strings.Count(s, "\r\n") {
		t.Fatal("mixed-EOL input was not normalized to uniform CRLF on write")
	}
}
