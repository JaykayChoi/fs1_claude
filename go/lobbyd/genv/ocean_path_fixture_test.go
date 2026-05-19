package genv

import (
	"encoding/json"
	"math"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"testing"
)

// fixtureFileRelPath is the project-root-relative path of the cross-stack
// fixture JSON. We resolve it from the test file's own location via
// runtime.Caller so the test is robust against the test working directory
// (`go test ./lobbyd/genv` runs in go/lobbyd/genv, not at the repo root).
const fixtureFileRelPath = "../../../.omc/fixtures/ocean_path_fixtures.json"

// fixtureCSharpConstantsRelPath mirrors the fixture data into a hardcoded
// C# constants file the Editor test consumes. Both files MUST be regenerated
// together — the writer mode below handles that. The C# file lives under
// Editor/ so it does not ship in player builds.
const fixtureCSharpConstantsRelPath = "../../../FS1/Assets/Scripts/Editor/Diagnostics/OceanPathFixturesConstants.cs"

// fFixture mirrors the JSON shape. The float64 PathLength uses the same
// wrap-aware Euclidean sum the production code computes; expectedEtaSec
// is the elapsed-10s value (`MoveStart + ceil(PathLength / Speed)` minus
// MoveStart equals `ceil(PathLength / Speed)`; we report the integer-second
// component the wire layer would emit).
type fFixture struct {
	Name                          string  `json:"name"`
	Class                         string  `json:"_class,omitempty"`
	StartX                        int32   `json:"startX"`
	StartY                        int32   `json:"startY"`
	EndX                          int32   `json:"endX"`
	EndY                          int32   `json:"endY"`
	ExpectedWaypointCount         int32   `json:"expectedWaypointCount"`
	ExpectedPathLength            float64 `json:"expectedPathLength"`
	ExpectedEtaSecAtSpeed5Elapsed10 int64 `json:"expectedEtaSecAtSpeed5Elapsed10"`
}

type fFixtureFile struct {
	Comment    string     `json:"_comment,omitempty"`
	Speed      float64    `json:"_speed"`
	ElapsedSec int64      `json:"_elapsedSec"`
	Fixtures   []fFixture `json:"fixtures"`
}

// fixturePath resolves the absolute path from the test file's directory.
// runtime.Caller(0) returns this file's path, and we go three levels up to
// reach the repository root (`.../go/lobbyd/genv/<this file>` →
// `.../`). Working-directory drift across `go test` invocations doesn't
// affect the result.
func fixturePath(t *testing.T, rel string) string {
	t.Helper()
	_, thisFile, _, ok := runtime.Caller(0)
	if !ok {
		t.Fatal("runtime.Caller(0) failed — cannot resolve fixture path")
	}
	return filepath.Clean(filepath.Join(filepath.Dir(thisFile), rel))
}

// TestOceanPathFixtures runs the production OceanPathfinder.FindPath
// against each fixture and either:
//   (a) Writes the computed values back into the JSON when any field is
//       still -1 (writer mode — first run after fixture authoring).
//   (b) Validates the computed values against the recorded ones (validator
//       mode — every subsequent run, also exercised by the C# Editor
//       counterpart against the hardcoded constants).
//
// The cross-stack contract: this test's exact numbers (waypoint count,
// path length, eta-at-10s-elapsed) MUST also be reproduced by the Unity
// OceanPathfinder running the same input. Any drift means client and
// server A* diverged and the eta-diff fallback would over-trigger.
func TestOceanPathFixtures(t *testing.T) {
	tilemap, _ := loadTestTilemap(t)

	jsonPath := fixturePath(t, fixtureFileRelPath)
	data, err := os.ReadFile(jsonPath)
	if err != nil {
		t.Fatalf("read fixture file %s: %v", jsonPath, err)
	}
	var ff fFixtureFile
	if err := json.Unmarshal(data, &ff); err != nil {
		t.Fatalf("unmarshal fixture file: %v", err)
	}
	if ff.Speed == 0 || ff.ElapsedSec == 0 {
		t.Fatalf("fixture meta invalid: speed=%v elapsedSec=%v", ff.Speed, ff.ElapsedSec)
	}
	if len(ff.Fixtures) == 0 {
		t.Fatal("fixture file has zero entries")
	}

	dirty := false
	for i := range ff.Fixtures {
		fx := &ff.Fixtures[i]
		path := OceanPathfinder.FindPath(fx.StartX, fx.StartY, fx.EndX, fx.EndY, tilemap, 20)
		if path == nil {
			t.Fatalf("fixture %q: FindPath returned nil — pick reachable coordinates", fx.Name)
		}
		actualCount := int32(len(path))
		// PathLength runs over (start, *path...) so it includes the
		// start→first-waypoint leg, matching the same `make + start +
		// waypoints` prepend that EtaArrivalUnix performs before calling
		// OceanPathfinder.PathLength in this package. Without this prepend
		// the first leg would be silently dropped — a discrepancy the
		// fixture test would expose.
		full := make([]FVec2, 0, len(path)+1)
		full = append(full, FVec2{X: float64(fx.StartX), Y: float64(fx.StartY)})
		full = append(full, path...)
		actualLen := OceanPathfinder.PathLength(full)
		// eta at elapsed=10s is the absolute Unix-sec arrival timestamp
		// minus the move-start timestamp = `ceil(pathLen / speed)`.
		// This is the integer-second quantity the wire layer reports
		// minus a fixed MoveStart offset, so it's portable across
		// machines (no real clock involved).
		actualEta := int64(math.Ceil(actualLen / ff.Speed))

		needsWrite := fx.ExpectedWaypointCount == -1 ||
			fx.ExpectedPathLength < 0 ||
			fx.ExpectedEtaSecAtSpeed5Elapsed10 < 0
		if needsWrite {
			// Writer mode is opt-in via OCEAN_FIXTURES_UPDATE=1. Without
			// the gate a stray -1 (accidental edit, merge conflict
			// resolution, IDE auto-format) would silently overwrite the
			// canonical recorded values on CI and erase the very drift
			// the validator is designed to catch. With the gate, fixture
			// authoring still runs from a developer's local
			// `OCEAN_FIXTURES_UPDATE=1 go test ./lobbyd/genv -run OceanPathFixtures`,
			// and any non-authoring run with a stray -1 fails loudly
			// instead of mutating the fixture file.
			if os.Getenv("OCEAN_FIXTURES_UPDATE") != "1" {
				t.Fatalf("fixture %q has placeholder values (count=%d len=%v eta=%d) but writer mode is gated. Re-run with OCEAN_FIXTURES_UPDATE=1 to record them, or restore the recorded values from git.",
					fx.Name, fx.ExpectedWaypointCount, fx.ExpectedPathLength, fx.ExpectedEtaSecAtSpeed5Elapsed10)
			}
			t.Logf("writer mode: fixture %q filling values count=%d len=%v eta=%d",
				fx.Name, actualCount, actualLen, actualEta)
			fx.ExpectedWaypointCount = actualCount
			fx.ExpectedPathLength = actualLen
			fx.ExpectedEtaSecAtSpeed5Elapsed10 = actualEta
			dirty = true
			continue
		}

		// Validator mode: assert against recorded values. Path length
		// is float-valued; tolerate 0.01 tile of float arithmetic
		// rounding (sqrt of integer squared sums is essentially exact
		// at our magnitudes).
		if actualCount != fx.ExpectedWaypointCount {
			t.Errorf("fixture %q: waypoint count drift expected %d, got %d",
				fx.Name, fx.ExpectedWaypointCount, actualCount)
		}
		if math.Abs(actualLen-fx.ExpectedPathLength) > 0.01 {
			t.Errorf("fixture %q: path length drift expected %v, got %v",
				fx.Name, fx.ExpectedPathLength, actualLen)
		}
		if actualEta != fx.ExpectedEtaSecAtSpeed5Elapsed10 {
			t.Errorf("fixture %q: eta drift expected %d, got %d",
				fx.Name, fx.ExpectedEtaSecAtSpeed5Elapsed10, actualEta)
		}
	}

	if dirty {
		// Write the JSON back with the computed values. Indent matches
		// the hand-authored shape so diffs are minimal.
		out, err := json.MarshalIndent(ff, "", "  ")
		if err != nil {
			t.Fatalf("marshal updated fixtures: %v", err)
		}
		// Append a trailing newline so the file is POSIX-compliant.
		out = append(out, '\n')
		if err := os.WriteFile(jsonPath, out, 0644); err != nil {
			t.Fatalf("write back fixture file %s: %v", jsonPath, err)
		}
		t.Logf("fixture file updated: %s", jsonPath)
	}

	// Always regenerate the C# constants file so the Unity Editor test
	// has the latest values. Doing this every run (not just on dirty)
	// keeps the two representations in lockstep — the JSON is canonical
	// but the .cs file is what the Unity Editor test compiles against.
	csPath := fixturePath(t, fixtureCSharpConstantsRelPath)
	if err := writeFixturesAsCSharpConstants(csPath, &ff); err != nil {
		t.Fatalf("write C# constants %s: %v", csPath, err)
	}
}

// writeFixturesAsCSharpConstants emits a hardcoded C# Editor file that
// matches the fixture JSON. Editor/-rooted so it is excluded from player
// builds. The format intentionally avoids `using` directives to keep the
// generated file self-contained.
func writeFixturesAsCSharpConstants(csPath string, ff *fFixtureFile) error {
	var b strings.Builder
	b.WriteString("// AUTO-GENERATED by go/lobbyd/genv/ocean_path_fixture_test.go.\n")
	b.WriteString("// Do not edit by hand. Re-run the Go test to regenerate.\n")
	b.WriteString("// Source of truth: .omc/fixtures/ocean_path_fixtures.json\n")
	b.WriteString("namespace FS1.Editor.Diagnostics\n")
	b.WriteString("{\n")
	b.WriteString("    internal readonly struct OceanPathFixture\n")
	b.WriteString("    {\n")
	b.WriteString("        public readonly string Name;\n")
	b.WriteString("        public readonly int StartX;\n")
	b.WriteString("        public readonly int StartY;\n")
	b.WriteString("        public readonly int EndX;\n")
	b.WriteString("        public readonly int EndY;\n")
	b.WriteString("        public readonly int ExpectedWaypointCount;\n")
	b.WriteString("        public readonly float ExpectedPathLength;\n")
	b.WriteString("        public readonly long ExpectedEtaSecAtSpeed5Elapsed10;\n")
	b.WriteString("        public OceanPathFixture(string name, int startX, int startY, int endX, int endY,\n")
	b.WriteString("            int expectedWaypointCount, float expectedPathLength, long expectedEtaSecAtSpeed5Elapsed10)\n")
	b.WriteString("        {\n")
	b.WriteString("            Name = name;\n")
	b.WriteString("            StartX = startX;\n")
	b.WriteString("            StartY = startY;\n")
	b.WriteString("            EndX = endX;\n")
	b.WriteString("            EndY = endY;\n")
	b.WriteString("            ExpectedWaypointCount = expectedWaypointCount;\n")
	b.WriteString("            ExpectedPathLength = expectedPathLength;\n")
	b.WriteString("            ExpectedEtaSecAtSpeed5Elapsed10 = expectedEtaSecAtSpeed5Elapsed10;\n")
	b.WriteString("        }\n")
	b.WriteString("    }\n")
	b.WriteString("\n")
	b.WriteString("    internal static class OceanPathFixturesConstants\n")
	b.WriteString("    {\n")
	// Emit speed/elapsed meta as inline constants so the Editor test
	// doesn't need to re-parse them.
	b.WriteString("        public const float Speed = ")
	writeFloat(&b, ff.Speed)
	b.WriteString("f;\n")
	b.WriteString("        public const long ElapsedSec = ")
	writeLong(&b, ff.ElapsedSec)
	b.WriteString(";\n")
	b.WriteString("\n")
	b.WriteString("        public static readonly OceanPathFixture[] All = new OceanPathFixture[]\n")
	b.WriteString("        {\n")
	for _, fx := range ff.Fixtures {
		b.WriteString("            new OceanPathFixture(")
		b.WriteString("\"")
		b.WriteString(escapeCSharp(fx.Name))
		b.WriteString("\", ")
		writeInt32(&b, fx.StartX)
		b.WriteString(", ")
		writeInt32(&b, fx.StartY)
		b.WriteString(", ")
		writeInt32(&b, fx.EndX)
		b.WriteString(", ")
		writeInt32(&b, fx.EndY)
		b.WriteString(", ")
		writeInt32(&b, fx.ExpectedWaypointCount)
		b.WriteString(", ")
		writeFloat(&b, fx.ExpectedPathLength)
		b.WriteString("f, ")
		writeLong(&b, fx.ExpectedEtaSecAtSpeed5Elapsed10)
		b.WriteString("L),\n")
	}
	b.WriteString("        };\n")
	b.WriteString("    }\n")
	b.WriteString("}\n")
	return os.WriteFile(csPath, []byte(b.String()), 0644)
}

func escapeCSharp(s string) string {
	return strings.ReplaceAll(s, "\"", "\\\"")
}

func writeInt32(b *strings.Builder, v int32) {
	b.WriteString(int32ToStr(v))
}

func writeLong(b *strings.Builder, v int64) {
	b.WriteString(int64ToStr(v))
}

func writeFloat(b *strings.Builder, v float64) {
	// Trim trailing zeros for readability but keep enough precision so
	// the C# float literal matches the Go float64 within the 0.01
	// tolerance the validator uses.
	b.WriteString(strings.TrimRight(strings.TrimRight(
		formatFloat(v, 6), "0"), "."))
}

func formatFloat(v float64, prec int) string {
	return jsonFloat(v, prec)
}

func jsonFloat(v float64, prec int) string {
	// Use strconv.FormatFloat indirectly via fmt-style %.*f to keep the
	// dependency surface tiny. strconv is already imported via JSON; the
	// extra helper here is for the fixed-precision style we want.
	out := make([]byte, 0, 16)
	// Manual formatting to avoid a fmt import drag (the file already has
	// strconv via JSON's import-chain).
	out = appendFloat(out, v, prec)
	return string(out)
}

// appendFloat formats v with `prec` fractional digits. Pre-allocated so
// the helper is allocation-free for typical magnitudes.
func appendFloat(dst []byte, v float64, prec int) []byte {
	// math.Round + integer arithmetic is sufficient for our precision range.
	if v < 0 {
		dst = append(dst, '-')
		v = -v
	}
	mult := math.Pow(10, float64(prec))
	scaled := math.Round(v * mult)
	intPart := int64(scaled / mult)
	fracPart := int64(scaled - float64(intPart)*mult)
	dst = appendInt(dst, intPart)
	if prec > 0 {
		dst = append(dst, '.')
		// Pad fractional with leading zeros to `prec` digits.
		fracStr := int64ToStr(fracPart)
		for i := 0; i < prec-len(fracStr); i++ {
			dst = append(dst, '0')
		}
		dst = append(dst, fracStr...)
	}
	return dst
}

func appendInt(dst []byte, v int64) []byte {
	return append(dst, int64ToStr(v)...)
}

func int32ToStr(v int32) string {
	return int64ToStr(int64(v))
}

func int64ToStr(v int64) string {
	if v == 0 {
		return "0"
	}
	neg := v < 0
	if neg {
		v = -v
	}
	var buf [20]byte
	i := len(buf)
	for v > 0 {
		i--
		buf[i] = byte('0' + v%10)
		v /= 10
	}
	if neg {
		i--
		buf[i] = '-'
	}
	return string(buf[i:])
}
