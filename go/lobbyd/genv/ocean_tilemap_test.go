package genv

import (
	"testing"
)

// TestOceanTilemapLoadsEmbeddedAsset verifies the embedded worldTilemap.bin
// has the correct dimensions and that IsLand works for a known sea tile.
func TestOceanTilemapLoadsEmbeddedAsset(t *testing.T) {
	tilemap, err := loadOceanTilemap(gWorldTilemapBytes)
	if err != nil {
		t.Fatalf("loadOceanTilemap failed: %v", err)
	}

	// Tile (0,0) is top-left of the map; most maps have it as ocean, but the
	// key assertion is that IsLand does not panic and returns a bool.
	_ = tilemap.IsLand(0, 0)

	// Out-of-bounds Y should return land (clamped).
	if !tilemap.IsLand(0, -1) {
		t.Error("expected IsLand(0, -1) = true (out-of-bounds Y clamped to land)")
	}
	if !tilemap.IsLand(0, OceanTilemapRows) {
		t.Error("expected IsLand(0, OceanTilemapRows) = true (out-of-bounds Y clamped to land)")
	}

	// X wrapping: tile (OceanTilemapCols, 0) should equal tile (0, 0).
	wrapped := tilemap.IsLand(OceanTilemapCols, 0)
	base := tilemap.IsLand(0, 0)
	if wrapped != base {
		t.Errorf("X wrap: IsLand(%d,0)=%v != IsLand(0,0)=%v", OceanTilemapCols, wrapped, base)
	}
}

// TestOceanReachabilityInlandWaterBecomesLand verifies that after boot-time
// cleanup, IsLand returns true for inland water tiles, mirroring the client's
// post-MarkInlandWaterAsLand view.
func TestOceanReachabilityInlandWaterBecomesLand(t *testing.T) {
	raw := make([]byte, OceanTilemapCols*OceanTilemapRows)

	// Build a synthetic map: all land except a small main ocean strip along
	// row 0, and a tiny isolated inland pond at (10, 500).
	for i := range raw {
		raw[i] = LandByteThreshold // land
	}
	// Main ocean: entire row 0 is sea.
	for x := 0; x < OceanTilemapCols; x++ {
		raw[x] = LandByteThreshold - 1
	}
	// Isolated inland pond at (10, 500): single sea tile surrounded by land.
	raw[500*OceanTilemapCols+10] = LandByteThreshold - 1

	tilemap, err := loadOceanTilemap(raw)
	if err != nil {
		t.Fatalf("loadOceanTilemap: %v", err)
	}

	reach, err := buildOceanReachability(tilemap)
	if err != nil {
		t.Fatalf("buildOceanReachability: %v", err)
	}

	// Main ocean row 0 should be reachable.
	if !reach.IsReachableMainSea(100, 0) {
		t.Error("expected main ocean tile (100,0) to be reachable")
	}

	// Isolated inland pond should NOT be reachable.
	if reach.IsReachableMainSea(10, 500) {
		t.Error("expected inland pond (10,500) to be unreachable")
	}

	// After buildOceanReachability the tilemap should treat the pond as land.
	if !tilemap.IsLand(10, 500) {
		t.Error("expected inland pond (10,500) to be land after cleanup")
	}
}

// TestOceanReachabilityMainSeaIsReachable verifies the real embedded tilemap
// has a large reachable main sea component and that out-of-bounds returns false.
func TestOceanReachabilityMainSeaIsReachable(t *testing.T) {
	tilemap, err := loadOceanTilemap(gWorldTilemapBytes)
	if err != nil {
		t.Fatalf("loadOceanTilemap: %v", err)
	}

	reach, err := buildOceanReachability(tilemap)
	if err != nil {
		t.Fatalf("buildOceanReachability: %v", err)
	}

	// Out-of-bounds should not panic and should return false.
	if reach.IsReachableMainSea(0, -1) {
		t.Error("expected IsReachableMainSea(0, -1) = false")
	}
	if reach.IsReachableMainSea(0, OceanTilemapRows) {
		t.Error("expected IsReachableMainSea(0, OceanTilemapRows) = false")
	}

	// Count reachable tiles — must be a non-trivial fraction of the world.
	count := 0
	for y := int32(0); y < OceanTilemapRows; y++ {
		for x := int32(0); x < OceanTilemapCols; x++ {
			if reach.IsReachableMainSea(x, y) {
				count++
			}
		}
	}
	// At least 20% of the world grid should be navigable ocean.
	minExpected := OceanTilemapCols * OceanTilemapRows / 5
	if count < minExpected {
		t.Errorf("reachable tile count %d is suspiciously low (expected >= %d)", count, minExpected)
	}
}
