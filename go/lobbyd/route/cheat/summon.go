package cheat

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fWas struct {
	packRow *cms.FSummonWasPackRow
	store   *genv.FWas
}

func handleWasSetExp(c *gin.Context) {
	packet := &c2l.FCheatWasSetExp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	was := getWas(c, s, packet.No)
	if was == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	exp := int(packet.Exp)
	lvRows := was.packRow.SummonLvPackNoRow.SummonLvNoRows
	maxExp := int(lvRows[len(lvRows)-1].ExpAcc)
	exp = num.Min(exp, maxExp)
	lvRow := cms.GetSummonLvByExp(was.packRow, exp)
	lv := int(lvRow.Lv)

	var pityCount, pityLv int
	if lv < was.store.Lv {
		pityCount = 0
		pityLv = lv
	} else {
		pityCount = was.store.PityCount
		pityLv = was.store.PityLv
	}

	// db
	if err := wdb.SaveSummonWasLv(&wdb.FSaveSummonWasLv{
		FSaveSummonWas: &wdb.FSaveSummonWas{
			UserId:       s.UserId(),
			WasNo:        packet.No,
			ResetCounter: was.store.ResetCounter,
			Buttons:      &was.store.Buttons,
			IsWasLoaded:  was.store.IsWasLoaded,
		},
		LvNo:       was.packRow.SummonLvPackNoRow.No,
		Lv:         lv,
		Exp:        exp,
		PityCount:  pityCount,
		PityLv:     pityLv,
		IsLvLoaded: was.store.IsLvLoaded,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// store
	was.store.Lv = lv
	was.store.Exp = int(packet.Exp)
	was.store.PityCount = pityCount
	was.store.PityLv = pityLv
	was.store.IsWasLoaded = true
	was.store.IsLvLoaded = true

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("Lv", lv), zapper.Int("Exp", exp),
		zapper.Int("PityLv", pityLv), zapper.Int("PityCount", pityCount))

	c.JSON(http.StatusOK, &l2c.FCheatWasSet{
		No:  packet.No,
		Lv:  int32(lv),
		Exp: int32(exp),
	})
}

func handleWasSetPity(c *gin.Context) {
	packet := &c2l.FCheatWasSetPity{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	was := getWas(c, s, packet.No)
	if was == nil {
		return
	}

	lv := was.store.Lv
	exp := was.store.Exp
	pityCount := int(packet.PityCount)
	pityLv := int(packet.PityLv)

	if pityLv > was.store.Lv {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("pity lv %d should not be higher than summon lv %d", pityLv, lv))
		return
	}

	// db
	if err := wdb.SaveSummonWasLv(&wdb.FSaveSummonWasLv{
		FSaveSummonWas: &wdb.FSaveSummonWas{
			UserId:       s.UserId(),
			WasNo:        packet.No,
			ResetCounter: was.store.ResetCounter,
			Buttons:      &was.store.Buttons,
			IsWasLoaded:  was.store.IsWasLoaded,
		},
		LvNo:       was.packRow.SummonLvPackNoRow.No,
		Lv:         lv,
		Exp:        exp,
		PityCount:  pityCount,
		PityLv:     pityLv,
		IsLvLoaded: was.store.IsLvLoaded,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// store
	was.store.PityCount = pityCount
	was.store.PityLv = pityLv
	was.store.IsWasLoaded = true
	was.store.IsLvLoaded = true

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("Lv", lv), zapper.Int("Exp", exp),
		zapper.Int("PityLv", pityLv), zapper.Int("PityCount", pityCount))

	c.JSON(http.StatusOK, &l2c.FCheatSet{
		Msg: fmt.Sprintf("Lv: %d, Exp: %d, Pity Count: %d, Pity Lv: %d", lv, exp, pityCount, pityLv),
	})
}

func getWas(c *gin.Context, s *session.FSession, no cms.FSummonWasPackNo) *fWas {

	mySummon := s.Store().Summon
	if mySummon == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("no summon store"))
		return nil
	}

	packRow := cms.SummonWasPack[no]
	if packRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no summon was pack: %d", no))
		return nil
	}

	was := mySummon.Wass[packRow.PackIndex]
	if was == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no was: %d", no))
		return nil
	}

	return &fWas{
		packRow: packRow,
		store:   was,
	}
}
*/
