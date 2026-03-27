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
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleConfirmTalent(c *gin.Context) {
	packet := &c2l.FTalentConfirm{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !cms.IsValidHeroStance(int32(packet.Stance)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := validateTalentInProgress(c)
	if s == nil {
		return
	}

	myHero := s.Store().Hero
	myInven := s.Store().Inven
	talentStatus := myHero.TalentStatus

	collectPreset := myHero.GetCurrentTalentPreset(packet.Stance)

	// Check if talent candidate exists
	tryCnt := len(talentStatus.GradesOfDroppedTalents)
	if talentStatus.TalentCandi != nil {
		tryCnt++
	}
	if tryCnt == 0 {
		rtutil.JsonSerr(c, serr.CodeNeitherTalentNorRewardsExit)
		return
	}

	rtutil.Log(c, zapper.String("Accept", packet.Accept.String()))

	accept := packet.Accept
	if accept == cms.TalentConfirmTypeCancel {
		myHero.CancelTalentCreation()

		out := &l2c.FTalentConfirm{}
		c.JSON(http.StatusOK, out)
		return
	}

	cost := int(cms.TalentCreateCost) * tryCnt
	// 비용 처리 가능 여부
	ig, err := witem.CheckCost(myInven, cms.ItemNoDarkEnergy, cost)
	if err != nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientDarkEnergy)
		return
	}

	var toBeDecomposedTalent *co.FTalent
	var toBeSavedTalent *co.FTalent

	if talentStatus.TalentCandi != nil {
		if accept == cms.TalentConfirmTypeAccept {
			if talentPreset := talentStatus.PresetInfo.TalentPresets[collectPreset]; talentPreset != nil {
				toBeDecomposedTalent = talentPreset.Talents[talentStatus.TalentCandi.Slot]
			}
			toBeSavedTalent = talentStatus.TalentCandi
			toBeSavedTalent.Preset = collectPreset
		} else {
			toBeDecomposedTalent = talentStatus.TalentCandi
			toBeSavedTalent = nil
		}
	}

	// Prepare Item DB operation
	itemDiff := genv.NewItemDiffWithRng(myHero.TalentStatus.Rng)
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	// 2. Decompose talent
	if toBeDecomposedTalent != nil {
		if err := decomposeTalent(c, s, toBeDecomposedTalent.Grade, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}
	// 3. Decompse abandonded auto talents
	// 분해하면 GradesOfDroppedTalents가 비워지므로 분해함수 안에서 Quest 처리한다.
	if err := decomposeAbanbondedTalents(c, s, &talentStatus.GradesOfDroppedTalents, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 각인의 경우의 Quest 처리
	if talentStatus.TalentCandi != nil {
		wtrack.AccumulateToDiff(s, cms.TrackingTypeCreateTalent, 1, int(talentStatus.TalentCandi.Grade), 0, trackDiff)
		wtrack.AccumulateToDiff(
			s, cms.TrackingTypeConfirmTalentGrade, 1, int(talentStatus.TalentCandi.Grade), 0, trackDiff)
	}

	// DB 작업
	dbTalent := &wdb.FTalentToConfirm{
		UserId:    s.UserId(),
		Talent:    toBeSavedTalent,
		Seed:      talentStatus.TalentRndSeed,
		ItemDiff:  itemDiff,
		TrackDiff: trackDiff,
	}
	igItem := ig.ToStackItem()
	witem.ConsumeStackItemToDiff(igItem, cost, itemDiff)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, cost, int(igItem.Row.No), 0, trackDiff)

	if err := wdb.ConfirmTalentCreation(dbTalent); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHero.EmplaceTalent(toBeSavedTalent)
	talentStatus.TalentCandi = nil

	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FTalentConfirm{}
	MakeTalentReward(s, itemDiff, trackDiff.JobQuest, &out.Reward)
	out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)

	// 재로그인을 해도 새로 생성되는 talent 속성이 바뀌지 않게하는 용도
	// 재로그인 시 마지막 컨펌한 이후의 seed 값으로 되돌리는 역할 수행
	talentStatus.TalentRndSeed = myHero.TalentStatus.Rng.State()

	if toBeSavedTalent != nil {
		out.NeedTalentUpdate = true
		out.TargetPreset = int32(collectPreset)
		world.SetHeroStatDirty(s, genv.HeroStatFlagTalent)

		rtutil.Log(c, zapper.Int("NewTalent", int(toBeSavedTalent.No)))
	}

	c.JSON(http.StatusOK, out)
}
*/
