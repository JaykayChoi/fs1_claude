package genv

import (
	"math/rand"

	"fs1/cms"
)

// EPortDirty tells the caller (route layer) what kind of rdb persistence a
// RefreshInnCrews call requires. genv (L1) cannot import wdb (L2), so the inn
// generator mutates only the in-memory map and reports the needed write; the
// route persists it BEFORE responding (rdb-sync-before-return).
type EPortDirty int

const (
	PortDirtyNone   EPortDirty = iota // nothing changed, no persistence needed
	PortDirtyInsert                   // a new ports row must be INSERTed
	PortDirtyUpdate                   // an existing ports row's inn must be UPDATEd
)

// FPortData is the in-memory representation of one row in the ports table.
// One entry per port the user has data for; holds that port's inn (여관) snapshot.
type FPortData struct {
	// InnUpdatedSec is the unix-seconds timestamp the inn crew list was last
	// (re)generated. The field name is IDENTICAL to the C# LocalBackend field
	// InnUpdatedSec on purpose (Go↔C# parity). Persisted into the ports
	// inn_updated_dt DATETIME column AS unix seconds (converted at the wdb
	// boundary, like every other _dt column under the loc=Local DSN).
	InnUpdatedSec int64

	// InnCrews holds up to 3 hireable crew_nos for this port's inn, packed into
	// the ports inn_crew_no_1/2/3 columns. May be EMPTY — that is intended: it
	// happens when every region candidate is already owned or is already shown
	// at another still-valid port's inn.
	InnCrews []cms.FCrewNo

	// HiredFlags is a bitmask over the InnCrews slots: bit i set ⇒ InnCrews[i] has been
	// hire-attempted at this port and left the inn — hidden from the client (the crew/port_status
	// owned+flag filter) but still occupying this port for cross-port dedup until the inn resets.
	// Set on BOTH outcomes: a FAILED hire (the crew leaves UN-owned, so the flag is the only thing
	// hiding it) and a SUCCESSFUL hire (redundant there — the now-owned crew is already hidden by
	// the owned-filter — but recorded so the stored row explicitly reflects the removal). Reset to
	// 0 whenever createPortInn regenerates. Persisted in ports.inn_hired_flags; bit i ↔ InnCrews[i]
	// ↔ inn_crew_no_{i+1} because the pack/unpack preserves order.
	HiredFlags int
}

// crewSlot returns the InnCrews index of crewNo, or -1 if it is not in the inn.
func (this *FPortData) crewSlot(crewNo cms.FCrewNo) int {
	for i, c := range this.InnCrews {
		if c == crewNo {
			return i
		}
	}
	return -1
}

// IsCrewConsumed reports whether crewNo's slot carries the failed-hire flag (the crew
// has left the inn). False when the crew is not in the inn.
func (this *FPortData) IsCrewConsumed(crewNo cms.FCrewNo) bool {
	i := this.crewSlot(crewNo)
	return i >= 0 && this.HiredFlags&(1<<uint(i)) != 0
}

// MarkCrewConsumed sets the failed-hire flag for crewNo's slot (no-op if the crew is
// not in the inn). The caller persists the row afterward.
func (this *FPortData) MarkCrewConsumed(crewNo cms.FCrewNo) {
	i := this.crewSlot(crewNo)
	if i >= 0 {
		this.HiredFlags |= 1 << uint(i)
	}
}

// FPortNoMap indexes port data by port_no.
type FPortNoMap map[cms.FPortNo]*FPortData

// FPort is the per-user port collection held in the session store. Loaded in
// full by port/status; its inn snapshots are (re)generated lazily by
// crew/port_status. Mirrors FCrew's role but keyed per port.
type FPort struct {
	ports FPortNoMap
}

// NewPort constructs an empty port collection.
func NewPort() *FPort {
	return &FPort{ports: make(FPortNoMap)}
}

// Set inserts or replaces a port entry in memory. Used by wdb.LoadPorts to
// populate the store from rdb.
func (this *FPort) Set(portNo cms.FPortNo, data *FPortData) {
	this.ports[portNo] = data
}

// Get returns the in-memory port entry (nil if absent). Used by the route to
// read the freshly-refreshed data for persistence + response mapping.
func (this *FPort) Get(portNo cms.FPortNo) *FPortData {
	return this.ports[portNo]
}

// PeekInnCrews is a PURE read of the current inn snapshot — it NEVER mutates the
// ports map. crew/hire validation MUST use this (not RefreshInnCrews) so a hire
// can never trigger an inn regen; otherwise an exactly-at-expiry hire that then
// early-returns (e.g. CodeInsufficientItem) would rebuild the inn in memory but
// never persist it, diverging memory from rdb until the next port/status.
// Returns the current crews, the snapshot time, and whether an entry exists AND
// is still within the reset cycle.
func (this *FPort) PeekInnCrews(portNo cms.FPortNo, nowSec int64) (innCrews []cms.FCrewNo, innUpdatedSec int64, valid bool) {
	data := this.ports[portNo]
	if data == nil {
		return nil, 0, false
	}
	return data.InnCrews, data.InnUpdatedSec, innValid(data.InnUpdatedSec, nowSec)
}

// RefreshInnCrews is the MUTATING inn path, used by crew/port_status ONLY:
//   - portNo absent  → createPort (build inn) → (data, PortDirtyInsert)
//   - inn expired    → createPortInn (rebuild in place) → (data, PortDirtyUpdate)
//   - inn still valid → (data, PortDirtyNone)
//
// owned(crewNo) reports whether the user already owns the crew (server: Crew
// store membership; localbackend: LocalCrewModel) so owned crews are filtered out.
// When dirty != PortDirtyNone the CALLER MUST persist the returned data via wdb
// BEFORE responding — no early return may sit between this mutate and that
// persist. ok=false means portNo is not a valid CMS port (caller rejects with a
// typed error instead of dereferencing a nil cms.Port row).
func (this *FPort) RefreshInnCrews(portNo cms.FPortNo, nowSec int64, owned func(cms.FCrewNo) bool) (data *FPortData, dirty EPortDirty, ok bool) {
	row := cms.Port[portNo]
	if row == nil || row.RegionNoRow == nil {
		return nil, PortDirtyNone, false
	}
	existing := this.ports[portNo]
	if existing == nil {
		created := this.createPort(portNo, nowSec, owned)
		return created, PortDirtyInsert, true
	}
	if !innValid(existing.InnUpdatedSec, nowSec) {
		this.createPortInn(portNo, existing, nowSec, owned)
		return existing, PortDirtyUpdate, true
	}
	return existing, PortDirtyNone, true
}

// ForceTutorialInn forces the port's inn to the single tutorial crew (cms.CrewNoTutorial)
// with a ZEROED timestamp (unix start), used while the player is in the tutorial state
// (the route calls this only when the owned crew count == 2). InnUpdatedSec = 0 makes the
// inn read as "expired" the moment the player leaves the tutorial, so the next normal
// crew/port_status regenerates it. Returns whether the row CHANGED so the caller persists
// (a repeat tutorial call is a no-op). HiredFlags cleared (the forced inn never carries
// failed-hire state).
func (this *FPort) ForceTutorialInn(portNo cms.FPortNo) (*FPortData, EPortDirty) {
	tutorial := []cms.FCrewNo{cms.CrewNoTutorial}
	existing := this.ports[portNo]
	if existing == nil {
		data := &FPortData{InnCrews: tutorial, InnUpdatedSec: 0, HiredFlags: 0}
		this.ports[portNo] = data
		return data, PortDirtyInsert
	}
	// Already the tutorial inn (forced earlier this session) → no write needed.
	if existing.InnUpdatedSec == 0 && existing.HiredFlags == 0 &&
		len(existing.InnCrews) == 1 && existing.InnCrews[0] == cms.CrewNoTutorial {
		return existing, PortDirtyNone
	}
	existing.InnCrews = tutorial
	existing.InnUpdatedSec = 0
	existing.HiredFlags = 0
	return existing, PortDirtyUpdate
}

// createPort builds a fresh port entry (currently only its inn data) and stores
// it in the map. Kept separate from createPortInn so non-inn port fields can be
// added here later without touching the inn-generation logic.
func (this *FPort) createPort(portNo cms.FPortNo, nowSec int64, owned func(cms.FCrewNo) bool) *FPortData {
	data := &FPortData{}
	this.ports[portNo] = data
	this.createPortInn(portNo, data, nowSec, owned)
	return data
}

// createPortInn (re)generates the inn crew snapshot for portNo, in place on data:
//  1. pick up to 3 DISTINCT random crew_nos from the port's region candidates
//     (cms.Port[portNo].RegionNoRow.CrewNoRows),
//  2. drop any the user already owns,
//  3. drop any crew_no shown at ANY OTHER still-valid port's inn — the port
//     being regenerated is SKIPPED so the new inn never dedups against its own
//     about-to-be-replaced (stale) crews,
//  4. the remainder (possibly EMPTY — intended) becomes InnCrews, with
//     InnUpdatedSec set to nowSec.
//
// The dedup is set-membership, so the FINAL InnCrews set is independent of Go's
// randomized map iteration order; only step 1's random PICK is RNG-dependent
// (so Go and the C# twin pick different crews from identical inputs — they are
// algorithm-identical, NOT output-identical).
func (this *FPort) createPortInn(portNo cms.FPortNo, data *FPortData, nowSec int64, owned func(cms.FCrewNo) bool) {
	candidates := cms.Port[portNo].RegionNoRow.CrewNoRows

	// 1. up to 3 distinct random picks: shuffle a local copy, take the first 3.
	picks := make([]cms.FCrewNo, 0, len(candidates))
	for _, row := range candidates {
		picks = append(picks, row.No)
	}
	rand.Shuffle(len(picks), func(i, j int) { picks[i], picks[j] = picks[j], picks[i] })
	if len(picks) > 3 {
		picks = picks[:3]
	}

	// 3. exclusion set: crew_nos at any OTHER still-valid port inn. Self (portNo)
	//    is skipped; an EXPIRED other-port inn is skipped (its crews are stale).
	excluded := make(map[cms.FCrewNo]struct{})
	for otherNo, other := range this.ports {
		if otherNo == portNo {
			continue
		}
		if !innValid(other.InnUpdatedSec, nowSec) {
			continue
		}
		for _, c := range other.InnCrews {
			excluded[c] = struct{}{}
		}
	}

	// 2 + 3. keep only crews the user does not own and that are not at another port.
	result := make([]cms.FCrewNo, 0, len(picks))
	for _, c := range picks {
		if owned(c) {
			continue
		}
		if _, dup := excluded[c]; dup {
			continue
		}
		result = append(result, c)
	}

	data.InnCrews = result
	data.InnUpdatedSec = nowSec
	// Fresh inn → no slot has been hire-attempted yet.
	data.HiredFlags = 0
}

// innResetSec is the inn reset cycle in seconds, from the CMS const (hours).
func innResetSec() int64 {
	return int64(cms.CrewPortResetCycleHours) * 3600
}

// innValid reports whether an inn snapshot taken at innUpdatedSec is still
// within the reset cycle at nowSec (strict: an exactly-at-boundary snapshot is
// already expired, matching now >= innUpdatedSec + reset).
func innValid(innUpdatedSec, nowSec int64) bool {
	return nowSec < innUpdatedSec+innResetSec()
}
