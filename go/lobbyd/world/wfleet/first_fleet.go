// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFleetWorld.cs#LocalFleetWorld — change both sides
package wfleet

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"math"
)

// FLEET_PORT_ENTER_MAX_TILES is the maximum rough wrap-aware Euclidean tile
// distance between a fleet's leg-start position and a port marker for that fleet
// to be considered "at" the port (close enough to trade). Flat for all ports.
//
// Client and server positions are the SAME tile coordinates (the 2160-wide ocean
// grid), so "tiles" here are exactly the Euclidean result — no unit conversion.
// 4.0 is a deliberately safe margin over the client's 2.0-tile DOCK gate: the
// server measures leg-start → the raw port marker while the client measured
// live-pos → the dock tile, so the extra ~2 tiles absorb the marker-vs-dock
// offset (land-marker ports like Seville/Santiago) and avoid false-rejecting a
// docked buyer. This is the FINAL entry gate (no TODO). If a rare port's dock
// sits >4 tiles from its marker, bump this single constant.
const FLEET_PORT_ENTER_MAX_TILES = 4.0

// FirstFleet resolves the user's FirstFleet — the fleet keyed by the FIRST CMS
// default-fleet number, NOT array index 0 of the store map.
//
// Resolution: cms.DefaultFleetArr[0].No is the CMS DefaultFleet `No` (a
// cms.FDefaultFleetNo); fleets are keyed in store.Fleet.MapByIdx by that same No
// (auth/defaults.go seeds each fleet with Idx = df.No). So the lookup is
// MapByIdx[DefaultFleetArr[0].No] — never MapByIdx[0] and never "the first map
// entry" (Go map order is random). The real first No is read from CMS and may
// differ from 0.
//
// Returns nil when DefaultFleetArr is empty (no CMS default fleet defined) or the
// fleet row is unseeded for this user; the caller maps nil → CodeInvalidState.
//
// store may be nil-safe-checked by the caller; this assumes a non-nil store with
// a loaded Fleet (callers are behind ValidateStoreComplete).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFleetWorld.cs#TryFirstFleet — change both sides
func FirstFleet(store *genv.FStore) *genv.FFleetItem {
	if store == nil || store.Fleet == nil {
		return nil
	}
	if len(cms.DefaultFleetArr) == 0 {
		return nil
	}
	firstNo := cms.DefaultFleetArr[0].No
	return store.Fleet.MapByIdx[firstNo]
}

// IsFirstFleetDockedAtHomestead answers "is the user's FirstFleet docked at the
// homestead (CMS port No.1)?" — the server-side gate that decides whether a
// facility consume may draw its shortfall from the fleet's 선창 (cargo).
//
// This is a deliberately ROUGH guard and the server is the AUTHORITY for whether
// cargo may actually be consumed. It reuses the exact condition trade/buy applies:
//
//   - stationary: a mid-voyage fleet is never docked. PosX/PosY is the stored
//     leg-START, which equals the live dock position ONLY when parked, so a moving
//     fleet whose leg merely started near the port would otherwise pass the
//     distance gate from anywhere along the leg. "Moving" mirrors wfleet.ToProtoFleet:
//     MoveStartTime is non-zero AND pos != target. (/fleet/arrive snaps pos = target
//     but leaves MoveStartTime set, so a just-arrived fleet reads as stationary.)
//   - distance: RoughPortDistance(PosX/PosY → port marker) within
//     FLEET_PORT_ENTER_MAX_TILES (4.0 tiles, wrap-aware).
//
// The CLIENT and LOCALBACKEND backends use a DIFFERENT, tighter formula (TargetPos vs
// port No.1, squared distance ≤ OceanConstants.HomeRadiusSqTiles): they read
// TargetPos (the frozen leg-start is stale until the /fleet/arrive ACK), so right
// after a fleet arrives home the client may show 선창 while the server briefly still
// rejects this consume — accepted by design (the server is the looser authority).
//
// Returns false when FirstFleet is unseeded or the homestead port row is absent
// from CMS — cargo is simply not counted, leaving today's itemstore-only behavior.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFleetWorld.cs#IsFirstFleetDockedAtHomestead — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): server uses the rough RoughPortDistance <= 4.0 guard; the
// localbackend twin uses the stricter client FleetDockStatus (squared tile dist <= DockRadius²) so it
// agrees with the client's 선창 display. Deliberate — see the client method's PRECISE-TargetPos note.
func IsFirstFleetDockedAtHomestead(store *genv.FStore) bool {
	fleet := FirstFleet(store)
	if fleet == nil {
		return false
	}
	port, ok := cms.Port[cms.PortNoHomestead]
	if !ok {
		return false
	}

	isMoving := !fleet.MoveStartTime.IsZero() &&
		(fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY)
	if isMoving {
		return false
	}

	return RoughPortDistance(fleet, port) <= FLEET_PORT_ENTER_MAX_TILES
}

// IsFleetDockedAtPort reports whether `fleet` is docked at `port` — the shared
// server-side dock gate. Docked = stationary (not mid-voyage) AND within
// FLEET_PORT_ENTER_MAX_TILES of the port marker. This is the exact judgment
// trade/buy applies to gate a purchase, factored out so the ArrivePort tracking
// type (wtrack.GetNonAccumulatingValue) reuses the SAME rule (parity with the buy
// gate). The "moving" test mirrors ToProtoFleet / IsFirstFleetDockedAtHomestead:
// MoveStartTime non-zero AND pos != target (a /fleet/arrive snap leaves pos ==
// target, so a just-arrived fleet reads stationary). A nil fleet or nil port row
// returns false (the ArrivePort case maps FirstFleet==nil → 0 itself).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFleetWorld.cs#IsFleetDockedAtPort — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): server uses rough RoughPortDistance <= 4.0; the localbackend
// twin routes through the stricter client FleetDockStatus dock radius (squared tile dist) — the same
// strict-vs-rough divergence as IsFirstFleetDockedAtHomestead.
func IsFleetDockedAtPort(fleet *genv.FFleetItem, port *cms.FPortRow) bool {
	if fleet == nil || port == nil {
		return false
	}
	isMoving := !fleet.MoveStartTime.IsZero() &&
		(fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY)
	if isMoving {
		return false
	}
	return RoughPortDistance(fleet, port) <= FLEET_PORT_ENTER_MAX_TILES
}

// RoughPortDistance returns the rough wrap-aware Euclidean tile distance from a
// fleet's leg-start position (item.PosX/PosY — the stored leg origin, which at a
// parked/arrived port equals the live dock position because SetFleetArrive snaps
// pos = target) to a port marker (port.PosX/PosY).
//
// X wraps at the ocean grid width (genv.OceanTilemapCols == 2160 cols): the
// shorter of the direct and wrap-around horizontal gaps is used, so a fleet near
// column 0 and a port near column 2159 are ~1 tile apart, not ~2159. Y does not
// wrap. Both axes are in the same tile units on client and server.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalFleetWorld.cs#RoughPortDistance — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin is non-wrap-aware (the cleaned single-
// component localbackend ocean has no horizontal wrap), and it is exposed for grep-fidelity only — the
// localbackend dock gates use the stricter FleetDockStatus, not this scalar.
func RoughPortDistance(fleet *genv.FFleetItem, port *cms.FPortRow) float64 {
	cols := float64(genv.OceanTilemapCols)

	dx := math.Abs(float64(fleet.PosX) - float64(port.PosX))
	if dx > cols/2 {
		dx = cols - dx // wrap-around is the shorter horizontal path
	}
	dy := float64(fleet.PosY) - float64(port.PosY)

	return math.Sqrt(dx*dx + dy*dy)
}
