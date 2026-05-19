package genv

import "log"

// GOceanTilemap is the server's world tilemap, loaded once at boot.
// Nil until LoadOceanData() succeeds.
var GOceanTilemap *FOceanTilemap

// GOceanReachability is the main-sea reachability bitmask, built once at boot.
// Nil until LoadOceanData() succeeds.
var GOceanReachability *FOceanReachability

// LoadOceanData loads the embedded worldTilemap.bin, applies
// MarkInlandWaterAsLand flood-fill (matching the client), and populates the
// package-level GOceanTilemap and GOceanReachability globals.
//
// This MUST be called during lobbyd startup before any fleet handler runs.
// On failure it calls log.Fatalf — the anti-hack guarantee depends on the
// tilemap being present and valid at all times.
func LoadOceanData() {
	tilemap, err := loadOceanTilemap(gWorldTilemapBytes)
	if err != nil {
		log.Fatalf("[lobbyd] ocean tilemap init failed: %v", err)
	}

	reach, err := buildOceanReachability(tilemap)
	if err != nil {
		log.Fatalf("[lobbyd] ocean reachability init failed: %v", err)
	}

	GOceanTilemap = tilemap
	GOceanReachability = reach
}
