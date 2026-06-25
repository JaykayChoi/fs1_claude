package item

import (
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/witem"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalItemBackend.cs#LocalItemBackend — change both sides
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	myInven := s.Store().Inven
	if myInven == nil {
		var err error
		myInven, err = witem.LoadInventory(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInventoryLoadFailed, err)
			return
		}
		s.Store().Inven = myInven
	}

	out := &l2c.FItemStatus{
		Items:              witem.MapToProtoItems(myInven.MapByItemId),
		DpTransformedItems: container.MapKeyToSlice(myInven.DpTransformedItems),
	}

	goldAmount := witem.CountByNo(myInven, cms.ItemNoGold)
	// FS1: cms.ItemNoCrystal, cms.ItemNoDarkEnergy 미구현

	rtutil.Log(c, zapper.Int("Gold", goldAmount))

	c.JSON(http.StatusOK, out)
}
