package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fFestivalRewardYard struct {
	s           *session.FSession
	inven       *genv.FInven
	itemsToAdd  []*genv.FItem
	itemDiff    *genv.FItemDiff
	scheduleRow *cms.FFestivalScheduleRow
}

func handleFestivalReward(c *gin.Context) {
	packet := &c2l.FTrackFestivalReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validateFestivalRewardPacket(c, packet)
	if yard == nil {
		return
	}

	// build changes
	for _, item := range yard.itemsToAdd {
		witem.IncItemGroupToDiff(yard.s, item, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	rtutil.Log(c, zapper.Int("NewStep", int(packet.Step)))

	// update db
	if err := wdb.RewardFestival(&wdb.FRewardByFestival{
		UserId:             yard.s.UserId(),
		FestivalScheduleNo: yard.scheduleRow.No,
		ItemDiff:           yard.itemDiff,
		Step:               int(packet.Step),
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	festivalChange := wtrack.ApplyFestivalRewardedStep(yard.s, yard.scheduleRow.No, int(packet.Step))

	// response
	out := &l2c.FTrackFestivalReward{
		FestivalDiff: genv.ToProtoFestivalsFromDiff(&genv.FFestivalDiff{
			ScheduleMap: map[cms.FFestivalScheduleNo]*genv.FFestivalSchedule{
				festivalChange.Row.No: festivalChange,
			},
		}),
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateFestivalRewardPacket(c *gin.Context,
	packet *c2l.FTrackFestivalReward) *fFestivalRewardYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myTrack := s.Store().Track
	if myTrack == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoTrack)
		return nil
	}

	myInven := s.Store().Inven
	if myInven == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoInven)
		return nil
	}

	scheduleRow := cms.FestivalSchedule[packet.No]
	if scheduleRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidFestivalSchedule)
		return nil
	}

	serverAge := s.Store().Hero.RegServer.ServerAge
	if cms.IsFestivalExpired(scheduleRow, serverAge) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidFestivalSchedule)
		return nil
	}

	itemDiff := genv.NewItemDiff()

	oldStep := myTrack.FestivalScheduleMap[scheduleRow.No].RewardedStep
	newStep := int(packet.Step)
	if int(newStep) <= oldStep {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidFestivalStep)
		return nil
	}
	packNo := scheduleRow.FestivalPackNo
	if oldStep > len(cms.FestivalRewardStepAccumCountsByPackNo[packNo]) {
		// 이미 보상을 다 받은 경우
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidFestivalStep)
		return nil
	}
	if newStep > len(cms.FestivalRewardStepAccumCountsByPackNo[packNo]) {
		// 잘못된 요청
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidFestivalStep)
		return nil
	}

	curScore := 0
	if scheduleRow.FestivalPackNoRow.FestivalType == cms.FestivalTypeStage {
		advStore := s.Store().Adv
		for _, row := range cms.FestivalStepRewardsByPackNo[packNo] {
			if advStore.Difficulty < int(row.Value) {
				break
			}

			if advStore.Difficulty == int(row.Value) {
				lastIdx := len(advStore.CurrentStageRow.AdvWaveNoRows) - 1
				if lastIdx < 0 {
					break
				}
				if advStore.CurrentStageRow.AdvWaveNoRows[lastIdx].No < cms.FAdvWaveNo(row.Value2) {
					break
				}
			}

			curScore = int(row.Count)
		}
	} else {
		curScore = myTrack.FestivalScheduleMap[packet.No].Score
	}

	if curScore < int(cms.FestivalRewardStepAccumCountsByPackNo[packNo][newStep-1]) {
		// 보상을 받을 수 없는 경우
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNotEnoughScore)
		return nil
	}

	// 보상 머지
	itemsToAdd := []*genv.FItem{}
	for i := oldStep; i < newStep; i++ {
		reward1 := cms.FestivalRoundRewardsByPackNo[packNo][i]
		reward2 := cms.FestivalStepRewardsByPackNo[packNo][i]

		if reward1 != nil {
			if reward1.ItemNoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward1.ItemNoRow,
					Amount: int(reward1.Amount),
				})
			}
			if reward1.Item2NoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward1.Item2NoRow,
					Amount: int(reward1.Amount2),
				})
			}
			if reward1.Item3NoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward1.Item3NoRow,
					Amount: int(reward1.Amount3),
				})
			}
		}

		if reward2 != nil {
			if reward2.ItemNoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward2.ItemNoRow,
					Amount: int(reward2.Amount),
				})
			}
			if reward2.Item2NoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward2.Item2NoRow,
					Amount: int(reward2.Amount2),
				})
			}
			if reward2.Item3NoRow != nil {
				itemsToAdd = append(itemsToAdd, &genv.FItem{
					Row:    reward2.Item3NoRow,
					Amount: int(reward2.Amount3),
				})
			}
		}
	}

	return &fFestivalRewardYard{
		s:           s,
		inven:       myInven,
		itemsToAdd:  itemsToAdd,
		itemDiff:    itemDiff,
		scheduleRow: scheduleRow,
	}
}
*/
