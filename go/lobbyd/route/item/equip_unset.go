package item

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrCannotUnequip = errors.New("slot cannot be unequipped")
var gErrAlreadyUnequipped = errors.New("slot is already unequipped")

// 장비(의상만)의 Look을 해제하는 패킷 처리
func handleUnsetEquip(c *gin.Context) {
	packet := &c2l.FEquipUnset{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateEquipInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myHero := s.Store().Hero
	myEquip := myHero.Equip
	slotType := packet.SlotType

	// check validity of parameter
	if !cms.IsValidEquipSlotType(int32(slotType)) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidSlotType)
		return
	}

	// 의상의 룩만 해제 가능하고, 룩은 장비에서만 해제하면 되고 전투 설정은 착용 정보라서 변경하지 않아야 함
	if !cms.IsCostumeEquipSlot(slotType) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrCannotUnequip)
		return
	}

	dbEquipNo := myEquip.EquipSlot[slotType].LookNo
	if dbEquipNo == cms.EquipNoInvalid {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrAlreadyUnequipped)
		return
	}

	cpSub := world.NewInvalidCpSub()

	if err := wdb.UnsetEquip(s.UserId(), int32(slotType)); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	witem.ClearLook(myEquip, slotType)

	out := &l2c.FEquipUnset{
		SlotType: slotType,
		CpSub:    cpSub,
	}

	c.JSON(http.StatusOK, out)
}
*/
