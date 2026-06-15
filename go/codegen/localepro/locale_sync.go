package localepro

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/zapper"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/iancoleman/strcase"
	"gopkg.in/yaml.v3"
)

type fErrorYaml struct {
	Errors []fErrorEntry `yaml:"errors"`
}

type fErrorEntry struct {
	Name string `yaml:"name"`
}

type fSharedEntry struct {
	id    int
	key   string
	lines []string // raw lines for verbatim replay (preserves metadata)
}

type fLocaleEntry struct {
	id    int
	lines []string
}

func Sync() error {
	tablePath := config.GetString("localization.unityTablePath")
	if tablePath == "" {
		return fmt.Errorf("localization.unityTablePath not configured")
	}

	descPath := config.GetString("protocol.descPath")
	if descPath == "" {
		return fmt.Errorf("protocol.descPath not configured")
	}

	codes, err := readErrorCodes(filepath.Join(descPath, "error.yml"))
	if err != nil {
		return fmt.Errorf("read error.yml: %w", err)
	}

	sharedPath := filepath.Join(tablePath, "ServerError Shared Data.asset")
	koPath := filepath.Join(tablePath, "ServerError_ko.asset")
	enPath := filepath.Join(tablePath, "ServerError_en.asset")

	existing, maxID, err := parseSharedEntries(sharedPath)
	if err != nil {
		return fmt.Errorf("parse shared data: %w", err)
	}

	codeSet := make(map[string]bool, len(codes))
	for _, c := range codes {
		codeSet[c] = true
	}
	existingKeys := make(map[string]bool, len(existing))
	for _, e := range existing {
		existingKeys[e.key] = true
	}

	var toAdd []string
	for _, c := range codes {
		if !existingKeys[c] {
			toAdd = append(toAdd, c)
		}
	}
	removedIDs := make(map[int]bool)
	for _, e := range existing {
		if !codeSet[e.key] {
			removedIDs[e.id] = true
		}
	}

	if len(toAdd) == 0 && len(removedIDs) == 0 {
		zapper.Info("ServerError localization already in sync")
		return nil
	}

	zapper.Info("Syncing ServerError localization", "Add", len(toAdd), "Remove", len(removedIDs))

	newEntries := make([]fSharedEntry, 0, len(toAdd))
	nextID := maxID + 1
	for _, key := range toAdd {
		newEntries = append(newEntries, fSharedEntry{id: nextID, key: key})
		nextID++
	}

	if err := updateSharedData(sharedPath, existing, removedIDs, newEntries); err != nil {
		return fmt.Errorf("update shared data: %w", err)
	}

	newIDs := make([]int, 0, len(newEntries))
	for _, e := range newEntries {
		newIDs = append(newIDs, e.id)
	}

	for _, localePath := range []string{koPath, enPath} {
		if err := updateLocaleFile(localePath, removedIDs, newIDs); err != nil {
			return fmt.Errorf("update %s: %w", filepath.Base(localePath), err)
		}
	}

	zapper.Info("ServerError localization sync complete", "Added", len(toAdd), "Removed", len(removedIDs))
	return nil
}

func readErrorCodes(path string) ([]string, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	var schema fErrorYaml
	if err := yaml.Unmarshal(data, &schema); err != nil {
		return nil, err
	}
	var codes []string
	for _, e := range schema.Errors {
		if e.Name == "no_error" {
			continue
		}
		codes = append(codes, strcase.ToCamel(e.Name))
	}
	return codes, nil
}

func parseSharedEntries(path string) (entries []fSharedEntry, maxID int, err error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, 0, err
	}

	// Unity serializes these .asset files with CRLF on Windows. Normalize to LF so the
	// exact line-marker comparisons here and in updateSharedData/updateLocaleFile match
	// (a trailing "\r" otherwise makes `line == "  m_Entries:"` silently fail, so the
	// sync reports "Add: N" but writes the file back unchanged).
	lines := strings.Split(strings.ReplaceAll(string(data), "\r\n", "\n"), "\n")
	inEntries := false
	var cur *fSharedEntry

	flush := func() {
		if cur != nil {
			entries = append(entries, *cur)
			if cur.id > maxID {
				maxID = cur.id
			}
			cur = nil
		}
	}

	for _, line := range lines {
		if line == "  m_Entries:" {
			inEntries = true
			continue
		}
		if !inEntries {
			continue
		}
		// 2-space indented non-entry line marks end of entries section
		if len(line) >= 3 && line[0] == ' ' && line[1] == ' ' && line[2] != '-' && line[2] != ' ' {
			flush()
			break
		}
		if after, ok := strings.CutPrefix(line, "  - m_Id: "); ok {
			flush()
			id, parseErr := strconv.Atoi(strings.TrimSpace(after))
			if parseErr != nil {
				return nil, 0, fmt.Errorf("invalid m_Id %q: %w", after, parseErr)
			}
			cur = &fSharedEntry{id: id, lines: []string{line}}
		} else if cur != nil {
			if after, ok := strings.CutPrefix(line, "    m_Key: "); ok {
				cur.key = strings.TrimSpace(after)
			}
			cur.lines = append(cur.lines, line)
		}
	}
	flush()

	return entries, maxID, nil
}

func isAssetEntryLine(line string) bool {
	return strings.HasPrefix(line, "  - ") || strings.HasPrefix(line, "    ")
}

func updateSharedData(path string, existing []fSharedEntry, removedIDs map[int]bool, newEntries []fSharedEntry) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}

	// Normalize CRLF→LF for line-marker matching. On write, if the input held ANY CRLF the
	// whole file is re-emitted with uniform CRLF (Unity writes uniform EOLs, so this is exact
	// for these assets; a hypothetical mixed-EOL input would be normalized to CRLF, not
	// per-line preserved). See parseSharedEntries.
	crlf := strings.Contains(string(data), "\r\n")
	lines := strings.Split(strings.ReplaceAll(string(data), "\r\n", "\n"), "\n")
	var out []string
	processed := false

	for i := 0; i < len(lines); {
		if !processed && lines[i] == "  m_Entries:" {
			out = append(out, lines[i])
			i++
			for i < len(lines) && isAssetEntryLine(lines[i]) {
				i++
			}
			// Replay existing entries verbatim to preserve any metadata
			for _, e := range existing {
				if !removedIDs[e.id] {
					out = append(out, e.lines...)
				}
			}
			// New entries use the standard template (no metadata to preserve)
			for _, e := range newEntries {
				out = append(out, fmt.Sprintf("  - m_Id: %d", e.id))
				out = append(out, fmt.Sprintf("    m_Key: %s", e.key))
				out = append(out, "    m_Metadata:")
				out = append(out, "      m_Items: []")
			}
			processed = true
			continue
		}
		out = append(out, lines[i])
		i++
	}

	// Fail loud if the section marker was never matched (malformed/unexpected asset): the
	// loop would otherwise copy every line verbatim and write the file unchanged while
	// Sync() already logged "Add: N" — the exact silent no-op the CRLF normalization above
	// fixes. Surfacing it as an error stops a "success but nothing synced" outcome.
	if !processed {
		return fmt.Errorf("m_Entries marker not found in %s (nothing synced)", path)
	}

	result := strings.Join(out, "\n")
	if crlf {
		result = strings.ReplaceAll(result, "\n", "\r\n")
	}
	return os.WriteFile(path, []byte(result), 0644)
}

func updateLocaleFile(path string, removedIDs map[int]bool, newIDs []int) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}

	// Normalize CRLF→LF for line-marker matching. On write, if the input held ANY CRLF the
	// whole file is re-emitted with uniform CRLF (Unity writes uniform EOLs, so this is exact
	// for these assets; a hypothetical mixed-EOL input would be normalized to CRLF, not
	// per-line preserved). See parseSharedEntries.
	crlf := strings.Contains(string(data), "\r\n")
	lines := strings.Split(strings.ReplaceAll(string(data), "\r\n", "\n"), "\n")

	// First pass: collect existing locale entries to preserve original translated text
	var localeEntries []fLocaleEntry
	var cur *fLocaleEntry
	inTableData := false
	for _, line := range lines {
		if line == "  m_TableData:" {
			inTableData = true
			continue
		}
		if !inTableData {
			continue
		}
		if !isAssetEntryLine(line) {
			if cur != nil {
				localeEntries = append(localeEntries, *cur)
				cur = nil
			}
			break
		}
		if after, ok := strings.CutPrefix(line, "  - m_Id: "); ok {
			if cur != nil {
				localeEntries = append(localeEntries, *cur)
			}
			id, parseErr := strconv.Atoi(strings.TrimSpace(after))
			if parseErr != nil {
				return fmt.Errorf("invalid m_Id %q: %w", after, parseErr)
			}
			cur = &fLocaleEntry{id: id, lines: []string{line}}
		} else if cur != nil {
			cur.lines = append(cur.lines, line)
		}
	}
	if cur != nil {
		localeEntries = append(localeEntries, *cur)
	}

	// Second pass: rebuild file
	var out []string
	processed := false
	for i := 0; i < len(lines); {
		if !processed && lines[i] == "  m_TableData:" {
			out = append(out, lines[i])
			i++
			for i < len(lines) && isAssetEntryLine(lines[i]) {
				i++
			}
			for _, entry := range localeEntries {
				if !removedIDs[entry.id] {
					out = append(out, entry.lines...)
				}
			}
			for _, id := range newIDs {
				out = append(out, fmt.Sprintf("  - m_Id: %d", id))
				out = append(out, "    m_Localized: ")
				out = append(out, "    m_Metadata:")
				out = append(out, "      m_Items: []")
			}
			processed = true
			continue
		}
		out = append(out, lines[i])
		i++
	}

	// Fail loud if the m_TableData marker was never matched (see updateSharedData).
	if !processed {
		return fmt.Errorf("m_TableData marker not found in %s (nothing synced)", path)
	}

	result := strings.Join(out, "\n")
	if crlf {
		result = strings.ReplaceAll(result, "\n", "\r\n")
	}
	return os.WriteFile(path, []byte(result), 0644)
}
