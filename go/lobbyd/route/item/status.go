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

func RouteStatus(secure *gin.RouterGroup) {
	secure.POST("/item/status", handleStatus)
}

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	myInven := s.Store().Inven
	if myInven == nil {
		var err error
		myInven, err = witem.LoadInventory(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().Inven = myInven
	}

	// FS1: giveInitialItems, giveBasicEquipItems 미구현 (item.go /* */ 블록 안).
	// 구현 시 아래 초기 아이템 지급 로직 복원.
	// if len(myInven.MapByItemId) == 0 {
	// 	if err := giveInitialItems(c, s); err != nil {
	// 		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	// 		return
	// 	}
	// 	if err := giveBasicEquipItems(c, s); err != nil {
	// 		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	// 		return
	// 	}
	// }

	out := &l2c.FItemStatus{
		Items:              witem.MapToProtoItems(myInven.MapByItemId),
		DpTransformedItems: container.MapKeyToSlice(myInven.DpTransformedItems),
	}

	goldAmount := witem.CountByNo(myInven, cms.ItemNoGold)
	// FS1: cms.ItemNoCrystal, cms.ItemNoDarkEnergy 미정의. const 추가 시 복원.
	// crystalAmount := witem.CountByNo(myInven, cms.ItemNoCrystal)
	// darkEnergyAmount := witem.CountByNo(myInven, cms.ItemNoDarkEnergy)

	rtutil.Log(c, zapper.Int("Gold", goldAmount))

	c.JSON(http.StatusOK, out)
}
