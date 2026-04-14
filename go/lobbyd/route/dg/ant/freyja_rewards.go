package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEstimateFreyjaRewards(c *gin.Context) {
	packet := &c2l.FDgEstimateFreyjaRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myDungeon := s.Store().Dungeon
	TryResetWeeklyAndGetRank(s.UserId(), s.Store().User, myDungeon)

	out := &l2c.FDgEstimateFreyjaRewards{
		Rewards: myDungeon.ToProtoAntChallengeRewards(),
	}
	c.JSON(http.StatusOK, out)
}

func handleConfirmFreyjaRewards(c *gin.Context) {
	packet := &c2l.FDgConfirmFreyjaRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myDungeon := s.Store().Dungeon
	TryResetWeeklyAndGetRank(s.UserId(), s.Store().User, myDungeon)

	toBeRewardedChallenges := make([]wdb.FDgAntToBeRewardedChallenge, 0)

	antPackNos := []cms.FDgAntPackNo{cms.FreyjaMAntPackNo, cms.FreyjaPAntPackNo}
	for _, antPackNo := range antPackNos {
		ant := myDungeon.Ants[antPackNo]
		if ant == nil {
			continue
		}

		cand := wdb.FDgAntToBeRewardedChallenge{
			AntPackNo:       antPackNo,
			ToBeRewardedNos: make([]cms.FChallengeRewardNo, 0),
		}

		if packet.ReceiveAll {
			for _, chReward := range ant.ChallengeRewards {
				if !chReward.Rewarded {
					cand.ToBeRewardedNos = append(cand.ToBeRewardedNos, chReward.No)
				}
			}
		} else if antPackNo == packet.AntPackNo {
			for _, no := range packet.Selected {
				if chReward, ok := ant.ChallengeRewards[no]; ok && !chReward.Rewarded {
					cand.ToBeRewardedNos = append(cand.ToBeRewardedNos, chReward.No)
				}
			}
		}

		if len(cand.ToBeRewardedNos) > 0 {
			cand.RewardedNos = ant.ChallengeRewards.GetRewardedNos()
			toBeRewardedChallenges = append(toBeRewardedChallenges, cand)
		}
	}

	itemDiff := genv.NewItemDiff()

	if len(toBeRewardedChallenges) > 0 {
		rewardItems := wdg.GetFreyjaChallengeRewards(toBeRewardedChallenges)
		for _, rewardItem := range rewardItems {
			witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		}

		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		if err := wdb.UpdateRewardedChallenges(s.UserId(), toBeRewardedChallenges, itemDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	for _, rc := range toBeRewardedChallenges {
		ant := myDungeon.Ants[rc.AntPackNo]
		if ant == nil {
			rtutil.JsonSerr(c, serr.CodeGeneral)
			return
		}
		for _, no := range rc.ToBeRewardedNos {
			ant.ChallengeRewards[no] = co.FDgChallengeReward{
				No:       no,
				Rewarded: true,
			}
		}
		ant.RefreshChallengeRewards()
	}

	// 인벤토리 업데이트
	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FDgConfirmFreyjaRewards{
		Rewards:  myDungeon.ToProtoAntChallengeRewards(),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	c.JSON(http.StatusOK, out)
}
*/
