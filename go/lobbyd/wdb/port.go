package wdb

import (
	"database/sql"
	"errors"
	"time"

	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
)

// LoadPorts reads every ports row owned by the user and builds a populated
// *genv.FPort. sql.ErrNoRows returns an empty collection (not nil), mirroring
// LoadFacility / LoadFleet.
//
// inn_updated_dt is a DATETIME column but the in-memory + wire representation is
// unix seconds (InnUpdatedSec). It is converted at this wdb boundary
// (dbe.ToTime(&nt).Unix()), exactly like every other _dt column under the
// loc=Local DSN. The three inn_crew_no_1/2/3 columns are unpacked into InnCrews
// skipping zeros: crew_no 0 is the reserved "no crew" sentinel (co.yml), so a
// valid crew is always >= 1 and an all-zero row yields an empty InnCrews (the
// intended empty-inn state).
func LoadPorts(userId cms.FUserId) (*genv.FPort, error) {
	const query string = `
	SELECT port_no, inn_updated_dt, inn_crew_no_1, inn_crew_no_2, inn_crew_no_3, inn_hired_flags
	FROM ports WHERE user_id = ? ORDER BY port_no
	`

	ret := genv.NewPort()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var portNo cms.FPortNo
		var innUpdatedDt sql.NullTime
		var c1, c2, c3 cms.FCrewNo
		var hiredFlags int
		if err := rows.Scan(&portNo, &innUpdatedDt, &c1, &c2, &c3, &hiredFlags); err != nil {
			return nil, err
		}

		data := &genv.FPortData{
			InnUpdatedSec: dbe.ToTime(&innUpdatedDt).Unix(),
			InnCrews:      packedToCrews(c1, c2, c3),
			HiredFlags:    hiredFlags,
		}
		ret.Set(portNo, data)
	}

	return ret, rows.Err()
}

// SavePortInn upserts one ports row's inn snapshot in a single statement. It
// serves BOTH the insert (new port) and update (refresh) paths — the ports PK is
// (user_id, port_no), so ON DUPLICATE KEY UPDATE makes the two identical.
//
// MANDATORY full 3-column write: all three inn_crew_no_1/2/3 columns are written
// on EVERY upsert (0 for absent slots), never a partial column update. InnCrews
// can SHRINK across a refresh (e.g. 3→1 after dedup); a partial write would leave
// a stale crew_no in columns 2/3 and offer a wrong/un-hireable crew.
func SavePortInn(userId cms.FUserId, portNo cms.FPortNo, data *genv.FPortData) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	appendPortInnUpsert(batch, userId, portNo, data)
	return batch.End()
}

// appendPortInnUpsert adds the full-3-column ports upsert to an existing batch.
// Split out so it can ride a larger transaction later if needed; today only
// SavePortInn uses it (ports is touched alone — lock rank 18).
func appendPortInnUpsert(batch dbe.IBatch, userId cms.FUserId, portNo cms.FPortNo, data *genv.FPortData) {
	c1, c2, c3 := crewsToPacked(data.InnCrews)

	builder := dbe.NewInsUpdBuilder("ports", []string{
		"user_id", "port_no", "inn_updated_dt",
		"inn_crew_no_1", "inn_crew_no_2", "inn_crew_no_3", "inn_hired_flags", "updated_dt",
	})
	curTime := timeop.UnixSecNow()
	builder.AddValues(userId, portNo, time.Unix(data.InnUpdatedSec, 0), c1, c2, c3, data.HiredFlags, curTime)
	// Write ALL inn columns on duplicate (full upsert — incl. the hired-flags bitmask).
	builder.AddUpdate("inn_updated_dt = VALUES(inn_updated_dt)")
	builder.AddUpdate("inn_crew_no_1 = VALUES(inn_crew_no_1)")
	builder.AddUpdate("inn_crew_no_2 = VALUES(inn_crew_no_2)")
	builder.AddUpdate("inn_crew_no_3 = VALUES(inn_crew_no_3)")
	builder.AddUpdate("inn_hired_flags = VALUES(inn_hired_flags)")
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)
}

// SaveCrewHire atomically applies a crew hire in ONE transaction, mirroring
// SaveFacilityBuy: the hire-cost item deductions AND the crew grant both ride
// itemDiff (the crew-type IncStack added by the route via witem.IncItemGroupToDiff
// lands in the crews table inside saveInventoryBatch→saveCrewsBatch), the GetItem
// trackDiff rides the same tx, and the crew_unhired_records row is DELETEd last.
//
// DB lock order (strictly ascending): items(8) → crews(12) [both via
// saveInventoryBatch] → main_quests(15) [saveTrackDiffBatch] → crew_unhired_records(17)
// [DELETE] → ports(18) [inn_hired_flags upsert]. The hire cost is itemstore-only (no 선창
// cargo), so fleets(14) is never touched. play_tracks(16) is deferred (FlushDirty) and never
// acquired here, so the subsequence stays valid-ascending.
//
// portInn (when non-nil) is the post-hire ports row to upsert — the hired crew's inn slot
// marked consumed in inn_hired_flags — written in the SAME tx as the grant so the inn removal
// and the ownership commit atomically (a tx throw leaves both untouched). Nil ⇒ no port row.
func SaveCrewHire(userId cms.FUserId,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, crewNo cms.FCrewNo,
	portNo cms.FPortNo, portInn *genv.FPortData) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items + crews (saveInventoryBatch writes items(8) → facilities(11) → crews(12);
	// the crew-type grant rides this and lands in the crews table).
	saveInventoryBatch(userId, itemDiff, batch)

	// main_quests last among writes (lock order 15). Nil-safe no-op when no quest changed.
	saveTrackDiffBatch(userId, trackDiff, batch)

	// crew_unhired_records DELETE (lock order 17). No-op today — nothing writes
	// crew_unhired_records yet, so 0 rows is expected (Modify ignores affected count).
	// TODO hire: 친밀도에 따른 고용 시스템 구현 후 메모리에서도 제거 해야 됨
	batch.Modify("DELETE FROM crew_unhired_records WHERE user_id = ? AND crew_no = ?", userId, crewNo)

	// ports inn_hired_flags upsert (lock order 18, last) — mark the hired crew's inn slot
	// consumed in the SAME tx as the grant.
	if portInn != nil {
		appendPortInnUpsert(batch, userId, portNo, portInn)
	}

	return batch.End()
}

// packedToCrews unpacks the three inn_crew_no columns into a slice, dropping the
// 0 "no crew" sentinels. An all-zero row yields an empty slice.
func packedToCrews(c1, c2, c3 cms.FCrewNo) []cms.FCrewNo {
	crews := make([]cms.FCrewNo, 0, 3)
	for _, c := range [3]cms.FCrewNo{c1, c2, c3} {
		if c != 0 {
			crews = append(crews, c)
		}
	}
	return crews
}

// crewsToPacked packs up to 3 crew_nos into the three inn_crew_no column values,
// filling absent slots with 0. Slots beyond the first 3 are ignored (InnCrews is
// always ≤3 by construction).
func crewsToPacked(crews []cms.FCrewNo) (c1, c2, c3 cms.FCrewNo) {
	if len(crews) > 0 {
		c1 = crews[0]
	}
	if len(crews) > 1 {
		c2 = crews[1]
	}
	if len(crews) > 2 {
		c3 = crews[2]
	}
	return c1, c2, c3
}
