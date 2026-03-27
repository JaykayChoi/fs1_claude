package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleEstimateCampingRewards(c *gin.Context) {
	packet := &c2l.FDgEstimateAntCampingRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 주석을 풀고 cms 데이터를 넣으면 다른 개미굴에서도 캠핑 가능하게 확장할 수 있다.
	if packet.AntPackNo != cms.CampingAntPackNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	antPackNo := packet.AntPackNo
	if !isCampingAllowed(antPackNo, packet.Slot) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}
	myHero := s.Store().Hero

	camper := ant.Campers[packet.Slot]
	if camper == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	out := &l2c.FDgEstimateAntCampingRewards{
		AntPackNo:   antPackNo,
		Slot:        packet.Slot,
		RewardInfos: make([]co.FStackDropItem, 0),
	}

	rewardCand, _ := getAnt04CampRewards(myHero, camper, time.Now())

	for _, v := range rewardCand {
		out.RewardInfos = append(out.RewardInfos,
			co.FStackDropItem{
				No:     v.Row.No,
				Amount: cms.FI64Id(v.Amount),
			},
		)
	}
	camper.RewardItemCnt = rewardCand

	c.JSON(http.StatusOK, out)
}

func handleConfirmCampingRewards(c *gin.Context) {
	packet := &c2l.FDgConfirmAntCampingRewards{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	antPackNo := packet.AntPackNo
	if antPackNo != cms.FDgAntPackNo(4) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}
	myHero := s.Store().Hero
	myDungeon := s.Store().Dungeon

	if len(packet.Slots) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	curTime := time.Now()
	itemDiff := genv.NewItemDiff()
	dbCampers := make([]wdb.FDgCamperToUpsert, 0)

	for _, slot := range packet.Slots {
		if !isValidAnt04CampingSlot(slot) {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		camper := ant.Campers[slot]
		if camper == nil {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}

		rewardItemCntCand, rng := getAnt04CampRewards(myHero, camper, curTime)

		dbCamper := wdb.FDgCamperToUpsert{
			Slot:          camper.Slot,
			Mate:          camper.Mate,
			RewardRngSeed: rng.State(),
			RewardItemCnt: rewardItemCntCand,
		}
		dbCampers = append(dbCampers, dbCamper)

		for _, v := range rewardItemCntCand {
			rewardItem := &genv.FItem{
				Row:    v.Row,
				Amount: v.Amount,
			}
			witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		}
	}

	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.FinishDgAntCamping(s.UserId(), antPackNo, dbCampers, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	for _, dbCamper := range dbCampers {
		camper := ant.Campers[dbCamper.Slot]
		camper.Rng = dbe.NewRng(dbCamper.RewardRngSeed)

		recoveryInfo := myDungeon.CampingRecoveryInfos[dbCamper.Mate.No]
		recoveryInfo.FinishedTime = time.Now()

		// zapper.Warn("Reward camping", "mate.no", camper.Mate.No,
		// 	"StartedTime", recoveryInfo.StartedTime.String(), "FinishedTime", recoveryInfo.FinishedTime.String())
	}

	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FDgConfirmAntCampingRewards{
		AntPackNo: antPackNo,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
	}

	for _, dbCamper := range dbCampers {
		temp := ant.Campers[dbCamper.Slot]
		out.Campers = append(out.Campers, temp.ToProto())
		// Mates 디비를 다시 로딩 안하게 설정
		dbCamper.Mate.IsLoaded = true
		// 보상 받으면 캠핑을 종료한다.
		delete(ant.Campers, dbCamper.Slot)
	}

	c.JSON(http.StatusOK, out)
}

func getAnt04CampRewards(myHero *genv.FHero, camper *genv.FCamper, curTime time.Time) (map[cms.FItemNo]*gconf.FItem, *random.FGen) {
	rng := dbe.NewRng(camper.Rng.State())
	ret := make(map[cms.FItemNo]*gconf.FItem)

	// zapper.Warn("Rng", "state", string(rng.State()))

	elapsedMin := num.Clamp(int32(timeop.UnixSecInterval(curTime, camper.StartedTime)/60), 0, DgAnt04CampingMaxMin)
	if elapsedMin <= 0 {
		return ret, rng
	}

	// content stat에 의한 증가치
	gain := myHero.ContentStat[cms.ContentStatTypeAnt04Gain]

	// 기본 보상
	itemAmount := int(float64(elapsedMin*camper.MateRow.CampingRewardAmount) * (1.0 + gain))
	witem.AddAmountToConfMap(camper.MateRow.CampingRewardItemNoRow, itemAmount, ret)

	// 전리품
	dropPackRow := camper.MateRow.CampingDropItemPackNoRow
	ratio := dropPackRow.Ratio
	rows := dropPackRow.CampingDropItemNoRows
	weights := dropPackRow.DropWeights

	for i := 0; i < int(elapsedMin); i++ {
		cand := witem.CampingDropItem(ratio, rows, weights, rng)
		if cand != nil {
			witem.AddAmountToConfMap(cand.Row, int(cand.Amount), ret)
			// zapper.Warn("Rng", "itemNo", cand.No, "itemAmount", cand.Amount)
		}
	}

	return ret, rng
}
*/
