package talent

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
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

func handleDarkLvUp(c *gin.Context) {
	packet := &c2l.FTalentDarkLvUp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}
	myHero := s.Store().Hero
	myInven := s.Store().Inven

	if myHero.DarkLv == cms.MaxDarkLevel {
		rtutil.JsonSerr(c, serr.CodeMaxDarkLv)
		return
	}

	// Check available dark energy
	ig, cost, paidInstallment, newDarkLv, err := checkDarkLvUpCost(myHero.DarkLv, myHero.PaidInstallment, myInven)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientDarkLvUpCost, err)
		return
	}

	diff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(ig.ToStackItem(), int(cost), diff)
	if err := witem.ValidateDiff(c, s, diff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}
	if err := wdb.DarkLevelUp(s.UserId(), int32(newDarkLv), int32(paidInstallment), diff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Update gold & dark level information
	witem.ApplyToInventory(s, diff)
	myHero.DarkLv = int(newDarkLv)
	myHero.PaidInstallment = paidInstallment

	out := &l2c.FTalentDarkLvUp{
		DarkLv:          int32(newDarkLv),
		PaidInstallment: int32(paidInstallment),
	}
	MakeTalentReward(s, diff, nil, &out.Reward)

	rtutil.Log(c, zapper.Int("DarkLv", int(newDarkLv)), zapper.Int("PaidInstallment", int(paidInstallment)))

	world.SetHeroStatDirty(s, genv.HeroStatFlagTalent)

	c.JSON(http.StatusOK, out)
}
*/
