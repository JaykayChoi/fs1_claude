package summon

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/random"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoSummonPack = errors.New("no summon pack")
var gErrNoCostBtn = errors.New("no cost button")
var gErrNoWasInStore = errors.New("no was in store")
var gErrInvalidBtn = errors.New("invalid button in pack")
var gErrSummonPackLocked = errors.New("summon pack is locked")
var gErrGazuaCostMismatch = errors.New("gazua cost mismatch")
var gErrNoSummonItem = errors.New("no summon item")
var gErrInvalidSummonItemPack = errors.New("invalid summon item pack")
var gErrUnreleasedSummonItem = errors.New("unreleased summon item")
var gErrUnreleasedMate = errors.New("unreleased mate")

var gInterimRng *random.FGen
var gFinalRng *random.FGen
var gGlobalGazuaRng *random.FGen

type fValidationYard struct {
	s       *session.FSession
	inven   *genv.FInven
	was     *genv.FWas
	packRow *cms.FSummonWasPackRow
	costRow *cms.FSummonCostRow
	btn     *co.FSummonBtn
}

func Route(secure *gin.RouterGroup) {
	secure.POST("/summon/status", handleStatus)
	secure.POST("/summon/was/gazua", handleWasGazua)
	secure.POST("/summon/was/exchange", handleWasExchange)
	secure.POST("/summon/global/gazua", handleGlobalGazua)
	secure.POST("/summon/global/selectSummonItem", handleGlobalSelectSummonItem)
}

func init() {
	gInterimRng = random.NewLocked()
	gFinalRng = random.NewLocked()
	gGlobalGazuaRng = random.NewLocked()
}

func handleStatus(c *gin.Context) {
	packet := &c2l.FSummonStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	mySummon := s.Store().Summon
	if mySummon == nil {
		var err error
		mySummon, err = getOrCreateSummon(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		s.Store().Summon = mySummon
	} else {
		err := checkAndResetSummon(s.UserId(), mySummon)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	out := &l2c.FSummonStatus{
		ResetCounter: int32(mySummon.Wass[0].ResetCounter),
		Wass:         sliceToProtoWass(mySummon.Wass),
		Globals:      genv.ToProtoSummonGlobals(mySummon.Globals),
	}

	c.JSON(http.StatusOK, out)
}

func getOrCreateSummon(userId cms.FUserId) (*genv.FSummon, error) {
	mySummon, err := wdb.GetSummon(userId)
	if err != nil {
		return nil, err
	}

	if err := checkAndResetSummon(userId, mySummon); err != nil {
		return nil, err
	}

	return mySummon, nil
}

func checkAndResetSummon(userId cms.FUserId, mySummon *genv.FSummon) error {
	if err := checkAndResetSummoWas(userId, mySummon); err != nil {
		return err
	}

	if err := checkAndResetSummonGlobals(userId, mySummon); err != nil {
		return err
	}

	return nil
}

func checkAndResetSummoWas(userId cms.FUserId, mySummon *genv.FSummon) error {
	resetCounter := world.ResetCounter(cms.ResetContentSummon)
	for _, was := range mySummon.Wass {
		if was.ResetCounter == resetCounter {
			continue
		}
		if !was.IsWasLoaded {
			was.ResetCounter = resetCounter
			// if buttons are changed, IsLoaded will be true
			continue
		}

		buttons := was.Buttons
		resetSummonButtons(&buttons)

		if err := wdb.SaveSummonWas(&wdb.FSaveSummonWas{
			UserId:       userId,
			WasNo:        was.Row.No,
			ResetCounter: resetCounter,
			Buttons:      &buttons,
			IsWasLoaded:  true,
		}); err != nil {
			return err
		}

		was.ResetCounter = resetCounter
		was.Buttons = buttons
	}
	return nil
}

func checkAndResetSummonGlobals(userId cms.FUserId, mySummon *genv.FSummon) error {
	for _, packRow := range cms.SummonGlobalPackArr {
		board := mySummon.FindGlobalBoard(packRow.No)
		if board != nil {
			continue
		}

		board = &genv.FSummonGlobalBoard{
			Row:        packRow,
			Slots:      make([]co.FSummonEventSlot, len(packRow.SummonGlobalNo)),
			SelectedNo: packRow.SelectedNo,
		}

		if err := wdb.InsertSummonGlobal(userId, board); err != nil {
			return err
		}

		mySummon.Globals = append(mySummon.Globals, board)
	}

	return nil
}

func resetSummonButtons(buttons *[cms.SummonBtnSeqMax]co.FSummonBtn) {
	for i := range buttons {
		buttons[i].Count = 0
	}
}

func sliceToProtoWass(src []*genv.FWas) []co.FWas {
	return container.TransformSlice(src, toProtoWas)
}

func toProtoWas(v1 *genv.FWas) co.FWas {
	return co.FWas{
		No:      v1.Row.No,
		Lv:      int32(v1.Lv),
		Exp:     int32(v1.Exp),
		Buttons: v1.Buttons[:],
	}
}

func validateWasPacket(c *gin.Context,
	no cms.FSummonWasPackNo, btnNo cms.FSummonCostNo, resetCounter int) *fValidationYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !wunlock.IsSummonUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	mySummon := s.Store().Summon
	myInven := s.Store().Inven

	packRow := cms.SummonWasPack[no]
	if packRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoSummonPack)
		return nil
	}

	if !wunlock.IsSummonWasUnlocked(packRow.UnlockNoRow, s.Store()) {
		rtutil.JsonSerrWithError(c, serr.CodeUnlockFirst, gErrSummonPackLocked)
		return nil
	}

	was := mySummon.Wass[packRow.PackIndex]
	if was == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoWasInStore)
		return nil
	}

	if was.ResetCounter != resetCounter {
		rtutil.JsonSerrWithError(c, serr.CodeSummonResetTime, rtutil.GErrResetCounterMismatch)
		return nil
	}

	if was.ResetCounter != world.ResetCounter(cms.ResetContentSummon) {
		rtutil.JsonSerr(c, serr.CodeSummonResetTime)
		return nil
	}

	costRow := cms.SummonCost[btnNo]
	if costRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoCostBtn)
		return nil
	}

	if costRow.SummonWasPackNoRow.No != packRow.No {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidBtn)
		return nil
	}

	btn := &was.Buttons[costRow.BtnSeq-1]
	if btn.No != costRow.No {
		// this is data error
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, gErrInvalidBtn)
		return nil
	}

	return &fValidationYard{
		s:       s,
		inven:   myInven,
		was:     was,
		packRow: packRow,
		costRow: costRow,
		btn:     btn,
	}
}
*/
