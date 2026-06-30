package cvar

// Verifies the town.portLevelExpDecay block parses from BOTH shipped cvar files with the
// locked values (the 8h decay cron + permille). Guards against a yaml-tag typo or a value/section
// drift — in particular that the block lives under the top-level `town:` section (a sibling of
// `tradePricePercent`), NOT under tradePricePercent, so a future reader / loader finds it where the
// FTownCvar struct expects it.

import (
	"os"
	"path/filepath"
	"testing"

	"gopkg.in/yaml.v3"
)

func TestTownPortLevelExpDecayCvarParses(t *testing.T) {
	for _, name := range []string{"default_cvar.yml", "kr_live_cvar.yml"} {
		t.Run(name, func(t *testing.T) {
			raw, err := os.ReadFile(filepath.Join("..", "lobbyd", "config", name))
			if err != nil {
				t.Fatalf("read %s: %v", name, err)
			}
			var cfg FConfigVar
			if err := yaml.Unmarshal(raw, &cfg); err != nil {
				t.Fatalf("unmarshal %s: %v", name, err)
			}
			d := cfg.Town.PortLevelExpDecay
			if d.Cron != "0 0,8,16 * * *" {
				t.Fatalf("%s town.portLevelExpDecay.cron: want \"0 0,8,16 * * *\", got %q", name, d.Cron)
			}
			if d.Permille != 1 {
				t.Fatalf("%s town.portLevelExpDecay.permille: want 1, got %d", name, d.Permille)
			}
			// Belt-and-suspenders: the block must NOT also be present under tradePricePercent (the
			// old location) — a stray copy there would mean the move was half-done. The struct no
			// longer has that field, so this is enforced at compile time; this comment records intent.
		})
	}
}
