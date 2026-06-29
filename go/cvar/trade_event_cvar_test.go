package cvar

// Verifies the phase-5 Schedule.TradeEvent block parses from BOTH shipped cvar files with the
// locked values (occurProbBp/retainProbBp + the four event bands + Glut.ImpactMultBp + the
// Shortage/Glut buyableMultBp 구매가능수량 배수). Guards against a yaml-tag typo or a value drift
// between default_cvar.yml and kr_live_cvar.yml.

import (
	"os"
	"path/filepath"
	"testing"

	"gopkg.in/yaml.v3"
)

func TestTradeEventCvarParses(t *testing.T) {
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
			te := cfg.TradePricePercent.Schedule.TradeEvent
			if te.OccurProbBp != 10 {
				t.Fatalf("%s occurProbBp: want 10, got %d", name, te.OccurProbBp)
			}
			if te.RetainProbBp != 8000 {
				t.Fatalf("%s retainProbBp: want 8000, got %d", name, te.RetainProbBp)
			}
			bands := []struct {
				label string
				lower int
				upper int
				gotLo int
				gotHi int
			}{
				{"soar", 130, 200, te.Soar.Lower, te.Soar.Upper},
				{"slump", 50, 80, te.Slump.Lower, te.Slump.Upper},
				{"shortage", 110, 180, te.Shortage.Lower, te.Shortage.Upper},
				{"glut", 60, 90, te.Glut.Lower, te.Glut.Upper},
			}
			for _, b := range bands {
				if b.gotLo != b.lower || b.gotHi != b.upper {
					t.Fatalf("%s %s band: want [%d,%d], got [%d,%d]", name, b.label, b.lower, b.upper, b.gotLo, b.gotHi)
				}
			}
			if te.Glut.ImpactMultBp != 20000 {
				t.Fatalf("%s glut.impactMultBp: want 20000, got %d", name, te.Glut.ImpactMultBp)
			}
			// buyableCount 배수: 품귀 ×0.3(3000), 과잉 ×2.0(20000) — in-market 구매가능수량 stock 에 곱하는 bp.
			if te.Shortage.BuyableMultBp != 3000 {
				t.Fatalf("%s shortage.buyableMultBp: want 3000, got %d", name, te.Shortage.BuyableMultBp)
			}
			if te.Glut.BuyableMultBp != 20000 {
				t.Fatalf("%s glut.buyableMultBp: want 20000, got %d", name, te.Glut.BuyableMultBp)
			}
		})
	}
}
