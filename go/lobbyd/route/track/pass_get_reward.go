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

type fPassGetRewardYard struct {
	s              *session.FSession
	passPackRow    *cms.FPassPackRow
	myPass         *genv.FPass
	inven          *genv.FInven
	itemDiff       *genv.FItemDiff
	lastRewardedLv int
	rewardedGroups []cms.FPassGroupNo
}

func handlePassGetReward(c *gin.Context) {
	packet := &c2l.FTrackPassGetReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate packet
	yard := validatePassGetReward(c, packet)
	if yard == nil {
		return
	}

	// build changes
	curLv := yard.myPass.Accum.PassLv
	for _, groupRow := range yard.passPackRow.PassGroupNoRows {
		if groupRow.PassItemNoRow != nil {
			if !witem.HasSeasonPass(yard.inven, yard.passPackRow, groupRow.PassItemNo) {
				continue
			}
		}
		yard.rewardedGroups = append(yard.rewardedGroups, groupRow.No)

		lastRewardedLvInGroup := int32(yard.myPass.LastRewardedLv)
		if !wtrack.IsRewardedGroup(yard.s, yard.passPackRow.No, groupRow.No) {
			lastRewardedLvInGroup = -1
		}
		for _, passRow := range groupRow.PassNoRows {
			if passRow.Lv <= lastRewardedLvInGroup {
				continue
			}
			if passRow.Lv > int32(curLv) {
				break
			}

			if passRow.ItemNoRow != nil {
				witem.IncItemGroupToDiff(yard.s, &genv.FItem{
					Row:    passRow.ItemNoRow,
					Amount: int(passRow.Amount),
				}, yard.itemDiff)
			}
			if passRow.Item2NoRow != nil {
				witem.IncItemGroupToDiff(yard.s, &genv.FItem{
					Row:    passRow.Item2NoRow,
					Amount: int(passRow.Amount2),
				}, yard.itemDiff)
			}
			// if passRow.Item3NoRow != nil {
			// 	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			// 		Row:    passRow.Item3NoRow,
			// 		Amount: int(passRow.Amount3),
			// 	}, yard.itemDiff)
			// }
		}
	}
	yard.lastRewardedLv = curLv
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SavePassGetReward(yard.s.UserId(), yard.itemDiff,
		yard.passPackRow.No, yard.lastRewardedLv, yard.rewardedGroups); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.SetPassRewarded(yard.s, yard.passPackRow.No, yard.lastRewardedLv, yard.rewardedGroups)

	// logging
	rtutil.Log(c, zapper.Int("PassPackNo", int(packet.PassPackNo)),
		zapper.Int("LastRewardedLv", int(yard.lastRewardedLv)))

	// resp
	out := &l2c.FTrackPassGetReward{
		PassPackNo:     packet.PassPackNo,
		LastRewardedLv: int32(yard.lastRewardedLv),
		ItemDiff:       witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		RewardedGroups: yard.rewardedGroups,
	}

	c.JSON(http.StatusOK, out)
}

func validatePassGetReward(c *gin.Context, packet *c2l.FTrackPassGetReward) *fPassGetRewardYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	passPackRow := cms.PassPack[packet.PassPackNo]
	if passPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	trackStore := s.Store().Track
	if trackStore == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoTrack)
		return nil
	}

	if cms.IsPassExpired(passPackRow) {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	myPass, ok := trackStore.PassMap[packet.PassPackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return nil
	}

	// 누적형이 아닌 경우 처리
	genv.UpdatePassLvForNonAccum(s, passPackRow.No)

	return &fPassGetRewardYard{
		s:              s,
		passPackRow:    passPackRow,
		myPass:         myPass,
		inven:          s.Store().Inven,
		itemDiff:       genv.NewItemDiff(),
		lastRewardedLv: 0,
		rewardedGroups: []cms.FPassGroupNo{},
	}
}
*/
