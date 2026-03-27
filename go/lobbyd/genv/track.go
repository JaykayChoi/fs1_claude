package genv

// FS1: 이전 프로젝트의 트래킹 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/co"
	"time"
)

// 이벤트 던전
type FDgEventExs map[cms.FDgEventCategoryNo]*FDgEventEx

type FTrack struct {
	FestivalScheduleMap      map[cms.FFestivalScheduleNo]*FFestivalSchedule
	EventMap                 map[cms.FEventTemplatePackNo]*FEvent
	PassMap                  map[cms.FPassPackNo]*FPass
	QuestGroupMap            map[cms.FQuestPackNo]*FQuestGroup
	PlayTracks               map[string]int32
	PlayTrackDirtyFlag       bool
	GuideQuest               *FGuideQuest
	DayMissionMap            map[cms.FDayMissionPackNo]*FDayMission
	HuntWantedQuests         *FHuntWantedQuests
	HuntWantedQuestDirtyFlag bool
	AchievementMap           map[cms.FAchvQuestPackNo]*FAchievement
	AchievementDirtyFlag     bool
}

type FAccReward struct {
	Row          *cms.FAccRewardPackRow `json:"-"`
	Point        int
	RewardedStep int
	RepeatCount  [cms.RepeatableAccRewardsMax]int32
}

type FEvent struct {
	Row     *cms.FEventTemplatePackRow
	Summon  *FSummonEvent
	Dungeon FDgEventExs
}

type FSummonEvent struct {
	Boards []*FSummonEventBoard
}

type FSummonEventBoard struct {
	Row        *cms.FSummonEventPackRow
	AccReward  FAccReward
	Slots      []co.FSummonEventSlot
	SelectedNo cms.FSummonEventItemNo
}

type FFestivalSchedule struct {
	Row          *cms.FFestivalScheduleRow
	ResetCounter int
	Score        int
	RewardedStep int // 1인 경우 첫 번째 보상을 받은 상황
}

type FQuestGroup struct {
	Row              *cms.FQuestPackRow
	Quests           []*FQuest
	QuestUpdatedTime time.Time
	AccReward        FAccReward
}

type FGuideQuest struct {
	Row   *cms.FGuideQuestRow
	Count int
	// 완료되면 바로 다음 가이드 퀘스트가 Row에 할당되기 때문에 마지막 가이드 퀘스트가 완료된 경우에만 true 가 된다
	Rewarded bool
}

type FDayMission struct {
	Row           *cms.FDayMissionPackRow
	Day           int
	DayAddedTime  time.Time
	ClearRewarded bool
	CreatedDt     time.Time
}

type FHuntWantedQuests struct {
	Quests           map[cms.FHuntWantedNo]*FHuntWantedQuest
	QuestUpdatedTime time.Time
}

type FAchievementQuest struct {
	Row   *cms.FAchvQuestRow `json:"-"`
	Lv    int                // 현재 레벨 (보상 받지 않은)
	Count int
}

type FAchievement struct {
	Row             *cms.FAchvQuestPackRow
	Quests          map[cms.FAchvQuestNo]*FAchievementQuest
	LastUpdatedTime time.Time
}

type FAchievementDiff struct {
	Row             *cms.FAchvQuestPackRow
	Quests          map[cms.FAchvQuestNo]int
	LastUpdatedTime time.Time
}

type FHuntWantedQuest struct {
	Row   *cms.FHuntWantedRow `json:"-"`
	State cms.EQuestState
	Count int
}

type FQuest struct {
	QuestNo cms.FQuestNo
	State   cms.EQuestState
	Count   int
}

type FPassAccum struct {
	Row              *cms.FPassPackRow
	PassLv           int
	AccReward        FAccReward
	Quests           []*FQuest
	QuestUpdatedTime time.Time
}

type FPass struct {
	Row            *cms.FPassPackRow
	LastRewardedLv int
	RewardedGroups []cms.FPassGroupNo
	Accum          FPassAccum
}

type FTrackDiff struct {
	JobQuest        *FQuestDiff
	QuestDomain     cms.EQuestDomain
	Festival        *FFestivalDiff
	Pass            *FPassDiff
	QuestGroup      *FQuestGroupDiff
	PlayTracks      map[string]int32
	GuideQuest      *FGuideQuest
	HuntWantedQuest *FHuntWantedQuests
	Achievement     map[cms.FAchvQuestPackNo]*FAchievementDiff
}

type FPendingTrackDiff struct {
	TrackingType cms.ETrackingType
	Cond1        int
	Cond2        int
	Added        int
}

type FFestivalDiff struct {
	ScheduleMap map[cms.FFestivalScheduleNo]*FFestivalSchedule
}

type FPassDiff struct {
	PassMap map[cms.FPassPackNo]*FPassAccum
}

type FQuestGroupDiff struct {
	QuestGroupMap map[cms.FQuestPackNo]*FQuestGroup
}

func NewTrack() *FTrack {
	return &FTrack{
		FestivalScheduleMap: make(map[cms.FFestivalScheduleNo]*FFestivalSchedule),
		EventMap:            make(map[cms.FEventTemplatePackNo]*FEvent),
		PassMap:             make(map[cms.FPassPackNo]*FPass),
		QuestGroupMap:       make(map[cms.FQuestPackNo]*FQuestGroup),
		PlayTracks:          make(map[string]int32),
		PlayTrackDirtyFlag:  false,
		GuideQuest:          &FGuideQuest{},
		DayMissionMap:       make(map[cms.FDayMissionPackNo]*FDayMission),
		HuntWantedQuests: &FHuntWantedQuests{
			Quests: make(map[cms.FHuntWantedNo]*FHuntWantedQuest),
		},
		HuntWantedQuestDirtyFlag: false,
		AchievementMap:           make(map[cms.FAchvQuestPackNo]*FAchievement),
		AchievementDirtyFlag:     false,
	}
}

func NewTrackDiff(s ISession, qd cms.EQuestDomain) *FTrackDiff {
	return &FTrackDiff{
		JobQuest:    NewQuestDiff(s),
		QuestDomain: qd,
		Festival: &FFestivalDiff{
			ScheduleMap: make(map[cms.FFestivalScheduleNo]*FFestivalSchedule),
		},
		Pass: &FPassDiff{
			PassMap: make(map[cms.FPassPackNo]*FPassAccum),
		},
		QuestGroup: &FQuestGroupDiff{
			QuestGroupMap: make(map[cms.FQuestPackNo]*FQuestGroup),
		},
		PlayTracks: make(map[string]int32),
		GuideQuest: &FGuideQuest{},
		HuntWantedQuest: &FHuntWantedQuests{
			Quests: make(map[cms.FHuntWantedNo]*FHuntWantedQuest),
		},
		Achievement: make(map[cms.FAchvQuestPackNo]*FAchievementDiff),
	}
}

// no event table yet, event is created when creating summon event
func NewEvent(row *cms.FEventTemplatePackRow, mySummon *FSummonEvent) *FEvent {
	return &FEvent{
		Row:    row,
		Summon: mySummon,
	}
}

func NewSummonEvent(board *FSummonEventBoard) *FSummonEvent {
	return &FSummonEvent{
		Boards: []*FSummonEventBoard{board},
	}
}

func NewDefaultFestivalSchedule(row *cms.FFestivalScheduleRow, serverId cms.FServerId) *FFestivalSchedule {
	resetContent, _ := cms.MapFestivalTypeToResetContent(row.FestivalPackNoRow.FestivalType)
	resetCounter := GServerResetCounter(serverId, resetContent)
	return &FFestivalSchedule{
		Row:          row,
		ResetCounter: resetCounter,
		Score:        0,
		RewardedStep: 0,
	}
}

func NewDefaultEvent(row *cms.FEventTemplatePackRow) *FEvent {
	mySummon := &FSummonEvent{
		Boards: make([]*FSummonEventBoard, 0, len(row.SummonTemplateNoRows)),
	}

	for _, templateRow := range row.SummonTemplateNoRows {
		summonRow := templateRow.SummonEventPackNoRow

		board := &FSummonEventBoard{
			Row: summonRow,
			AccReward: FAccReward{
				Row: summonRow.AccRewardPackNoRow,
			},
			Slots:      make([]co.FSummonEventSlot, len(summonRow.SummonEventNo)),
			SelectedNo: summonRow.SelectedNo,
		}
		mySummon.Boards = append(mySummon.Boards, board)
	}

	return &FEvent{
		Row:     row,
		Summon:  mySummon,
		Dungeon: make(FDgEventExs),
	}
}

func NewSummonEventBoard(row *cms.FSummonEventPackRow,
	accRewardJson, slotsJson string, selectedNo cms.FSummonEventItemNo) (*FSummonEventBoard, error) {

	board := &FSummonEventBoard{Row: row}

	board.AccReward.Row = row.AccRewardPackNoRow

	if err := json.Unmarshal([]byte(accRewardJson), &board.AccReward); err != nil {
		return nil, err
	}

	if err := json.Unmarshal([]byte(slotsJson), &board.Slots); err != nil {
		return nil, err
	}

	selectedRow := cms.SummonEventItem[selectedNo]
	if selectedRow == nil {
		return nil, fmt.Errorf("invalid selected no: %d", selectedNo)
	}
	if selectedRow.SummonEventItemPackNo != row.SelectedNoRow.SummonEventItemPackNo {
		return nil, fmt.Errorf("selected no %d does not belong to summon event pack %d",
			selectedNo, row.No)
	}
	board.SelectedNo = selectedNo

	return board, nil
}

func NewDefaultPass(row *cms.FPassPackRow) *FPass {
	return &FPass{
		Row:            row,
		LastRewardedLv: -1,
		RewardedGroups: []cms.FPassGroupNo{},
		Accum: FPassAccum{
			Row:    row,
			PassLv: 0,
			AccReward: FAccReward{
				Row: row.AccRewardPackNoRow,
			},
			Quests:           []*FQuest{},
			QuestUpdatedTime: time.Now(),
		},
	}
}

func NewDefaultQuestGroup(row *cms.FQuestPackRow) *FQuestGroup {
	ret := &FQuestGroup{
		Row:              row,
		Quests:           []*FQuest{},
		QuestUpdatedTime: time.Now(),
	}

	if row.AccRewardPackNoRow != nil {
		ret.AccReward = FAccReward{
			Row: row.AccRewardPackNoRow,
		}
	}

	return ret
}

func NewDefaultAchievement(row *cms.FAchvQuestPackRow) *FAchievement {
	return &FAchievement{
		Row:             row,
		Quests:          make(map[cms.FAchvQuestNo]*FAchievementQuest),
		LastUpdatedTime: time.Now(),
	}
}

func NewDefaultDayMission(row *cms.FDayMissionPackRow) *FDayMission {
	return &FDayMission{
		Row:           row,
		Day:           1,
		DayAddedTime:  time.Now(),
		ClearRewarded: false,
		CreatedDt:     time.Now(),
	}
}

func NewPassAccum(src *FPassAccum) *FPassAccum {
	accRewardCopy := FAccReward{
		Row:          src.AccReward.Row,
		Point:        src.AccReward.Point,
		RewardedStep: src.AccReward.RewardedStep,
		RepeatCount:  src.AccReward.RepeatCount,
	}

	questsCopy := make([]*FQuest, 0, len(src.Quests))
	for _, q := range src.Quests {
		questsCopy = append(questsCopy, &FQuest{
			QuestNo: q.QuestNo,
			State:   q.State,
			Count:   q.Count,
		})
	}

	dst := &FPassAccum{
		Row:              src.Row,
		PassLv:           src.PassLv,
		AccReward:        accRewardCopy,
		Quests:           questsCopy,
		QuestUpdatedTime: src.QuestUpdatedTime,
	}

	// 퀘스트 기록이 없는 경우 Quests 는 비어있고 기록이 하나라도 생기는 경우 전체 퀘스트를 넣어둔다
	if len(dst.Quests) == 0 && src.Row != nil && src.Row.QuestPackNoRow != nil {
		ResetQuestsForPass(dst)
	}

	return dst
}

func NewQuestGroup(src *FQuestGroup) *FQuestGroup {
	accRewardCopy := FAccReward{
		Row:          src.AccReward.Row,
		Point:        src.AccReward.Point,
		RewardedStep: src.AccReward.RewardedStep,
		RepeatCount:  src.AccReward.RepeatCount,
	}

	questsCopy := make([]*FQuest, 0, len(src.Quests))
	for _, q := range src.Quests {
		questsCopy = append(questsCopy, &FQuest{
			QuestNo: q.QuestNo,
			State:   q.State,
			Count:   q.Count,
		})
	}

	dst := &FQuestGroup{
		Row:              src.Row,
		AccReward:        accRewardCopy,
		Quests:           questsCopy,
		QuestUpdatedTime: src.QuestUpdatedTime,
	}

	// 퀘스트 기록이 없는 경우 Quests 는 비어있고 기록이 하나라도 생기는 경우 전체 퀘스트를 넣어둔다
	if len(dst.Quests) == 0 {
		ResetQuestsForQuestGroup(dst)
	}

	return dst
}

func NewPlayTracks(src map[string]int32) map[string]int32 {
	dst := make(map[string]int32, len(src))
	for k, v := range src {
		dst[k] = v
	}
	return dst
}

func ResetQuestsForPass(passAccum *FPassAccum) {
	passAccum.Quests = make([]*FQuest, 0, len(passAccum.Row.QuestPackNoRow.QuestNoRows))
	for _, questRow := range passAccum.Row.QuestPackNoRow.QuestNoRows {
		passAccum.Quests = append(passAccum.Quests, &FQuest{
			QuestNo: questRow.No,
			State:   cms.QuestStateInProgress,
			Count:   0,
		})
	}
}

func ResetQuestGroup(questGroup *FQuestGroup) {
	ResetQuestsForQuestGroup(questGroup)

	questGroup.AccReward = FAccReward{
		Row: questGroup.Row.AccRewardPackNoRow,
	}
}

func ResetQuestsForQuestGroup(questGroup *FQuestGroup) {
	questGroup.Quests = make([]*FQuest, 0, len(questGroup.Row.QuestNoRows))
	for _, questRow := range questGroup.Row.QuestNoRows {
		questGroup.Quests = append(questGroup.Quests, &FQuest{
			QuestNo: questRow.No,
			State:   cms.QuestStateInProgress,
			Count:   0,
		})
	}
}

func (this *FTrack) GetDungeon(evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) *FDgEventEx {
	event, ok := this.EventMap[evtTemplPackNo]
	if !ok {
		return nil
	}
	return event.Dungeon[evtCatNo]
}

func (this *FTrack) SetDgEvent(evt *FDgEventEx) error {
	event, ok := this.EventMap[evt.EvtTemplPackRow.No]
	if !ok {
		return fmt.Errorf("no matching event dungeon: %d, %d", evt.EvtTemplPackRow.No, evt.EvtCategoryRow.No)
	}
	event.Dungeon[evt.EvtCategoryRow.No] = evt
	return nil
}

func ToProtoDgEvent(evts FDgEventExs) []co.FDgEvent {
	ret := make([]co.FDgEvent, 0)
	for _, evt := range evts {
		ret = append(ret, *evt.ToProto())
	}
	return ret
}

func UpdatePassLvForNonAccum(s ISession, passPackNo cms.FPassPackNo) {
	pass, ok := s.Store().Track.PassMap[passPackNo]
	if !ok {
		return
	}
	passPackRow := cms.PassPack[passPackNo]
	freeGroup := passPackRow.PassGroupNoRows[0]
	if freeGroup == nil || len(freeGroup.PassNoRows) == 0 {
		return
	}

	switch pass.Row.PassType {
	case cms.PassTypeHeroLv:
		pass.Accum.PassLv = int(s.Store().Hero.LvRow.Lv)
	case cms.PassTypeDarkLv:
		pass.Accum.PassLv = s.Store().Hero.DarkLv
	case cms.PassTypeSummonWeaponLv:
		lv := GetWasSummonLv(s, cms.SummonCategoryTypeSummonWeapon)
		if lv == 0 {
			return
		}
		pass.Accum.PassLv = lv
	case cms.PassTypeSummonArmorLv:
		lv := GetWasSummonLv(s, cms.SummonCategoryTypeSummonArmor)
		if lv == 0 {
			return
		}
		pass.Accum.PassLv = lv
	case cms.PassTypeSummonSkillLv:
		lv := GetWasSummonLv(s, cms.SummonCategoryTypeSummonSkill)
		if lv == 0 {
			return
		}
		pass.Accum.PassLv = lv
	case cms.PassTypeSummonRelicLv:
		lv := GetWasSummonLv(s, cms.SummonCategoryTypeSummonRelic)
		if lv == 0 {
			return
		}
		pass.Accum.PassLv = lv
	default:
		return
	}

	lastPass := freeGroup.PassNoRows[len(freeGroup.PassNoRows)-1]

	if pass.Accum.PassLv > int(lastPass.Lv) {
		pass.Accum.PassLv = int(lastPass.Lv)
	}
	pass.Accum.AccReward.Point = pass.Accum.PassLv
}

func (this *FTrack) FlushDirty(userId cms.FUserId) {
	if this.PlayTrackDirtyFlag {
		this.PlayTrackDirtyFlag = false
		if err := GWdbUpdatePlayTrack(userId, this.PlayTracks); err != nil {
			this.PlayTrackDirtyFlag = true
			zapper.Error("Failed to update play track", "Error", err.Error(), "UserId", userId)
		}
	}

	if this.HuntWantedQuestDirtyFlag {
		this.HuntWantedQuestDirtyFlag = false
		if err := GWdbUpdateHuntWantedQuest(userId, this.HuntWantedQuests); err != nil {
			this.HuntWantedQuestDirtyFlag = true
			zapper.Error("Failed to update hunt wanted quest", "Error", err.Error(), "UserId", userId)
		}
	}

	if this.AchievementDirtyFlag {
		this.AchievementDirtyFlag = false
		if err := GWdbUpdateAchievement(userId, this.AchievementMap); err != nil {
			this.AchievementDirtyFlag = true
			zapper.Error("Failed to update achievement", "Error", err.Error(), "UserId", userId)
		}
	}
}

func IsConditionMet(trackingType cms.ETrackingType, cmsCond1, cmsCond2 int32, cond1, cond2 int) bool {
	// cond1 이 일치해야되는 형태
	switch trackingType {
	case cms.TrackingTypeGetItem:
		fallthrough
	case cms.TrackingTypeSpendItem:
		fallthrough
	case cms.TrackingTypeKillMonType:
		fallthrough
	case cms.TrackingTypeKillMonTypeAdv:
		fallthrough
	case cms.TrackingTypeKillMonTypeHunt:
		fallthrough
	case cms.TrackingTypeKillMonVariationPackNo:
		fallthrough
	case cms.TrackingTypeKillMonVariationPackNoAdv:
		fallthrough
	case cms.TrackingTypeKillMonVariationPackNoHunt:
		fallthrough
	case cms.TrackingTypeDgMainClear:
		fallthrough
	case cms.TrackingTypeDgEventClear:
		fallthrough
	case cms.TrackingTypeDgAntClear:
		fallthrough
	case cms.TrackingTypeGetTimeReward:
		fallthrough
	case cms.TrackingTypeSpendCash:
		fallthrough
	case cms.TrackingTypeSpendCashLike:
		fallthrough
	case cms.TrackingTypeShopBuy:
		return cmsCond1 == int32(cond1)
	}

	// min max 형태
	if cmsCond1 != 0 {
		if cond1 < int(cmsCond1) {
			return false
		}
		if cmsCond2 != 0 {
			if cond1 > int(cmsCond2) {
				return false
			}
		}
	} else if cmsCond2 != 0 {
		if cond1 > int(cmsCond2) {
			return false
		}
	}
	return true
}

func IsQuestConditionMet(questType cms.EQuestType, cmsCond1, cmsCond2 int32, cond1, cond2 int) bool {
	trackingType, ok := cms.MapQuestTypeToTrackingType(questType)
	if !ok {
		zapper.Error("Invalid quest type for tracking", "QuestType", questType)
		return false
	}

	return IsConditionMet(trackingType, cmsCond1, cmsCond2, cond1, cond2)
}

func GetWasSummonLv(s ISession, summonType cms.ESummonCategoryType) int {
	packRow := cms.SummonWasPackByType[summonType]
	if packRow == nil {
		return 0
	}

	wass := s.Store().Summon.Wass
	if int(packRow.PackIndex) >= len(wass) {
		return 0
	}

	return wass[packRow.PackIndex].Lv
}
*/
