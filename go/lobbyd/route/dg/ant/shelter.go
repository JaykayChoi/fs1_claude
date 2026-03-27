package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrAllAttrsMaxLv = errors.New("all shelter attrs are max level")
var gErrImpossible = errors.New("impossible")

func handleEnchantShelter(c *gin.Context) {
	packet := &c2l.FDgEnchantShelter{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
	myDungeon := s.Store().Dungeon

	if ok := wunlock.IsDgAntUnlocked(cms.ShelterAntPackNo, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	maxLvCount := 0
	curLvSum := int32(0)
	for _, attr := range myDungeon.Shelter.Attrs {
		curLvSum += attr.Lv
		if attr.Lv >= cms.DgAnt06AttrMaxLv {
			maxLvCount++
		}
	}

	diceRange := len(cms.DgAnt06Arr) - maxLvCount
	if diceRange <= 0 {
		rtutil.JsonSerrWithError(c, serr.CodeMaxLv, gErrAllAttrsMaxLv)
		return
	}

	enchantPackRow := cms.DgAnt06Arr[0].DgEnchantPackNoRow

	// 목표 레벨에 사용할 강화정보 가져오기
	enchantRow, err := cms.GetDgEnchantRowByLv(enchantPackRow.No, curLvSum+1)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMaxLv, err)
		return
	}

	itemDiff := genv.NewItemDiff()

	// choose enchant pack and current lv
	var ant06Row *cms.FDgAnt06Row
	dice := itemDiff.Rng.Range(0, diceRange)
	if diceRange == len(cms.DgAnt06Arr) {
		ant06Row = cms.DgAnt06Arr[dice]
	} else {
		for _, row := range cms.DgAnt06Arr {
			attr := myDungeon.Shelter.Attrs[row.No]
			if attr != nil && attr.Lv >= cms.DgAnt06AttrMaxLv {
				continue
			}
			if dice == 0 {
				ant06Row = row
				break
			}
			dice--
		}
	}

	if ant06Row == nil {
		rtutil.JsonSerrWithError(c, serr.CodeMaxLv, gErrImpossible)
		return
	}

	// 현재 보유중인 마법부여 정보 가져오기
	sAttrToUpdate := wdb.FDbShelterAttrToUpdate{
		Concentration: myDungeon.Shelter.Concentration,
		No:            ant06Row.No,
		Lv:            0,
	}
	attr, ok := myDungeon.Shelter.Attrs[ant06Row.No]
	if ok {
		sAttrToUpdate.Lv = attr.Lv
	}

	consumeItem := witem.GetStackable(myInven, enchantRow.ReqItemNo)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}
	witem.ConsumeStackItemToDiff(consumeItem, int(enchantRow.ReqItemAmount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 주사위 굴림
	success := false
	if sAttrToUpdate.Concentration < cms.DgAnt06MaxConcentration {
		success = itemDiff.Rng.Roll10K(enchantRow.SuccessRate)
		if success {
			sAttrToUpdate.Lv += 1
			sAttrToUpdate.Concentration = 0
		} else {
			sAttrToUpdate.Concentration += 1
		}
	} else {
		success = true
		sAttrToUpdate.Lv += 1
		sAttrToUpdate.Concentration = 0
	}

	if err := wdb.UpsertDgShelter(s.UserId(), sAttrToUpdate, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	cand := &genv.FDgShelterAttrEx{
		FDgShelterAttr: co.FDgShelterAttr{
			No: sAttrToUpdate.No,
			Lv: sAttrToUpdate.Lv,
		},
		Row: ant06Row,
	}

	witem.ApplyToInventory(s, itemDiff)
	myDungeon.Shelter.Concentration = sAttrToUpdate.Concentration
	myDungeon.Shelter.Attrs[sAttrToUpdate.No] = cand

	// hero state는 dirty flag만 켠다.
	world.SetHeroStatDirty(s, genv.HeroStatFlagDg)

	rtutil.Log(
		c,
		zapper.Bool("Success", success),
		zapper.Int("Concentration", int(sAttrToUpdate.Concentration)),
		zapper.Int("AttrNo", int(cand.No)),
		zapper.Int("AttrLv", int(cand.Lv)),
		zapper.Int("LvSumBefore", int(curLvSum)),
	)

	out := &l2c.FDgEnchantShelter{
		Success:       success,
		Concentration: sAttrToUpdate.Concentration,
		Attr:          cand.FDgShelterAttr,
		ItemDiff:      witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
