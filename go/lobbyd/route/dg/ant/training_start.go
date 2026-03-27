package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var gErrOnGoingTrainingExists = errors.New("on going training exists")

func handleStartTraining(c *gin.Context) {
	packet := &c2l.FDgStartTraining{}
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

	if ok := wunlock.IsDgAntUnlocked(cms.TrainingAntPackNo, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	if hasOnGoingTraning(myDungeon.Trainings) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrOnGoingTrainingExists)
		return
	}

	trainingNo := packet.TrainingNo
	row, ok := cms.DgTraining[trainingNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	curTraining, ok := myDungeon.Trainings[trainingNo]
	if ok {
		if curTraining.Lv == row.TrainingMaxLv {
			err := fmt.Errorf("Training is already max level: %d", curTraining.Lv)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		if !timeop.IsZeroEpoch(int64(curTraining.StartedUs)) {
			err := fmt.Errorf("Training is already started: %d", trainingNo)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
	}

	lv := int32(0)
	if curTraining != nil {
		lv = curTraining.Lv
	}

	if err := checkPreconditions(myDungeon.Trainings, trainingNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, err)
		return
	}

	_, reqCost, ok := cms.GetRequiredDgAntTrainingCost(row.TrainingCostPackNoRow, lv+1)
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	consumeItem := witem.GetStackable(myInven, cms.ItemNoTrainingCost)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(consumeItem, int(reqCost), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItemDgTraining, int(reqCost), 0, 0, trackDiff)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, int(reqCost), int(consumeItem.Row.No), 0,
		trackDiff)

	dbTrainging := wdb.FDbDgTraining{
		StartedUs: time.Now().Unix(),
		Lv:        lv,
	}

	if len(myDungeon.Trainings) == 0 {
		if err := wdb.InsertDgTraining(s.UserId(), trainingNo, dbTrainging, itemDiff, trackDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	} else {
		// TODO: 전체 목록 전달 대신 레코드 하나만 넣는 기능
		dbTrainings := prepareDbTrainingsToUpdate(myDungeon.Trainings, trainingNo, &dbTrainging)
		if err := wdb.UpdateDgTrainings(s.UserId(), dbTrainings, itemDiff, nil, trackDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}
	}

	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	cand := toProtoDgAntTraining(trainingNo, &dbTrainging)
	myDungeon.Trainings[trainingNo] = cand

	out := &l2c.FDgStartTraining{
		Training:  *cand,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func checkPreconditions(myTrainings genv.FDgTrainings, start cms.FDgTrainingNo) error {
	g := cms.DgTrainingPreconditionGraph

	visited := make(map[cms.FDgTrainingNo]bool)
	stack := []cms.FDgTrainingCond{{No: start}}

	for len(stack) > 0 {
		// 스택에서 노드 하나를 꺼냄
		node := stack[len(stack)-1]
		stack = stack[:len(stack)-1]

		if !visited[node.No] {
			// 아직 방문하지 않은 노드라면 방문 처리하고 출력
			visited[node.No] = true
			if node.No != start {
				cand := myTrainings[node.No]
				if cand == nil || cand.Lv < node.Lv {
					return fmt.Errorf("Unsatisfied preconditions exist for the training no: %d", node)
				}
			}

			// 인접한 노드들을 스택에 넣음
			for i := g.GetAdjListLen(node.No) - 1; i >= 0; i-- {
				neighbor := g.GetNeighbor(node.No, i)
				if !visited[neighbor.No] {
					stack = append(stack, *neighbor)
				}
			}
		}
	}

	return nil
}

func prepareDbTrainingsToUpdate(trainings genv.FDgTrainings, trainingNo cms.FDgTrainingNo,
	dbTrainging *wdb.FDbDgTraining) wdb.FDbDgTrainings {
	ret := make(wdb.FDbDgTrainings)

	for k, v := range trainings {
		if k == trainingNo {
			continue
		}
		ret[int32(k)] = wdb.FDbDgTraining{
			StartedUs: int64(v.StartedUs),
			Lv:        v.Lv,
		}
	}

	ret[int32(trainingNo)] = *dbTrainging

	return ret
}

func prepareDbTrainingsToUpdateWithMap(trainings genv.FDgTrainings,
	dbTraingings map[cms.FDgTrainingNo]*wdb.FDbDgTraining) wdb.FDbDgTrainings {
	ret := make(wdb.FDbDgTrainings)

	for k, v := range trainings {
		if _, ok := dbTraingings[k]; ok {
			continue
		}
		ret[int32(k)] = wdb.FDbDgTraining{
			StartedUs: int64(v.StartedUs),
			Lv:        v.Lv,
		}
	}

	for k, v := range dbTraingings {
		ret[int32(k)] = *v
	}

	return ret
}

func hasOnGoingTraning(trainings genv.FDgTrainings) bool {
	for _, tr := range trainings {
		if !timeop.IsZeroEpoch(int64(tr.StartedUs)) {
			return true
		}
	}
	return false
}
*/
