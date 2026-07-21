package wguild

import (
	"fs1/cms"
	"strings"
	"testing"
)

// testGuildLevels is a compact 3-level fixture (thresholds 0 / 100 / 300) used to exercise the
// calcLevel core hermetically — no CMS csv load needed.
func testGuildLevels() cms.FGuildLevelArr {
	return cms.FGuildLevelArr{
		{No: 1, RequiredTotalExp: 0, MaxMembers: 30, MaxVices: 2, MaxStorageSlots: 50},
		{No: 2, RequiredTotalExp: 100, MaxMembers: 40, MaxVices: 3, MaxStorageSlots: 60},
		{No: 3, RequiredTotalExp: 300, MaxMembers: 50, MaxVices: 4, MaxStorageSlots: 70},
	}
}

func TestCalcLevel(t *testing.T) {
	rows := testGuildLevels()

	cases := []struct {
		name string
		exp  int64
		want int32
	}{
		{"exp 0 -> level 1", 0, 1},
		{"below first upgrade stays level 1", 99, 1},
		{"exact level-2 threshold -> level 2", 100, 2},
		{"mid-range between L2 and L3 -> level 2", 250, 2},
		{"one below level-3 threshold -> level 2", 299, 2},
		{"exact level-3 threshold -> level 3", 300, 3},
		{"above max defined level clamps at level 3", 10_000_000, 3},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := calcLevel(rows, tc.exp); got != tc.want {
				t.Fatalf("calcLevel(exp=%d) = %d, want %d", tc.exp, got, tc.want)
			}
		})
	}
}

// TestIsValidGuildNotice pins the notice length gate (B1). The cap is a rune count (NOT byte
// count) so multi-byte Korean text is measured the same way as ASCII; an empty notice is valid
// (it clears the notice). This is the exact surface the localbackend twin
// LocalGuildWorld.IsValidGuildNotice must mirror.
func TestIsValidGuildNotice(t *testing.T) {
	max := int(GuildNoticeMaxLength)

	cases := []struct {
		name   string
		notice string
		want   bool
	}{
		{"empty clears -> valid", "", true},
		{"short ascii -> valid", "guild notice", true},
		{"short korean -> valid", "우리 길드 공지입니다", true},
		{"exactly max ascii -> valid", strings.Repeat("a", max), true},
		{"one over max ascii -> invalid", strings.Repeat("a", max+1), false},
		{"exactly max korean -> valid", strings.Repeat("가", max), true},
		{"one over max korean -> invalid", strings.Repeat("가", max+1), false},
		// Rune-not-byte proof: 100 Korean runes are 300 UTF-8 bytes but only 100 runes, so a
		// byte-based cap would wrongly reject this; the rune cap accepts it.
		{"multibyte counted by rune not byte -> valid", strings.Repeat("가", 100), true},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := IsValidGuildNotice(tc.notice); got != tc.want {
				t.Fatalf("IsValidGuildNotice(runes=%d) = %v, want %v",
					len([]rune(tc.notice)), got, tc.want)
			}
		})
	}
}

// TestCalcLevelEdgeCms verifies the empty/single-row CMS safety guarantees.
func TestCalcLevelEdgeCms(t *testing.T) {
	// Empty CMS: never below the level-1 floor, whatever the exp.
	if got := calcLevel(cms.FGuildLevelArr{}, 0); got != 1 {
		t.Fatalf("empty cms, exp 0: got %d, want 1", got)
	}
	if got := calcLevel(cms.FGuildLevelArr{}, 999); got != 1 {
		t.Fatalf("empty cms, exp 999: got %d, want 1", got)
	}

	// Single level-1 row: any non-negative exp resolves to level 1.
	single := cms.FGuildLevelArr{{No: 1, RequiredTotalExp: 0, MaxMembers: 30}}
	if got := calcLevel(single, 0); got != 1 {
		t.Fatalf("single row, exp 0: got %d, want 1", got)
	}
	if got := calcLevel(single, 500); got != 1 {
		t.Fatalf("single row, exp 500: got %d, want 1", got)
	}
}
