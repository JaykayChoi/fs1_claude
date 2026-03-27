package genv

// FS1: 이전 프로젝트의 던전 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/proto/co"
	"time"
)

// 개미굴 던전
type FDgAntExs map[cms.FDgAntPackNo]*FDgAntEx
type FDgCampingRecoveryInfos map[cms.FMateNo]*FCampingRecoveryInfo
type FDgAntFacilities map[cms.FDgAnt04No]*FDgFacilityEx
type FDgTrainings map[cms.FDgTrainingNo]*co.FDgTraining
type FDgChallengeRewards map[cms.FChallengeRewardNo]co.FDgChallengeReward

// 메인 던전
type FDgMainExs map[cms.FDgMainCategoryNo]*FDgMainEx

type FDungeon struct {
	// 개미굴 던전
	Ants                 FDgAntExs
	CampingRecoveryInfos FDgCampingRecoveryInfos
	Trainings            FDgTrainings
	Facilities           FDgAntFacilities
	Shelter              *FDgShelterEx

	// 메인 던전
	Mains FDgMainExs

	// 길드 레이드
	GuildRaid *FDgGuildRaid

	// temporary
	RankingRaidStartTime time.Time
}

// 개미굴 던전
type FDgAntEx struct {
	// DB
	AntPackNo        cms.FDgAntPackNo
	StageNo          cms.FDgStageNo
	FinishedTime     time.Time
	DgScore          co.FDgScore
	ChallengeRewards FDgChallengeRewards
	DgQuest          map[int32]*co.FDgQuestEntry
	Campers          map[int32]*FCamper

	// battle stage
	CurrentStageRng *random.FGen

	// memory
	StartTime  time.Time
	AntPackRow *cms.FDgAntPackRow
	// memory & battle stage
	CurrentStageRow      *cms.FDgStageRow
	CurrentStageSpawns   []co.FSpawnWave
	IsDropItemCntBoosted bool
}

type FCamper struct {
	Slot        int32
	MateNo      cms.FMateNo
	StartedTime time.Time
	// memory only
	Mate          *FMate
	MateRow       *cms.FMateRow
	RewardItemCnt map[cms.FItemNo]*gconf.FItem
	Rng           *random.FGen
}

type FCampingRecoveryInfo struct {
	StartedTime  time.Time
	FinishedTime time.Time
}

type FDgFacilityEx struct {
	co.FDgFacility
	Row *cms.FDgAnt04Row
}

type FDgShelterAttrEx struct {
	co.FDgShelterAttr
	Row *cms.FDgAnt06Row
}

type FDgShelterEx struct {
	Concentration int32
	Attrs         map[cms.FDgAnt06No]*FDgShelterAttrEx
}

// 메인 던전
type FDgMainEx struct {
	MainCategoryRow *cms.FDgMainCategoryRow
	HighestStep     int32
	FinishedTime    time.Time
	Score           co.FDgScore

	// battle stage
	CurrentStageRng *random.FGen

	// memory
	CurCombatStep int32
	StartTime     time.Time
	// memory & battle stage
	CurrentStageRow    *cms.FDgStageRow
	CurrentStageSpawns []co.FSpawnWave
	FirstRewardItems   []*FItem
	ClearRewardItems   []*FItem
	Killed             *FMonKillInfo
}

// 이벤트 던전
type FDgEventEx struct {
	// DB
	EvtTemplPackRow *cms.FEventTemplatePackRow
	EvtCategoryRow  *cms.FDgEventCategoryRow
	HighestStep     int32
	FinishedTime    time.Time
	Score           co.FDgScore

	// battle stage
	CurrentStageRng *random.FGen

	// memory
	CurCombatStep int32
	StartTime     time.Time
	// memory & battle stage
	CurrentStageRow    *cms.FDgStageRow
	CurrentStageSpawns []co.FSpawnWave
	FirstRewardItems   []*FItem
	ClearRewardItems   []*FItem
	Killed             *FMonKillInfo
}

type FDgGuildRaid struct {
	GuildId             cms.FGuildId
	WeeklyResetCounter  int32
	GuildRaidRow        *cms.FGuildRaidRow
	SupportTokenCnt     int32
	CurAccDamage        float64
	WinAccDamage        float64
	LastWinGuildRaidRow *cms.FGuildRaidRow
	LastWinTime         time.Time
	RewardedRaidRow     *cms.FGuildRaidRow
	UnrewardedBossCnt   int32
	InGuildRank         []co.FGuildRaidScore
}

///////////////////////////////////////////////////////////////////////////////////
// 던전

func NewDungeon() *FDungeon {
	return &FDungeon{
		// 개미굴
		Ants:                 make(FDgAntExs),
		CampingRecoveryInfos: make(FDgCampingRecoveryInfos),
		Trainings:            make(FDgTrainings),
		Facilities:           make(FDgAntFacilities),
		Shelter:              NewDgShelterEx(),

		// 메인던전
		Mains: make(FDgMainExs),
	}
}

func (this *FDungeon) SetAnt(dgAnt *FDgAntEx) {
	this.Ants[dgAnt.AntPackNo] = dgAnt
}

func (this *FDungeon) SetMain(dgMain *FDgMainEx) {
	this.Mains[dgMain.MainCategoryRow.No] = dgMain
}

func (this *FDungeon) ClearTrainings() {
	this.Trainings = make(FDgTrainings)
}

func (this *FDungeon) ClearFacilities() {
	this.Facilities = make(FDgAntFacilities)
}

func (this *FDungeon) ToProtoAntChallengeRewards() []co.FDgAntChallengeReward {
	ret := make([]co.FDgAntChallengeReward, 0)

	antPackNos := []cms.FDgAntPackNo{cms.FreyjaMAntPackNo, cms.FreyjaPAntPackNo}
	for _, antPackNo := range antPackNos {
		ant := this.Ants[antPackNo]
		if ant == nil {
			continue
		}
		ret = append(ret, ant.ToProtoAntChannelReward())
	}

	return ret
}

func (this *FDungeon) IsRankingRaidTimeout() bool {
	timeoutDuration := time.Duration(gconf.Var().RankingRaidTimeoutSec) * time.Second
	return time.Since(this.RankingRaidStartTime) > timeoutDuration
}

///////////////////////////////////////////////////////////////////////////////////
// 개미굴 던전

func NewAnt(antPackNo cms.FDgAntPackNo) *FDgAntEx {
	antPackRow := cms.DgAntPack[antPackNo]
	ret := &FDgAntEx{
		AntPackNo:        antPackRow.No,
		AntPackRow:       antPackRow,
		DgQuest:          make(map[int32]*co.FDgQuestEntry),
		Campers:          make(map[int32]*FCamper),
		ChallengeRewards: make(FDgChallengeRewards),
		CurrentStageRng:  random.NewUnlocked(),
	}
	ret.Reset()
	return ret
}

func NewCamper(slot int32, mate *FMate) *FCamper {
	return &FCamper{
		Slot:          slot,
		MateNo:        mate.No,
		Mate:          mate,
		MateRow:       cms.Mate[mate.No],
		RewardItemCnt: make(map[cms.FItemNo]*gconf.FItem),
		Rng:           random.NewUnlocked(),
	}
}

// Mate는 나중에 따로 설정해야 함
func NewCamperWithMateNo(slot int32, mateNo cms.FMateNo) *FCamper {
	return &FCamper{
		Slot:          slot,
		MateNo:        mateNo,
		Mate:          nil,
		MateRow:       cms.Mate[mateNo],
		RewardItemCnt: make(map[cms.FItemNo]*gconf.FItem),
		Rng:           random.NewUnlocked(),
	}
}

func NewDgShelterEx() *FDgShelterEx {
	return &FDgShelterEx{
		Attrs: make(map[cms.FDgAnt06No]*FDgShelterAttrEx),
	}
}

func (this *FDgAntExs) ToProtoAntScores() []co.FDgAntScore {
	ret := make([]co.FDgAntScore, 0)
	for _, ant := range *this {
		if ant.DgScore.HighestScore > 0 {
			cand := co.FDgAntScore{
				AntPackNo: ant.AntPackNo,
				Score:     ant.DgScore,
			}
			ret = append(ret, cand)
		}
	}
	return ret
}

func (this *FDgAntExs) ToProtoAntQuests() []co.FDgAntQuest {
	ret := make([]co.FDgAntQuest, 0)
	for _, ant := range *this {
		if ant.DgQuest == nil {
			continue
		}
		if len(ant.DgQuest) == 0 {
			continue
		}
		antQuest := co.FDgAntQuest{
			AntPackNo:    ant.AntPackNo,
			QuestEntries: ant.ToProtoDgQuestEntries(),
		}
		ret = append(ret, antQuest)
	}
	return ret
}

func (this *FDgAntExs) ToProtoAntCampers() []co.FDgAntCamper {
	ret := make([]co.FDgAntCamper, 0)
	for _, ant := range *this {
		for _, camper := range ant.Campers {
			antCamper := co.FDgAntCamper{
				AntPackNo: ant.AntPackNo,
				Camper:    camper.ToProto(),
			}
			ret = append(ret, antCamper)
		}
	}
	return ret
}

func (this *FDgAntExs) ToProtoCampers() []co.FDgCamper {
	ret := make([]co.FDgCamper, 0)
	for _, ant := range *this {
		for _, camper := range ant.Campers {
			ret = append(ret, camper.ToProto())
		}
	}
	return ret
}

func (this *FDgAntEx) Reset() {
	this.StartTime = time.Now()
	this.FinishedTime = time.Time{}
}

func (this *FDgAntEx) GetQuestEntry(state int32) *co.FDgQuestEntry {
	dbSlot := cms.GetDgAnt03RewardDbSlot(state)
	if dbSlot < 0 {
		return nil
	}
	return this.DgQuest[dbSlot]
}

func (this *FDgAntEx) SetQuestEntry(state int32, qEntry *co.FDgQuestEntry) {
	dbSlot := cms.GetDgAnt03RewardDbSlot(state)
	if dbSlot < 0 {
		return
	}
	this.DgQuest[dbSlot] = qEntry
}

func (this *FDgAntEx) UpdateQuestEntry(state int32, step int32, count int32) {
	dbSlot := cms.GetDgAnt03RewardDbSlot(state)
	if dbSlot < 0 {
		return
	}
	this.DgQuest[dbSlot].Step = step
	this.DgQuest[dbSlot].Count = count
}

func (this *FDgAntEx) ToProtoDgQuestEntries() []co.FDgQuestEntry {
	ret := make([]co.FDgQuestEntry, 0)

	for _, q := range this.DgQuest {
		ret = append(ret, *q)
	}
	return ret
}

func (this *FDgAntEx) ToProtoAntChannelReward() co.FDgAntChallengeReward {
	ret := co.FDgAntChallengeReward{
		AntPackNo: this.AntPackNo,
		HighestLv: this.DgScore.HighestLv,
	}
	for _, cand := range this.ChallengeRewards {
		ret.ChallengeRewards = append(ret.ChallengeRewards, cand)
	}

	return ret
}

func (this *FDgAntEx) RefreshChallengeRewards() {
	if !cms.IsQueenDgAnt(this.AntPackNo) {
		return
	}

	if this.DgScore.HighestLv <= 0 {
		this.DgScore.HasPendingRewards = false
		this.ChallengeRewards = make(FDgChallengeRewards)
		return
	}

	nonRewarded := make([]cms.FChallengeRewardNo, 0)

	if this.AntPackRow.ChallengeRewardPackNoRow != nil {
		for _, row := range this.AntPackRow.ChallengeRewardPackNoRow.ChallengeRewardNoRows {
			if row.Lv > this.DgScore.HighestLv {
				break
			}

			// 기존에 없으면 완료 안된 상태로 추가
			if cand, ok := this.ChallengeRewards[row.No]; !ok {
				this.ChallengeRewards[row.No] = co.FDgChallengeReward{
					No:       row.No,
					Rewarded: false,
				}
				nonRewarded = append(nonRewarded, row.No)
			} else {
				if !cand.Rewarded {
					nonRewarded = append(nonRewarded, row.No)
				}
			}
		}
	}

	this.DgScore.HasPendingRewards = len(nonRewarded) > 0
}

func (this *FCamper) ToProto() co.FDgCamper {
	return co.FDgCamper{
		Slot:      this.Slot,
		MateNo:    this.MateNo,
		StartedUs: cms.FI64Id(this.StartedTime.Unix()),
	}
}

func (this *FDgShelterEx) ToProto() co.FDgShelter {
	ret := co.FDgShelter{
		Concentration: this.Concentration,
	}
	for _, attr := range this.Attrs {
		ret.Attrs = append(ret.Attrs, attr.FDgShelterAttr)
	}
	return ret
}

func (this *FDgChallengeRewards) GetRewardedNos() []cms.FChallengeRewardNo {
	ret := make([]cms.FChallengeRewardNo, 0)

	for _, rward := range *this {
		if rward.Rewarded {
			ret = append(ret, rward.No)
		}
	}
	return ret
}

///////////////////////////////////////////////////////////////////////////////////
// 메인 던전

func NewDgMainEx(mainCategoryRow *cms.FDgMainCategoryRow) *FDgMainEx {
	ret := &FDgMainEx{
		MainCategoryRow: mainCategoryRow,
		CurrentStageRng: random.NewUnlocked(),
		CurCombatStep:   1,
	}
	ret.ClearStage()
	return ret
}

func (this *FDgMainEx) ClearStage() {
	this.CurrentStageRow = nil
	this.CurrentStageSpawns = make([]co.FSpawnWave, 0)
	this.FinishedTime = time.Time{}
}

func (this *FDgMainEx) PrepareRewards(s ISession) {
	this.FirstRewardItems = make([]*FItem, 0)
	this.ClearRewardItems = make([]*FItem, 0)
	this.Killed = &FMonKillInfo{
		KilledMonsters: make(FMonToFoundMap),
		ItemDiff:       NewItemDiffWithRng(this.CurrentStageRng),
		TrackDiff:      NewTrackDiff(s, cms.QuestDomainDgMain),
	}
}

func (this *FDgMainEx) GetStageNo() cms.FDgStageNo {
	if this.CurrentStageRow == nil {
		return cms.DgStageNoInvalid
	}
	return this.CurrentStageRow.No
}

func (this *FDgMainEx) ToProto() *co.FDgMain {
	return &co.FDgMain{
		MainCatNo:   this.MainCategoryRow.No,
		HighestStep: this.HighestStep,
		StageNo:     this.GetStageNo(),
		Score:       this.Score,
	}
}

func (this *FDgMainExs) ToProto() []co.FDgMain {
	ret := make([]co.FDgMain, 0)

	for _, dg := range *this {
		ret = append(ret, *dg.ToProto())
	}
	return ret
}

func FromProtoDgMain(src co.FDgMain) *FDgMainEx {
	ret := &FDgMainEx{
		CurrentStageRng: random.NewUnlocked(),
		HighestStep:     src.HighestStep,
		Score:           src.Score,
		CurCombatStep:   src.HighestStep,
	}
	if row, ok := cms.DgMainCategory[cms.FDgMainCategoryNo(src.MainCatNo)]; ok {
		ret.MainCategoryRow = row
	}
	if row, ok := cms.DgStage[src.StageNo]; ok {
		ret.CurrentStageRow = row
	}

	return ret
}

func (this *FDgMainExs) FromProto(src []co.FDgMain) {
	clear(*this)
	for _, dgMain := range src {
		(*this)[dgMain.MainCatNo] = FromProtoDgMain(dgMain)
	}
}

///////////////////////////////////////////////////////////////////////////////////
// 이벤트 던전

func NewDgEventEx(evtTemplPackRow *cms.FEventTemplatePackRow, evtCatRow *cms.FDgEventCategoryRow) *FDgEventEx {
	ret := &FDgEventEx{
		EvtTemplPackRow: evtTemplPackRow,
		EvtCategoryRow:  evtCatRow,
		CurrentStageRng: random.NewUnlocked(),
		CurCombatStep:   1,
	}
	ret.ClearStage()
	return ret
}

func (this *FDgEventEx) ClearStage() {
	this.CurrentStageRow = nil
	this.CurrentStageSpawns = make([]co.FSpawnWave, 0)
	this.FinishedTime = time.Time{}
}

func (this *FDgEventEx) PrepareRewards(s ISession) {
	this.FirstRewardItems = make([]*FItem, 0)
	this.ClearRewardItems = make([]*FItem, 0)
	this.Killed = &FMonKillInfo{
		KilledMonsters: make(FMonToFoundMap),
		ItemDiff:       NewItemDiffWithRng(this.CurrentStageRng),
		TrackDiff:      NewTrackDiff(s, cms.QuestDomainDgMain),
	}
}

func (this *FDgEventEx) GetStageNo() cms.FDgStageNo {
	if this.CurrentStageRow == nil {
		return cms.DgStageNoInvalid
	}
	return this.CurrentStageRow.No
}

func (this *FDgEventEx) ToProto() *co.FDgEvent {
	return &co.FDgEvent{
		EvtCatNo:    this.EvtCategoryRow.No,
		StageNo:     this.GetStageNo(),
		HighestStep: this.HighestStep,
		Score:       this.Score,
	}
}
*/
