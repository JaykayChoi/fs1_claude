package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/battlefield"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"math/rand/v2"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleBattlefieldWithdrawMate(c *gin.Context) {
	packet := &c2l.FSocialBattlefieldWithdrawMate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	rc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	results, err := wdb.GetBattlefieldResults(s.UserId(), rc)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 이미 철수한 동료인지 확인
	durationMin := 0
	oldRc := 0
	oldRewardedDurationMin := 0
	for _, r := range results {
		if r.MateNo == packet.MateNo {
			oldRc = int(r.ResetCounter)
			durationMin = int(r.DurationMin)
			oldRewardedDurationMin = int(r.RewardedDurationMin)
			break
		}
	}

	// 철수 시도
	cId := s.Store().Hero.RegServer.ClusterId
	if durationMin == 0 {
		zoneRow := cms.BattlefieldZone[packet.BattlefieldZoneNo]
		if !zoneRow.PlaceCancelable {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		d, err := battlefield.WithdrawMate(cId, packet.BattlefieldZoneNo, s.UserId(), packet.MateNo)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		durationMin = int(d)
	}

	// 보상 지급
	itemDiff := genv.NewItemDiff()
	if durationMin > 0 {
		// 파견 희귀 보상
		mateRewards := cms.BattlefieldMateRewards[packet.MateNo]
		mate := s.Store().Inven.MapByMateNo[packet.MateNo]
		mateRow := cms.Mate[packet.MateNo]
		maxLv := mateRow.MaxLv
		curLv := mate.Item.Lv
		progress := float64(1)
		if maxLv > 1 {
			progress = float64(curLv-1) / float64(maxLv-1)
		}

		for _, r := range mateRewards {
			successRate := (float64(r.RateMin) + (float64(r.RateMax)-float64(r.RateMin))*progress) / 10000000.0
			rewardCount := poissonSample(durationMin, successRate)
			if rewardCount > 0 {
				witem.IncItemGroupToDiff(s, &genv.FItem{
					Row:    r.ItemRow,
					Amount: int(r.Amount) * rewardCount,
				}, itemDiff)
			}
		}

		zoneRow := cms.BattlefieldZone[packet.BattlefieldZoneNo]

		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    zoneRow.RewardItemNoRow,
			Amount: int(zoneRow.RewardItemAmount) * durationMin,
		}, itemDiff)

		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// update db
	newRewardedDurationMin := oldRewardedDurationMin + durationMin
	if oldRc != rc {
		newRewardedDurationMin = 0
	}
	if newRewardedDurationMin > 480 {
		zapper.Error("[DEBUG] BattlefieldWithdrawMate - rewarded duration min overflow",
			"ClusterId", cId,
			"UserId", s.NumSafeUserId(),
			"MateNo", packet.MateNo,
			"OldRewardedDurationMin", oldRewardedDurationMin,
			"AddedDurationMin", durationMin,
			"NewRewardedDurationMin", newRewardedDurationMin,
			"Rc", rc,
			"OldRc", oldRc,
		)
	}
	if err := wdb.SaveBattlefieldWithdraw(s.UserId(), packet.MateNo,
		newRewardedDurationMin, rc, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(s, itemDiff)
	if err := battlefield.RewardMatePlacement(cId, s.UserId(), packet.MateNo, rc); err != nil {
		zapper.Error("Failed to update battlefield reward mate placement",
			"Error", err,
			"ClusterId", cId,
			"UserId", s.UserId(),
			"MateNo", packet.MateNo,
			"ResetCounter", rc,
		)
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	results, err = wdb.GetBattlefieldResults(s.UserId(), rc)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// resp
	out := &l2c.FSocialBattlefieldWithdrawMate{
		MySpots:  battlefield.GetUserSpots(cId, s.UserId()),
		Results:  results,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func poissonSample(tries int, successRate float64) int {
	lambda := float64(tries) * successRate
	l := math.Exp(-lambda)
	k := 0
	prob := 1.0

	for prob > l {
		k++
		prob *= rand.Float64()
	}
	return k - 1
}
*/
