// Command serverparity is the CI link-checker for the bidirectional
// `// SERVER-PARITY:` comment-anchor contract between the go lobbyd server and its
// localbackend twin (FS1/Assets/Scripts/Backend/Local).
//
// THE CONTRACT. A go server file and its localbackend twin must change together. Each
// side carries a header anchor naming the other:
//
//	// SERVER-PARITY: <repo-relative-path>#<symbol> — change both sides
//
// The localbackend side points at the go file; the go side points back at the
// localbackend file. This tool greps both trees and asserts every forward anchor has a
// matching reverse anchor — a dangling link (one side renamed/moved/deleted without the
// other) exits non-zero so CI catches the drift the contract exists to prevent.
//
// PAIRING IS FILE-LEVEL. An anchor's `#symbol` is advisory (it tells a human which type
// to look at); the check matches on the FILE paths only. So `A → B` requires `B → A`,
// regardless of the symbols named. This tolerates a go file twinned by more than one
// localbackend file (e.g. witem/item.go ← both LocalItemWorld and CargoCostBlend): that
// go file simply carries one reverse anchor per back-pointer.
//
// INTENTIONAL DIVERGENCE is exempt. A line of the form
//
//	// SERVER-PARITY (INTENTIONAL DIVERGENCE): <reason>
//
// documents a place the two sides DELIBERATELY differ (a user-decided divergence). It
// creates no edge and needs no reverse — it is a standalone marker, not a link.
//
// SCOPE & LIMITS (understand, don't "fix"):
//   - Pairing is FILE-LEVEL, so a forward and its reverse may name different #symbols, and a
//     green run proves the two files are LINKED — NOT that the prose on either side is still
//     accurate. "Green" never means "content-accurate"; a stale comment on one side passes.
//   - Only FS1/Assets/Scripts/Backend/Local and go/lobbyd are scanned. An anchor in a file
//     outside those roots (e.g. a go/cms const a localbackend literal mirrors) is invisible to
//     the scan, so its reverse — if absent — would dangle undetected. Keep anchors inside the
//     two trees, or widen scanRoots.
//   - The DB/Model tier (Local*Database↔wdb/*, Local*Model↔genv/*) is INTENTIONALLY un-anchored
//     (LOCALBACKEND.md); a change isolated to it is guarded by the SQLITE_SCHEMA.md migration
//     grep-gate, not by this checker.
//
// Run from anywhere inside the repo (the root is auto-detected as the nearest ancestor
// holding both `go/` and `FS1/`), or pass -root explicitly:
//
//	go run fs1/cmd/serverparity            # from the go/ module dir
//	go run fs1/cmd/serverparity -root .    # explicit
package main

import (
	"bufio"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
)

// The two trees the contract spans, repo-root-relative. Anchors may live anywhere under
// these roots; the checker scans both.
var scanRoots = []struct {
	dir string
	ext string
}{
	{filepath.FromSlash("FS1/Assets/Scripts/Backend/Local"), ".cs"},
	{filepath.FromSlash("go/lobbyd"), ".go"},
}

// A forward/reverse anchor: `SERVER-PARITY:` NOT followed by `(INTENTIONAL DIVERGENCE)`,
// then the target token `path#symbol` (no spaces — the trailing prose is space-separated
// and ignored).
var anchorRe = regexp.MustCompile(`SERVER-PARITY:\s*(\S+)`)

// A divergence marker — exempt from pairing.
const divergenceMarker = "SERVER-PARITY (INTENTIONAL DIVERGENCE)"

type anchor struct {
	srcFile    string // repo-relative, forward slashes
	targetPath string // repo-relative, forward slashes (#symbol stripped)
	targetRaw  string // the raw path#symbol token, for diagnostics
	line       int
}

func main() {
	root := flag.String("root", "", "repo root (auto-detected if empty)")
	flag.Parse()

	repoRoot, err := resolveRoot(*root)
	if err != nil {
		fmt.Fprintln(os.Stderr, "serverparity:", err)
		os.Exit(2)
	}

	var anchors []anchor
	divergences := 0
	for _, sr := range scanRoots {
		base := filepath.Join(repoRoot, sr.dir)
		if _, err := os.Stat(base); err != nil {
			// A scan root may legitimately be absent in a partial checkout; skip it.
			continue
		}
		err := filepath.Walk(base, func(path string, info os.FileInfo, err error) error {
			if err != nil {
				return err
			}
			if info.IsDir() || !strings.HasSuffix(path, sr.ext) {
				return nil
			}
			fa, fd, err := scanFile(repoRoot, path)
			if err != nil {
				return err
			}
			anchors = append(anchors, fa...)
			divergences += fd
			return nil
		})
		if err != nil {
			fmt.Fprintln(os.Stderr, "serverparity: walk error:", err)
			os.Exit(2)
		}
	}

	// Build the directed file→file edge set and validate.
	type edge struct{ from, to string }
	edges := make(map[edge][]anchor)
	for _, a := range anchors {
		edges[edge{a.srcFile, a.targetPath}] = append(edges[edge{a.srcFile, a.targetPath}], a)
	}

	var problems []string

	// (1) Every anchor's target file must exist.
	for _, a := range anchors {
		if _, err := os.Stat(filepath.Join(repoRoot, filepath.FromSlash(a.targetPath))); err != nil {
			problems = append(problems, fmt.Sprintf(
				"%s:%d → target file does not exist: %s", a.srcFile, a.line, a.targetRaw))
		}
	}

	// (2) Every forward edge A→B must have a reverse edge B→A.
	for e := range edges {
		if e.from == e.to {
			continue // self-anchor; nothing to pair
		}
		if _, ok := edges[edge{e.to, e.from}]; !ok {
			for _, a := range edges[e] {
				problems = append(problems, fmt.Sprintf(
					"%s:%d → %s has NO reverse anchor (expected an anchor in %s pointing back to %s)",
					a.srcFile, a.line, a.targetRaw, e.to, e.from))
			}
		}
	}

	sort.Strings(problems)
	pairs := 0
	for e := range edges {
		if _, ok := edges[edge{e.to, e.from}]; ok && e.from != e.to {
			pairs++
		}
	}
	fmt.Printf("serverparity: %d anchors, %d intentional-divergence markers, %d linked file-pairs\n",
		len(anchors), divergences, pairs/2)

	if len(problems) > 0 {
		fmt.Fprintf(os.Stderr, "\nserverparity: %d dangling SERVER-PARITY link(s):\n", len(problems))
		for _, p := range problems {
			fmt.Fprintln(os.Stderr, "  ✗", p)
		}
		os.Exit(1)
	}
	fmt.Println("serverparity: OK — every anchor is bidirectionally linked.")
}

// scanFile reads one file and returns its anchors + its intentional-divergence count.
func scanFile(repoRoot, path string) ([]anchor, int, error) {
	rel, err := filepath.Rel(repoRoot, path)
	if err != nil {
		return nil, 0, err
	}
	relSlash := filepath.ToSlash(rel)

	f, err := os.Open(path)
	if err != nil {
		return nil, 0, err
	}
	defer f.Close()

	var out []anchor
	divergences := 0
	sc := bufio.NewScanner(f)
	sc.Buffer(make([]byte, 0, 64*1024), 1024*1024)
	lineNo := 0
	for sc.Scan() {
		lineNo++
		line := sc.Text()
		if !strings.Contains(line, "SERVER-PARITY") {
			continue
		}
		if strings.Contains(line, divergenceMarker) {
			divergences++
			continue
		}
		m := anchorRe.FindStringSubmatch(line)
		if m == nil {
			continue
		}
		raw := m[1]
		targetPath := raw
		if before, _, found := strings.Cut(raw, "#"); found {
			targetPath = before
		}
		out = append(out, anchor{
			srcFile:    relSlash,
			targetPath: filepath.ToSlash(targetPath),
			targetRaw:  raw,
			line:       lineNo,
		})
	}
	if err := sc.Err(); err != nil {
		return nil, 0, err
	}
	return out, divergences, nil
}

// resolveRoot returns the repo root: the explicit -root if given, else the nearest
// ancestor of the cwd that holds both a `go/` and an `FS1/` subdirectory.
func resolveRoot(explicit string) (string, error) {
	if explicit != "" {
		abs, err := filepath.Abs(explicit)
		if err != nil {
			return "", err
		}
		return abs, nil
	}
	cwd, err := os.Getwd()
	if err != nil {
		return "", err
	}
	dir := cwd
	for {
		_, goErr := os.Stat(filepath.Join(dir, "go"))
		_, fsErr := os.Stat(filepath.Join(dir, "FS1"))
		if goErr == nil && fsErr == nil {
			return dir, nil
		}
		parent := filepath.Dir(dir)
		if parent == dir {
			return "", fmt.Errorf("could not auto-detect repo root (no ancestor of %s holds both go/ and FS1/); pass -root", cwd)
		}
		dir = parent
	}
}
