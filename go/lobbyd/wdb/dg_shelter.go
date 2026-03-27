package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
)

const DgShelterMaxSlotInDBSchema = 6

type FDbShelterAttrToUpdate struct {
	Concentration int32
	No            cms.FDgAnt06No
	Lv            int32
}

var getShelterQuery string

func GetDgShelter(userId cms.FUserId) (*genv.FDgShelterEx, error) {
	ret := genv.NewDgShelterEx()

	var lvs [DgShelterMaxSlotInDBSchema + 1]int32

	// Prepare a slice of empty interfaces for Scan
	args := make([]interface{}, DgShelterMaxSlotInDBSchema+1)
	args[0] = &ret.Concentration
	for i := 1; i <= DgShelterMaxSlotInDBSchema; i++ {
		args[i] = &lvs[i]
	}

	// Execute the query
	err := gDbe.QueryRow(getShelterQuery, userId).Scan(args...)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	for i := 1; i <= DgShelterMaxSlotInDBSchema; i++ {
		no := cms.FDgAnt06No(i)
		ret.Attrs[no] = &genv.FDgShelterAttrEx{
			FDgShelterAttr: co.FDgShelterAttr{
				No: no,
				Lv: lvs[i],
			},
			Row: cms.DgAnt06[cms.FDgAnt06No(i)],
		}
	}

	return ret, nil
}

func UpsertDgShelter(userId cms.FUserId, sAttrToChange FDbShelterAttrToUpdate, diff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	upsertDgShelterBatch(userId, sAttrToChange, batch)

	return batch.End()
}

func upsertDgShelterBatch(userId cms.FUserId, sAttrToChange FDbShelterAttrToUpdate,
	batch dbe.IBatch) {

	baseQuery := `
			INSERT INTO dg_shelters (user_id, concentration, lv_%d)
			VALUES (?, ?, ?)
			ON DUPLICATE KEY UPDATE concentration = VALUES(concentration), lv_%d = VALUES(lv_%d)
	`
	query := fmt.Sprintf(baseQuery, sAttrToChange.No, sAttrToChange.No, sAttrToChange.No)

	batch.ModifyN(1, query, userId, sAttrToChange.Concentration, sAttrToChange.Lv)
}

func initDgShelterQueries() {
	const baseGetQuery = "SELECT %s FROM dg_shelters WHERE user_id = ?"

	getColumns := func() string {
		var colParts []string
		colParts = append(colParts, "concentration")
		for i := 1; i <= DgShelterMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("lv_%d", i))
		}
		return strings.Join(colParts, ", ")
	}()

	getShelterQuery = fmt.Sprintf(baseGetQuery, getColumns)
}
*/
