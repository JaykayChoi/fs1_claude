package wguild

// go <-> localbackend guild PARITY test. It reads the shared, CMS-independent fixture
// (../../genv/testdata/guild_validation_parity.json — the SAME file the localbackend
// RunLocalGuildTests TestGuildParityFixture reads) and drives the fixture's SYNTHETIC
// GuildLevel/GuildEmblem tables through the REAL go production logic:
//   (a) exp -> wguild.CalcLevel level,
//   (b) that level's caps -> wguild.MaxMembers / MaxVices / MaxStorageSlots,
//   (c) emblem_no -> exists? (the handler's `cms.GuildEmblem[no]` map lookup).
// The fixture's expect* columns are HAND-DERIVED from the algorithm and NEVER emitted by
// the impl — both runtimes must independently reproduce them, so a match proves the two
// runtimes agree on every boundary (exp 0 / exact threshold / threshold-1 / above-max;
// emblem 1 / mid / top / top+1 / 0). The fixture SEEDS the cms guild tables (like the trade
// parity test seeds cms.Port/Goods) so no CSV load is needed and a CMS data change cannot
// silently invalidate the fixture.

import (
	"encoding/json"
	"os"
	"path/filepath"
	"runtime"
	"testing"

	"fs1/cms"
)

type fGuildParityLevel struct {
	No               int32 `json:"no"`
	RequiredTotalExp int32 `json:"requiredTotalExp"`
	MaxMembers       int32 `json:"maxMembers"`
	MaxVices         int32 `json:"maxVices"`
	MaxStorageSlots  int32 `json:"maxStorageSlots"`
}

type fGuildParityLevelCase struct {
	Name                  string `json:"name"`
	Exp                   int64  `json:"exp"`
	ExpectLevel           int32  `json:"expectLevel"`
	ExpectMaxMembers      int32  `json:"expectMaxMembers"`
	ExpectMaxVices        int32  `json:"expectMaxVices"`
	ExpectMaxStorageSlots int32  `json:"expectMaxStorageSlots"`
}

type fGuildParityEmblemCase struct {
	Name         string `json:"name"`
	EmblemNo     int32  `json:"emblemNo"`
	ExpectExists bool   `json:"expectExists"`
}

type fGuildParityFile struct {
	Levels      []fGuildParityLevel      `json:"levels"`
	LevelCases  []fGuildParityLevelCase  `json:"levelCases"`
	EmblemCount int32                    `json:"emblemCount"`
	EmblemCases []fGuildParityEmblemCase `json:"emblemCases"`
}

func guildParityFixturePath(t *testing.T) string {
	t.Helper()
	_, thisFile, _, ok := runtime.Caller(0)
	if !ok {
		t.Fatal("runtime.Caller(0) failed — cannot resolve fixture path")
	}
	// This test lives in lobbyd/world/wguild; the shared fixture is committed under
	// lobbyd/genv/testdata (where the trade parity fixture lives). The localbackend twin
	// reads the EXACT same file, which is what proves the two runtimes agree.
	return filepath.Join(
		filepath.Dir(thisFile), "..", "..", "genv", "testdata", "guild_validation_parity.json")
}

// TestGuildParityFixture seeds the fixture's synthetic GuildLevel/GuildEmblem tables into
// the cms package globals, then asserts the REAL exported wguild helpers + the handler's
// emblem-existence map lookup reproduce every fixture row. The globals are restored on exit
// so no other wguild test is affected.
func TestGuildParityFixture(t *testing.T) {
	raw, err := os.ReadFile(guildParityFixturePath(t))
	if err != nil {
		t.Fatalf("read guild parity fixture: %v", err)
	}
	var file fGuildParityFile
	if err := json.Unmarshal(raw, &file); err != nil {
		t.Fatalf("parse guild parity fixture: %v", err)
	}
	if len(file.Levels) == 0 || len(file.LevelCases) == 0 || len(file.EmblemCases) == 0 {
		t.Fatal("guild parity fixture is missing levels / levelCases / emblemCases")
	}

	restore := seedGuildParityCms(t, file)
	defer restore()

	for _, tc := range file.LevelCases {
		t.Run("level/"+tc.Name, func(t *testing.T) {
			// (a) exp -> derived level.
			if got := CalcLevel(tc.Exp); got != tc.ExpectLevel {
				t.Fatalf("CalcLevel(%d) = %d, want %d", tc.Exp, got, tc.ExpectLevel)
			}
			// (b) that level's caps (LevelRow(CalcLevel(exp)) accessors).
			if got := MaxMembers(tc.ExpectLevel); got != tc.ExpectMaxMembers {
				t.Fatalf("MaxMembers(level=%d) = %d, want %d", tc.ExpectLevel, got, tc.ExpectMaxMembers)
			}
			if got := MaxVices(tc.ExpectLevel); got != tc.ExpectMaxVices {
				t.Fatalf("MaxVices(level=%d) = %d, want %d", tc.ExpectLevel, got, tc.ExpectMaxVices)
			}
			if got := MaxStorageSlots(tc.ExpectLevel); got != tc.ExpectMaxStorageSlots {
				t.Fatalf("MaxStorageSlots(level=%d) = %d, want %d",
					tc.ExpectLevel, got, tc.ExpectMaxStorageSlots)
			}
		})
	}

	for _, tc := range file.EmblemCases {
		t.Run("emblem/"+tc.Name, func(t *testing.T) {
			// (c) emblem existence — the SAME map lookup handleSetEmblem uses.
			_, exists := cms.GuildEmblem[cms.FGuildEmblemNo(tc.EmblemNo)]
			if exists != tc.ExpectExists {
				t.Fatalf("emblem %d exists = %v, want %v", tc.EmblemNo, exists, tc.ExpectExists)
			}
		})
	}
}

// seedGuildParityCms installs the fixture's synthetic GuildLevel rows (both the ordered
// GuildLevelArr CalcLevel scans AND the GuildLevel map the cap accessors index) plus the
// 1..emblemCount GuildEmblem rows, and returns a restore func that puts the originals back.
func seedGuildParityCms(t *testing.T, file fGuildParityFile) (restore func()) {
	t.Helper()
	origArr := cms.GuildLevelArr
	origLevel := cms.GuildLevel
	origEmblem := cms.GuildEmblem

	arr := make(cms.FGuildLevelArr, 0, len(file.Levels))
	levelMap := make(cms.FGuildLevelTable, len(file.Levels))
	for _, l := range file.Levels {
		row := &cms.FGuildLevelRow{
			No:               cms.FGuildLevelNo(l.No),
			RequiredTotalExp: l.RequiredTotalExp,
			MaxMembers:       l.MaxMembers,
			MaxVices:         l.MaxVices,
			MaxStorageSlots:  l.MaxStorageSlots,
		}
		arr = append(arr, row)
		levelMap[row.No] = row
	}
	emblemMap := make(cms.FGuildEmblemTable, file.EmblemCount)
	for no := int32(1); no <= file.EmblemCount; no++ {
		emblemMap[cms.FGuildEmblemNo(no)] = &cms.FGuildEmblemRow{No: cms.FGuildEmblemNo(no)}
	}

	cms.GuildLevelArr = arr
	cms.GuildLevel = levelMap
	cms.GuildEmblem = emblemMap

	return func() {
		cms.GuildLevelArr = origArr
		cms.GuildLevel = origLevel
		cms.GuildEmblem = origEmblem
	}
}
