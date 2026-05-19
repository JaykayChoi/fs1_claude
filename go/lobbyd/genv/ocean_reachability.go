package genv

// FOceanReachability holds a bitmask of tiles reachable from the main ocean
// component. It is built once at boot from the cleaned tilemap bytes (after
// MarkInlandWaterAsLand) so that IsReachableMainSea mirrors the client's
// post-cleanup view.
type FOceanReachability struct {
	// reachable[i] is true when tile i belongs to the main ocean component.
	reachable []bool
}

// buildOceanReachability runs a BFS flood-fill identical to the client's
// OceanReachability.MarkInlandWaterAsLand but produces a reachability bitmask
// instead of rewriting the bytemap. It also applies MarkInlandWaterAsLand
// logic to the cleaned bytes stored in tilemap, so that tilemap.IsLand()
// returns true for inland-water tiles after this call.
//
// The four-direction BFS is X-axis wrap-aware (cylinder world).
func buildOceanReachability(tilemap *FOceanTilemap) (*FOceanReachability, error) {
	const cols = OceanTilemapCols
	const rows = OceanTilemapRows
	total := cols * rows

	raw := tilemap.RawBytes()

	// componentId: 0 = unvisited, -1 = land, >0 = ocean component id.
	componentId := make([]int, total)
	componentSize := []int{0} // index 0 unused
	queue := make([]int, 0, 4096)

	dx := [4]int{-1, 1, 0, 0}
	dy := [4]int{0, 0, -1, 1}

	for startIdx := 0; startIdx < total; startIdx++ {
		if componentId[startIdx] != 0 {
			continue
		}
		if raw[startIdx] >= LandByteThreshold {
			componentId[startIdx] = -1
			continue
		}

		id := len(componentSize)
		componentSize = append(componentSize, 0)
		size := 0

		componentId[startIdx] = id
		queue = append(queue[:0], startIdx)

		for len(queue) > 0 {
			cur := queue[0]
			queue = queue[1:]
			size++

			cx := cur % cols
			cy := cur / cols

			for d := 0; d < 4; d++ {
				nx := cx + dx[d]
				if nx < 0 {
					nx += cols
				} else if nx >= cols {
					nx -= cols
				}
				ny := cy + dy[d]
				if ny < 0 || ny >= rows {
					continue
				}
				nIdx := ny*cols + nx
				if componentId[nIdx] != 0 {
					continue
				}
				if raw[nIdx] >= LandByteThreshold {
					componentId[nIdx] = -1
					continue
				}
				componentId[nIdx] = id
				queue = append(queue, nIdx)
			}
		}

		componentSize[id] = size
	}

	// Find the largest ocean component (the main sea).
	largestId := 0
	largestSize := 0
	for id := 1; id < len(componentSize); id++ {
		if componentSize[id] > largestSize {
			largestSize = componentSize[id]
			largestId = id
		}
	}

	// Write MarkInlandWaterAsLand result back into tilemap.cleanedBytes so
	// that tilemap.IsLand() matches the client's post-cleanup view.
	cleaned := tilemap.cleanedBytes
	for i := 0; i < total; i++ {
		if componentId[i] > 0 && componentId[i] != largestId {
			// Inland-water tile: normalise to land threshold.
			cleaned[i] = LandByteThreshold
		}
	}

	// Build reachability bitmask.
	reachable := make([]bool, total)
	for i := 0; i < total; i++ {
		reachable[i] = componentId[i] == largestId
	}

	return &FOceanReachability{reachable: reachable}, nil
}

// IsReachableMainSea returns true when tile (x, y) belongs to the single
// largest connected ocean component. X wraps, out-of-bounds Y returns false.
func (r *FOceanReachability) IsReachableMainSea(x, y int32) bool {
	x = ((x % OceanTilemapCols) + OceanTilemapCols) % OceanTilemapCols
	if y < 0 || y >= OceanTilemapRows {
		return false
	}
	return r.reachable[y*OceanTilemapCols+x]
}
