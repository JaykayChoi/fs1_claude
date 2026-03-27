package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

type FDbDgFacilities map[int32]FDbDgFacility

type FDbDgFacility struct {
	No cms.FDgAnt04No `json:"ignore"`
	Lv int32          `json:"lv"`
}

func LoadDgFacilities(userId cms.FUserId) (genv.FDgAntFacilities, error) {
	const query string = `
	SELECT facilities FROM dg_facilities WHERE user_id = ?;
	`

	var facilities sql.NullString

	err := gDbe.QueryRow(query, userId).Scan(&facilities)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	if facilities.Valid {
		return parseFacilities(facilities.String)
	}

	return make(genv.FDgAntFacilities), nil
}

func InsertDgFacility(userId cms.FUserId, facilityNo cms.FDgAnt04No, facility *FDbDgFacility,
	itemDiff *genv.FItemDiff, resetTickets *FResetTickets) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	dbDgFacilities := make(FDbDgFacilities)
	dbDgFacilities[int32(facilityNo)] = *facility

	facilitiesJson, err := json.Marshal(dbDgFacilities)
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	insertDgFacilityBatch(userId, facilitiesJson, batch)
	if resetTickets != nil {
		resetAdTicketsBatch(userId, resetTickets.ResetAdTickets, batch)
		resetItemTicketsBatch(userId, resetTickets.ResetItemTickets, batch)
	}

	return batch.End()
}

func UpdateDgFacilities(userId cms.FUserId, facilities FDbDgFacilities,
	itemDiff *genv.FItemDiff, resetTickets *FResetTickets) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	facilitiesJson, err := json.Marshal(facilities)
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updateDgFacilitiesBatch(userId, facilitiesJson, batch)
	if resetTickets != nil {
		resetAdTicketsBatch(userId, resetTickets.ResetAdTickets, batch)
		resetItemTicketsBatch(userId, resetTickets.ResetItemTickets, batch)
	}

	return batch.End()
}

func insertDgFacilityBatch(userId cms.FUserId, facilitiesJson []byte, batch dbe.IBatch) {
	insertQuery := `
	INSERT INTO dg_facilities (user_id, facilities)
	VALUES (?, ?);
	`

	batch.ModifySingle(insertQuery, userId, facilitiesJson)
}

func updateDgFacilitiesBatch(userId cms.FUserId, facilitiesJson []byte, batch dbe.IBatch) {
	updateQuery := `
	UPDATE dg_facilities SET facilities = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?;
	`

	batch.ModifySingle(updateQuery, facilitiesJson, userId)
}

func parseFacilities(jsonStr string) (genv.FDgAntFacilities, error) {
	ret := make(genv.FDgAntFacilities)

	if len(jsonStr) == 0 {
		return ret, nil
	}

	var facilities FDbDgFacilities
	if err := json.Unmarshal([]byte(jsonStr), &facilities); err != nil {
		return nil, err
	}

	for k, t := range facilities {
		facilityNo := cms.FDgAnt04No(k)
		ret[facilityNo] = &genv.FDgFacilityEx{
			FDgFacility: co.FDgFacility{
				No: facilityNo,
				Lv: t.Lv,
			},
			Row: cms.DgAnt04[facilityNo],
		}
	}

	return ret, nil
}
*/
