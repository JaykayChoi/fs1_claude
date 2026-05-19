package genv

import (
	_ "embed"
	"fmt"
)

//go:embed assets/worldTilemap.bin
var gWorldTilemapBytes []byte

const (
	// OceanTilemapCols is the world grid width (X axis, wraps).
	OceanTilemapCols = 2160
	// OceanTilemapRows is the world grid height (Y axis, clamped).
	OceanTilemapRows = 1080
	// LandByteThreshold matches WorldTilemapData.LandByteThreshold (client).
	// Bytes >= this value are land; bytes below are sea.
	LandByteThreshold byte = 50
)

// FOceanTilemap holds the cleaned post-reachability bytemap loaded at boot.
// IsLand returns true for both raw land tiles and inland-water tiles that
// OceanReachability.MarkInlandWaterAsLand has re-classified as land.
type FOceanTilemap struct {
	// cleanedBytes is the bytemap after MarkInlandWaterAsLand.
	cleanedBytes []byte
}

// Load parses the embedded worldTilemap.bin and returns a tilemap ready for
// use. Returns an error if the byte length does not match the expected
// Columns×Rows grid — callers should treat this as a fatal boot error.
func loadOceanTilemap(raw []byte) (*FOceanTilemap, error) {
	expected := OceanTilemapCols * OceanTilemapRows
	if len(raw) != expected {
		return nil, fmt.Errorf("worldTilemap.bin: expected %d bytes, got %d", expected, len(raw))
	}
	return &FOceanTilemap{cleanedBytes: raw}, nil
}

// IsLand returns true when the tile at (x, y) is land (or inland water
// normalised to land by OceanReachability). X wraps, Y is clamped to land.
func (t *FOceanTilemap) IsLand(x, y int32) bool {
	// X-axis wrap (cylinder world).
	x = ((x % OceanTilemapCols) + OceanTilemapCols) % OceanTilemapCols
	if y < 0 || y >= OceanTilemapRows {
		return true
	}
	return t.cleanedBytes[y*OceanTilemapCols+x] >= LandByteThreshold
}

// RawBytes returns a read-only view of the cleaned bytemap. Used by
// OceanReachability and OceanPathfinder; callers must not modify the slice.
func (t *FOceanTilemap) RawBytes() []byte {
	return t.cleanedBytes
}
