package main

import (
	"encoding/csv"
	"flag"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"log"
	"math"
	"os"
	"sort"
	"time"
)

func main() {
	cmsPath := flag.String("cms", "", "CMS data directory (empty = cms.Init default)")
	outDir := flag.String("out", "../../reference", "output directory for CSV files")
	flag.Parse()

	// Load CMS port data and ocean tilemap.
	if err := cms.Init(*cmsPath, ""); err != nil {
		log.Fatalf("cms.Init failed: %v", err)
	}
	genv.LoadOceanData()

	// Sort ports by No for consistent row/column ordering.
	ports := make([]*cms.FPortRow, len(cms.PortArr))
	copy(ports, cms.PortArr)
	sort.Slice(ports, func(i, j int) bool {
		return ports[i].No < ports[j].No
	})

	if err := os.MkdirAll(*outDir, 0755); err != nil {
		log.Fatalf("cannot create output dir %s: %v", *outDir, err)
	}

	writeEuclideanCSV(ports, *outDir)
	writePathfindingCSV(ports, *outDir)
}

// wrapEuclidean computes straight-line distance between two tile
// coordinates on a cylindrical world (X wraps at OceanTilemapCols=2160,
// Y does not wrap).
func wrapEuclidean(ax, ay, bx, by int32) float64 {
	dx := int32(math.Abs(float64(bx - ax)))
	if dx > genv.OceanTilemapCols/2 {
		dx = genv.OceanTilemapCols - dx
	}
	dy := by - ay
	return math.Sqrt(float64(int64(dx)*int64(dx) + int64(dy)*int64(dy)))
}

func writeEuclideanCSV(ports []*cms.FPortRow, outDir string) {
	start := time.Now()
	path := outDir + "/port_distance_euclidean.csv"

	f, err := os.Create(path)
	if err != nil {
		log.Fatalf("cannot create %s: %v", path, err)
	}
	defer f.Close()

	w := csv.NewWriter(f)
	defer w.Flush()

	// Header row: empty cell + port numbers.
	header := make([]string, len(ports)+1)
	header[0] = ""
	for i, p := range ports {
		header[i+1] = fmt.Sprintf("%d", p.No)
	}
	w.Write(header)

	// Distance rows.
	for _, pa := range ports {
		row := make([]string, len(ports)+1)
		row[0] = fmt.Sprintf("%d", pa.No)
		for j, pb := range ports {
			if pa.No == pb.No {
				row[j+1] = "0.000"
			} else {
				d := wrapEuclidean(pa.PosX, pa.PosY, pb.PosX, pb.PosY)
				row[j+1] = fmt.Sprintf("%.3f", d)
			}
		}
		w.Write(row)
	}

	log.Printf("Euclidean CSV written to %s (%v)", path, time.Since(start))
}

// snappedPort holds a port's navigable sea-tile coordinates. The game
// snaps both endpoints to the nearest navigable tile before pathfinding
// (matching OceanScene behaviour), so ports whose CMS centre sits on
// land still produce valid routes.
type snappedPort struct {
	No      cms.FPortNo
	X, Y    int32 // snapped navigable coords
	Snapped bool  // false = no navigable tile within radius
}

func snapPorts(ports []*cms.FPortRow, tilemap *genv.FOceanTilemap) []snappedPort {
	result := make([]snappedPort, len(ports))
	for i, p := range ports {
		// SnapRadius was a per-port CMS column, removed during the DockRadius
		// const migration; every port now uses the standard navigable-snap radius
		// (the cleaned world is a single navigable component, so one value fits all).
		snapRadius := genv.NavigableTileSnapToOceanSearchRadius
		sx, sy, ok := genv.OceanPathfinder.TrySnapToNavigable(
			p.PosX, p.PosY, snapRadius, tilemap,
		)
		result[i] = snappedPort{No: p.No, X: sx, Y: sy, Snapped: ok}
		if !ok {
			log.Printf("WARNING: Port %d (%d,%d) has no navigable tile within radius %d",
				p.No, p.PosX, p.PosY, snapRadius)
		}
	}
	return result
}

func writePathfindingCSV(ports []*cms.FPortRow, outDir string) {
	start := time.Now()
	path := outDir + "/port_distance_pathfinding.csv"
	tilemap := genv.GOceanTilemap
	n := len(ports)

	// Pre-snap all ports to their nearest navigable sea tile. FindPath
	// only snaps the goal internally — without pre-snapping the start,
	// any port on land fails pathfinding entirely.
	snapped := snapPorts(ports, tilemap)

	dist := make([][]float64, n)
	for i := range dist {
		dist[i] = make([]float64, n)
	}

	total := n * n
	done := 0

	for i := range snapped {
		for j := range snapped {
			if i == j {
				dist[i][j] = 0
				done++
				continue
			}

			pa, pb := snapped[i], snapped[j]

			// Either endpoint failed snap → unreachable.
			if !pa.Snapped || !pb.Snapped {
				dist[i][j] = -1
				done++
				continue
			}

			// Both endpoints are on navigable tiles — FindPath will not
			// trigger its internal goal-snap, keeping the result symmetric.
			waypoints := genv.OceanPathfinder.FindPath(
				pa.X, pa.Y,
				pb.X, pb.Y,
				tilemap, 0,
			)

			if waypoints == nil {
				dist[i][j] = -1
			} else {
				// Prepend start tile — reconstructPath excludes the start
				// node, so we add it to get the full path length.
				full := make([]genv.FVec2, 0, len(waypoints)+1)
				full = append(full, genv.FVec2{X: float64(pa.X), Y: float64(pa.Y)})
				full = append(full, waypoints...)
				dist[i][j] = genv.OceanPathfinder.PathLength(full)
			}
			done++
		}

		if (i+1)%10 == 0 || i == n-1 {
			elapsed := time.Since(start)
			log.Printf("Pathfinding progress: %d/%d ports (%d/%d pairs, %v elapsed)",
				i+1, n, done, total, elapsed.Round(time.Second))
		}
	}

	// Write CSV.
	f, err := os.Create(path)
	if err != nil {
		log.Fatalf("cannot create %s: %v", path, err)
	}
	defer f.Close()

	w := csv.NewWriter(f)
	defer w.Flush()

	header := make([]string, n+1)
	header[0] = ""
	for i, p := range ports {
		header[i+1] = fmt.Sprintf("%d", p.No)
	}
	w.Write(header)

	for i, pa := range ports {
		row := make([]string, n+1)
		row[0] = fmt.Sprintf("%d", pa.No)
		for j := range ports {
			if dist[i][j] == -1 {
				row[j+1] = "-1.000"
			} else {
				row[j+1] = fmt.Sprintf("%.3f", dist[i][j])
			}
		}
		w.Write(row)
	}

	log.Printf("Pathfinding CSV written to %s (%v)", path, time.Since(start).Round(time.Second))
}
