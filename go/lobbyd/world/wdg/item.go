package wdg

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"time"
)

func GetDgAnt03Reward(qEntry *co.FDgQuestEntry) (int32, int32, []*genv.FItem, bool) {
	retItems := make([]*genv.FItem, 0)
	if qEntry == nil {
		return 0, 0, retItems, false
	}

	packRow := cms.GetDgAnt03RewardPackRow(qEntry.State)
	if packRow == nil {
		return 0, 0, retItems, false
	}

	retStep := qEntry.Step
	reqCnt := int32(0)
	for _, row := range packRow.DgAnt03RewardNoRows {
		if row.Step <= qEntry.Step {
			continue
		}

		if row.Count > qEntry.Count {
			break
		}

		retStep = row.Step
		reqCnt = row.Count
		retItems = append(retItems, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		})
	}

	// 최대 단계에 도달시 단계는 0으로, 카운트는 최대레벨에 요구되는 수량를 제외하고 남은 수량를 반환한다
	retCnt := qEntry.Count
	if retStep == packRow.MaxStep {
		retStep = 0
		retCnt = qEntry.Count - reqCnt
	}

	found := len(retItems) > 0
	return retStep, retCnt, retItems, found
}

func GetReyjaReward(myHero *genv.FHero, startTime time.Time, reqAddCnt int32) (int32, *genv.FItem) {
	ratio := myHero.ContentStat[cms.ContentStatTypeAnt05Gain]
	elapsedTime := timeop.UnixSecElapsed(startTime)
	confirmedAddCnt := num.Clamp(reqAddCnt, 0, cms.DgReyjaRewardMaxAddCnt)

	for _, row := range cms.DgAnt05RewardArr {
		if elapsedTime <= int64(row.ClearTime) {
			return int32(row.No), &genv.FItem{
				Row:    row.ItemNoRow,
				Amount: int(float64(row.Amount+confirmedAddCnt) * (1 + ratio)),
			}
		}
	}

	return 0, nil
}

func GetReyjaRewardBySweep(dgScore co.FDgScore) *genv.FItem {
	if row, ok := cms.DgAnt05Reward[cms.FDgAnt05RewardNo(dgScore.HighestLv)]; ok {
		return &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(dgScore.HighestScore),
		}
	}
	return nil
}

func GetDgRaidReward(raidPackRow *cms.FDgRaidPackRow, targetLv int32, rng *random.FGen) []*genv.FItem {
	var rewardRow *cms.FDgRewardItemPackRow

	// cms test에서 DgRaid 테이블의 lv이 동일한 pack안에서 정렬되어 있는지 검사하고 있다.
	raidRows := raidPackRow.DgRaidNoRows
	for _, raidRow := range raidRows {
		if raidRow.Lv >= targetLv {
			rewardRow = raidRow.DgRewardItemPackNoRow
			break
		}
	}
	if rewardRow == nil {
		rewardRow = raidRows[len(raidRows)-1].DgRewardItemPackNoRow
	}

	return GetDgReward(rewardRow, rng)
}

func GetDgReward(rewardItemPackRow *cms.FDgRewardItemPackRow, rng *random.FGen) []*genv.FItem {
	ret := make([]*genv.FItem, 0)

	if rewardItemPackRow == nil {
		return ret
	}

	// cannot be nil by cms test
	dropInfos := cms.DgRewardDropInfo[rewardItemPackRow.No]

	for _, dropInfo := range dropInfos {
		slotIdx := rng.Index10K(dropInfo.Weights)
		candRow := dropInfo.Drops[slotIdx]
		candAmount := rng.RangeInc(int(candRow.AmountMin), int(candRow.AmountMax))

		ret = append(ret, &genv.FItem{
			Row:    candRow.ItemNoRow,
			Amount: candAmount,
		})
	}
	return ret
}

func GetFreyjaChallengeRewards(rewards []wdb.FDgAntToBeRewardedChallenge) []*genv.FItem {
	ret := make([]*genv.FItem, 0)

	for _, reward := range rewards {
		for _, no := range reward.ToBeRewardedNos {
			row := cms.ChallengeReward[no]

			ret = append(ret, &genv.FItem{
				Row:    row.ItemNoRow,
				Amount: int(row.ItemAmount),
			})

			if row.Item2NoRow != nil {
				ret = append(ret, &genv.FItem{
					Row:    row.Item2NoRow,
					Amount: int(row.Item2Amount),
				})
			}

			if row.Item3NoRow != nil {
				ret = append(ret, &genv.FItem{
					Row:    row.Item3NoRow,
					Amount: int(row.Item3Amount),
				})
			}
		}
	}

	return ret
}

func CalDgTrainingCostToFinish(reqTimeSec int32, training *co.FDgTraining) int {
	elapsedTimeSec := time.Now().Unix() - int64(training.StartedUs)
	remainingTimeSec := max(reqTimeSec-int32(elapsedTimeSec), 0)
	ret := int(remainingTimeSec) / 60
	return num.Min(int(cms.DgAntTrainingInstantFinishMaxCost), ret)
}

// dgMain에 모든 값이이 설정되어 있어야 한다.
func GetDgMainReward(catRow *cms.FDgMainCategoryRow, step int32, rng *random.FGen, needFirstReward bool) ([]*genv.FItem, []*genv.FItem) {
	if cms.IsRaidTypeDgMain(catRow) {
		return make([]*genv.FItem, 0), make([]*genv.FItem, 0)
	}

	combatStepRow := cms.GetDgMainCombatStep(catRow, step)
	if combatStepRow == nil {
		panic("GetDgCombatStep failure")
	}

	// 1회 보상
	firstRewardItems := make([]*genv.FItem, 0)
	if needFirstReward {
		firstRewardItems = GetDgReward(combatStepRow.DgRewardItemPackNoRow, rng)
	}

	// 클리어 보상
	clearRewardItems := GetDgReward(combatStepRow.DgRewardItemPack2NoRow, rng)

	return firstRewardItems, clearRewardItems
}

// evt에 모든 값이이 설정되어 있어야 한다.
func GetDgEventReward(evtCatRow *cms.FDgEventCategoryRow, step int32, rng *random.FGen, needFirstReward bool) ([]*genv.FItem, []*genv.FItem) {
	if cms.IsRaidTypeDgEvent(evtCatRow) {
		return make([]*genv.FItem, 0), make([]*genv.FItem, 0)
	}

	combatStepRow := cms.GetDgEventCombatStep(evtCatRow, step)
	if combatStepRow == nil {
		panic("GetDgCombatStep failure")
	}

	// 1회 보상
	firstRewardItems := make([]*genv.FItem, 0)
	if needFirstReward {
		firstRewardItems = GetDgReward(combatStepRow.DgRewardItemPackNoRow, rng)
	}

	// 클리어 보상
	clearRewardItems := GetDgReward(combatStepRow.DgRewardItemPack2NoRow, rng)

	return firstRewardItems, clearRewardItems
}
*/
