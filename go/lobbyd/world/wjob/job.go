package wjob

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/binary"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
)

var gErrNoJobQuestPack = errors.New("no job quest pack")
var gErrInvalidQuestPackState = errors.New("invalid quest pack state")

func InitActiveQuestPacks(myJob *genv.FJob) error {
	var err error

	myJob.GirlQuestPack, err = findActiveQuestPack(myJob, myJob.GirlJobRow)
	if err != nil {
		return fmt.Errorf("girl active job quest: %w", gErrNoJobQuestPack)
	}

	myJob.LordQuestPack, err = findActiveQuestPack(myJob, myJob.LordJobRow)
	if err != nil {
		return fmt.Errorf("lord active job quest: %w", gErrNoJobQuestPack)
	}

	return nil
}

func FindUnlockedQuestPack(myJob *genv.FJob, packNo cms.FJobQuestPackNo) *genv.FJobQuestPack {
	for _, pack := range myJob.UnlockedQuestPacks {
		if pack == nil {
			continue
		}
		if pack.Row.No == packNo {
			return pack
		}
	}
	return nil
}

func IndexEmptyUnlockedQuestPack(myJob *genv.FJob) int {
	for i, pack := range myJob.UnlockedQuestPacks {
		if pack == nil {
			return i
		}
	}
	return -1
}

func FindActiveStep(questPack *genv.FJobQuestPack) int {
	for i, quest := range questPack.Quests {
		questRow := questPack.Row.JobQuestNoRows[i]
		if quest.State != cms.QuestStateRewarded {
			return int(questRow.JobQuestStep)
		}
	}
	return -1
}

// first return value should not be nil, nil indicates error
// second return value isn't nil only if quest pack is unlocked
func GetJobByStance(myJob *genv.FJob, stance cms.EHeroStance) (*cms.FJobRow, *genv.FJobQuestPack) {
	var jobRow *cms.FJobRow
	var questPack *genv.FJobQuestPack

	if stance == cms.HeroStanceGirl {
		jobRow = myJob.GirlJobRow
		questPack = myJob.GirlQuestPack
	} else if stance == cms.HeroStanceLord {
		jobRow = myJob.LordJobRow
		questPack = myJob.LordQuestPack
	} else {
		return nil, nil
	}

	return jobRow, questPack
}

func GetAwakEntry(myAwak *genv.FJobAwak, no cms.FJobAwakeningNo) (int, *genv.FJobAwakEntry) {
	for i, entry := range myAwak.Entries {
		if entry.Row.No == no {
			return i, entry
		}
	}
	return -1, nil
}

func GetAwakAttrGroup(myAwak *genv.FJobAwak, no cms.FJobAwakAttrGroupNo) *genv.FJobAwakAttrGroup {
	for _, group := range myAwak.Groups {
		if group.Row.No == no {
			return group
		}
	}
	return nil
}

func FindAwakEntriesToOpen(myAwak *genv.FJobAwak, myJob *genv.FJob) []int {
	indices := make([]int, 0)
	for i, entry := range myAwak.Entries {
		if entry.IsOpened {
			continue
		}
		if CanUseAwakEntryByStance(entry, myJob) {
			indices = append(indices, i)
		}
	}
	return indices
}

func CanUseAwakEntryByStance(entry *genv.FJobAwakEntry, myJob *genv.FJob) bool {
	switch entry.Row.CondHeroStance {
	case cms.CondHeroStanceAll:
		return true
	case cms.CondHeroStanceGirl:
		return myJob.GirlJobRow.RootJobNo == entry.Row.RootJobNo
	case cms.CondHeroStanceLord:
		return myJob.LordJobRow.RootJobNo == entry.Row.RootJobNo
	}
	return false
}

func HasAwakAllOpenedSlots(myAwak *genv.FJobAwak) bool {
	slots := make([]bool, cms.MaxJobAwakSlots)

	for _, entry := range myAwak.Entries {
		if entry.IsOpened {
			slots[entry.Row.SlotSeq-1] = true
		}
	}

	for _, slot := range slots {
		if !slot {
			return false
		}
	}

	return true
}

func ApplyQuest(myJob *genv.FJob, dbQuest *wdb.FJobQuestToSave) {
	pack := myJob.UnlockedQuestPacks[dbQuest.ColIndex]
	myJob.DbQuestStates[dbQuest.ColIndex] = dbQuest.State
	copy(myJob.DbQuestCounts[dbQuest.ColIndex], dbQuest.Count[:])

	quest := pack.Quests[dbQuest.QuestIndex]
	quest.State = dbQuest.StoreState
	quest.Count = dbQuest.StoreCount
}

func PrepareDbQuestToSave(userId cms.FUserId, pack *genv.FJobQuestPack,
	index int, state cms.EQuestState, count uint16) *wdb.FJobQuestToSave {

	dbQuest := &wdb.FJobQuestToSave{
		UserId:     userId,
		ColIndex:   pack.Index,
		QuestIndex: index,
		StoreState: state,
		StoreCount: count,
	}

	dbState := genv.NewQuestPackState(pack.Row.No)
	dbCounts := dbQuest.Count[:]

	for i, quest := range pack.Quests {
		genv.PutQuestStateCount(i, quest.State, quest.Count, &dbState, dbCounts)
	}
	genv.PutQuestStateCount(index, state, count, &dbState, dbCounts)

	dbQuest.State = dbState
	return dbQuest
}

func PrepareDbPromote(userId cms.FUserId, myJob *genv.FJob, fromQuestPack *genv.FJobQuestPack,
	fromJobRow *cms.FJobRow, toJobRow *cms.FJobRow) *wdb.FJobToPromote {

	var fromColIndex, toColIndex int
	newlyUnlocked := false
	questState := uint64(0)

	stateAll := myJob.DbQuestStateAll
	packRow := toJobRow.JobQuestPackNoRow
	packState := myJob.QuestPackStates[packRow.PackIndex]
	genv.PutQuestStateAll(&stateAll,
		fromJobRow.JobQuestPackNoRow.PackIndex, cms.JobQuestPackStateComplete)

	if fromQuestPack == nil {
		fromColIndex = -1
	} else {
		fromColIndex = fromQuestPack.Index
	}

	switch packState {
	case cms.JobQuestPackStateLocked:
		if fromColIndex == -1 {
			toColIndex = IndexEmptyUnlockedQuestPack(myJob)
			if toColIndex == -1 {
				panic(fmt.Sprintf("no empty unlocked quest pack for UserId %d", userId))
			}
		} else {
			toColIndex = fromColIndex
		}
		questState = genv.NewQuestPackState(packRow.No)
		newlyUnlocked = true
		genv.PutQuestStateAll(&stateAll, packRow.PackIndex, cms.JobQuestPackStateUnlocked)
	case cms.JobQuestPackStateUnlocked:
		questPack := FindUnlockedQuestPack(myJob, packRow.No)
		toColIndex = questPack.Index
		newlyUnlocked = false
	case cms.JobQuestPackStateComplete:
		toColIndex = -1
		newlyUnlocked = false
	}

	var girlJobRow, lordJobRow *cms.FJobRow

	if toJobRow.HeroStance == cms.HeroStanceGirl {
		girlJobRow = toJobRow
		lordJobRow = myJob.LordJobRow
	} else {
		girlJobRow = myJob.GirlJobRow
		lordJobRow = toJobRow
	}

	return &wdb.FJobToPromote{
		UserId:        userId,
		GirlJobRow:    girlJobRow,
		LordJobRow:    lordJobRow,
		StateAll:      stateAll,
		FromColIndex:  fromColIndex,
		ToColIndex:    toColIndex,
		QuestState:    questState,
		NewlyUnlocked: newlyUnlocked,
		FromJobRow:    fromJobRow,
	}
}

func ApplyPromote(myJob *genv.FJob, dbPromote *wdb.FJobToPromote) {
	myJob.GirlJobRow = dbPromote.GirlJobRow
	myJob.LordJobRow = dbPromote.LordJobRow

	fromPackIndex := dbPromote.FromJobRow.JobQuestPackNoRow.PackIndex
	myJob.QuestPackStates[fromPackIndex] = cms.JobQuestPackStateComplete
	myJob.DbQuestStateAll = dbPromote.StateAll

	if dbPromote.FromColIndex != -1 {
		myJob.UnlockedQuestPacks[dbPromote.FromColIndex] = nil
		myJob.DbQuestStates[dbPromote.FromColIndex] = 0
		counts := myJob.DbQuestCounts[dbPromote.FromColIndex]
		for i := range counts {
			counts[i] = 0
		}
	}

	if dbPromote.NewlyUnlocked {
		pack, err := NewQuestPack(dbPromote.ToColIndex, dbPromote.QuestState, dbPromote.QuestCount[:])
		if err != nil {
			panic(fmt.Sprintf("new quest pack for UserId %d: %v", dbPromote.UserId, err))
		}
		myJob.QuestPackStates[pack.Row.PackIndex] = cms.JobQuestPackStateUnlocked
		myJob.UnlockedQuestPacks[dbPromote.ToColIndex] = pack
		myJob.DbQuestStates[dbPromote.ToColIndex] = dbPromote.QuestState
		copy(myJob.DbQuestCounts[dbPromote.ToColIndex], dbPromote.QuestCount[:])
	}

	if err := InitActiveQuestPacks(myJob); err != nil {
		panic(fmt.Sprintf("promote for UserId %d: %v", dbPromote.UserId, err))
	}
}

func PrepareDbReset(userId cms.FUserId, myJob *genv.FJob, fromJobRow *cms.FJobRow,
	itemDiff *genv.FItemDiff, myAwak *genv.FJobAwak) *wdb.FJobToReset {

	var toJobRow, girlJobRow, lordJobRow *cms.FJobRow

	if fromJobRow.HeroStance == cms.HeroStanceGirl {
		toJobRow = cms.InitialGirlJobRow
		girlJobRow = cms.InitialGirlJobRow
		lordJobRow = myJob.LordJobRow
	} else {
		toJobRow = cms.InitialLordJobRow
		girlJobRow = myJob.GirlJobRow
		lordJobRow = cms.InitialLordJobRow
	}

	var dbAwak *wdb.FJobAwakToSave
	if myAwak.EnchantCost > 0 {
		dbAwak = &wdb.FJobAwakToSave{
			UserId:       userId,
			State:        myAwak.DbState,
			Lv:           myAwak.DbLv,
			EnchantCount: myAwak.EnchantCount,
			EnchantCost:  0,
			IsLoaded:     myAwak.IsLoaded,
		}
		for i, group := range myAwak.Groups {
			if group.Lv > 1 {
				dbAwak.Lv[i] = 1
			}
		}
	}

	return &wdb.FJobToReset{
		UserId:     userId,
		GirlJobRow: girlJobRow,
		LordJobRow: lordJobRow,
		ItemDiff:   itemDiff,
		ToJobRow:   toJobRow,
		Awak:       dbAwak,
	}
}

func ApplyReset(myJob *genv.FJob, myAwak *genv.FJobAwak, dbReset *wdb.FJobToReset) {
	myJob.GirlJobRow = dbReset.GirlJobRow
	myJob.LordJobRow = dbReset.LordJobRow
	myJob.GirlQuestPack = nil
	myJob.LordQuestPack = nil

	if dbReset.Awak != nil {
		for i, group := range myAwak.Groups {
			lv := dbReset.Awak.Lv[i]
			group.Lv = int(lv)
			myAwak.DbLv[i] = lv
		}
		myAwak.EnchantCost = 0
	}
}

func GetActiveQuestStepQuests(questPack *genv.FJobQuestPack) ([]*genv.FJobQuest, int) {
	activeStep := FindActiveStep(questPack)
	if activeStep == -1 {
		return questPack.Quests[:0], -1
	}

	start, end := cms.FindJobQuestStepRange(questPack.Row, activeStep)
	return questPack.Quests[start:end], start
}

func IncQuestCountToDiff(questPack *genv.FJobQuestPack, qt cms.EQuestType, count, cond1, cond2 int,
	diff *genv.FTrackDiff) {

	if questPack == nil {
		return
	}

	quests, startIndex := GetActiveQuestStepQuests(questPack)

	for i, quest := range quests {
		if quest.State != cms.QuestStateInProgress {
			continue
		}

		questRow := questPack.Row.JobQuestNoRows[startIndex+i]
		if questRow.QuestType != qt {
			continue
		}

		if !genv.IsQuestConditionMet(qt, questRow.ConditionValue1, questRow.ConditionValue2, cond1, cond2) {
			continue
		}

		existing := diff.JobQuest.FindJob(questRow.No)
		if existing == nil {
			elem := newQuestDiffElem(quest, questRow, count, questPack)
			diff.JobQuest.Jobs = append(diff.JobQuest.Jobs, elem)
			continue
		}

		if existing.State != cms.QuestStateInProgress {
			continue
		}

		updateQuestDiffElem(existing, questRow, count)
	}
}

func ApplyToQuest(myJob *genv.FJob, diff *genv.FQuestDiff) {
	if len(diff.Jobs) == 0 {
		return
	}

	for _, src := range diff.Jobs {
		dst := src.QuestPack.Quests[src.QuestIndex]
		dst.State = src.State
		dst.Count = src.Count
	}

	for i := range myJob.DbQuestStates {
		myJob.DbQuestStates[i] = diff.JobQuestStates[i]
		copy(myJob.DbQuestCounts[i], diff.JobQuestCounts[i][:])
	}
}

func QuestDiffToProto(diff *genv.FQuestDiff) []co.FJobQuest {
	if diff == nil {
		return nil
	}
	if len(diff.Jobs) == 0 {
		return nil
	}

	dst := make([]co.FJobQuest, len(diff.Jobs))
	for i := range diff.Jobs {
		dst[i] = diff.Jobs[i].FJobQuest
	}

	return dst
}

func NewQuestPack(index int, state uint64, count []byte) (*genv.FJobQuestPack, error) {
	// read 5 highest bits from state
	packNo := cms.FJobQuestPackNo(state >> 59)
	if packNo.IsInvalid() {
		return nil, nil
	}

	packRow := cms.JobQuestPack[packNo]
	if packRow == nil {
		return nil, fmt.Errorf("%d: db quest pack not found", packNo)
	}

	quests := make([]*genv.FJobQuest, 0, len(packRow.JobQuestNoRows))
	for i := range packRow.JobQuestNoRows {
		qs := cms.EQuestState(state & 0x3)
		if !cms.IsValidQuestState(int32(qs)) {
			return nil, fmt.Errorf("pack %d index %d invalid job quest no state: %d", packRow.No, i, qs)
		}

		count := binary.LittleEndian.Uint16(count[i*2 : i*2+2])
		quest := &genv.FJobQuest{
			State: qs,
			Count: count,
		}
		quests = append(quests, quest)
		state >>= 2
	}

	return &genv.FJobQuestPack{
		Index:  index,
		Row:    packRow,
		Quests: quests,
	}, nil
}

func PrepareDbOpenAwak(userId cms.FUserId, myAwak *genv.FJobAwak, entryIndex int,
	itemDiff *genv.FItemDiff) *wdb.FJobAwakToSave {

	entry := myAwak.Entries[entryIndex]

	dbAwak := &wdb.FJobAwakToSave{
		UserId:       userId,
		State:        myAwak.DbState | (1 << entryIndex),
		Lv:           myAwak.DbLv,
		EnchantCount: myAwak.EnchantCount,
		EnchantCost:  myAwak.EnchantCost,
		IsLoaded:     myAwak.IsLoaded,
		EntryIndex:   entryIndex,
		ItemDiff:     itemDiff,
	}

	for _, group := range entry.Groups {
		dbAwak.Lv[group.Row.GroupIndex] = 1
	}

	return dbAwak
}

func ApplyOpenAwak(myAwak *genv.FJobAwak, dbAwak *wdb.FJobAwakToSave) {
	entry := myAwak.Entries[dbAwak.EntryIndex]
	entry.IsOpened = true

	for _, group := range entry.Groups {
		lv := dbAwak.Lv[group.Row.GroupIndex]
		group.Lv = int(lv)
		myAwak.DbLv[group.Row.GroupIndex] = lv
	}

	myAwak.DbState = dbAwak.State
	myAwak.IsLoaded = true
}

func PrepareDbEnchantAwak(userId cms.FUserId, myAwak *genv.FJobAwak, entryIndex int,
	cost int, itemDiff *genv.FItemDiff) *wdb.FJobAwakToSave {

	entry := myAwak.Entries[entryIndex]

	dbAwak := &wdb.FJobAwakToSave{
		UserId:       userId,
		State:        myAwak.DbState,
		Lv:           myAwak.DbLv,
		EnchantCount: myAwak.EnchantCount + 1,
		EnchantCost:  myAwak.EnchantCost + cost,
		IsLoaded:     myAwak.IsLoaded,
		EntryIndex:   entryIndex,
		ItemDiff:     itemDiff,
	}

	for _, group := range entry.Groups {
		dbAwak.Lv[group.Row.GroupIndex] += 1
	}

	return dbAwak
}

func ApplyEnchantAwak(myAwak *genv.FJobAwak, dbAwak *wdb.FJobAwakToSave) {
	entry := myAwak.Entries[dbAwak.EntryIndex]

	for _, group := range entry.Groups {
		lv := dbAwak.Lv[group.Row.GroupIndex]
		group.Lv = int(lv)
		myAwak.DbLv[group.Row.GroupIndex] = lv
	}

	myAwak.EnchantCount = dbAwak.EnchantCount
	myAwak.EnchantCost = dbAwak.EnchantCost
}

func findActiveQuestPack(myJob *genv.FJob, jobRow *cms.FJobRow) (*genv.FJobQuestPack, error) {
	state := myJob.QuestPackStates[jobRow.JobQuestPackNoRow.PackIndex]
	if state == cms.JobQuestPackStateUnlocked {
		pack := FindUnlockedQuestPack(myJob, jobRow.JobQuestPackNo)
		if pack == nil {
			return nil, gErrNoJobQuestPack
		} else {
			return pack, nil
		}
	}
	if state == cms.JobQuestPackStateComplete {
		return nil, nil
	}

	return nil, gErrInvalidQuestPackState
}

func newQuestDiffElem(quest *genv.FJobQuest, row *cms.FJobQuestRow, count int,
	questPack *genv.FJobQuestPack) *genv.FJobQuestDiff {

	var newState cms.EQuestState
	var newCount uint16

	if int(quest.Count)+count >= int(row.QuestCount) {
		newState = cms.QuestStateComplete
		newCount = uint16(row.QuestCount)
	} else {
		newState = cms.QuestStateInProgress
		newCount = quest.Count + uint16(count)
	}

	return &genv.FJobQuestDiff{
		FJobQuest: co.FJobQuest{
			No:    row.No,
			State: newState,
			Count: newCount,
		},
		QuestPack:  questPack,
		QuestIndex: int(row.IndexInPack),
	}
}

func updateQuestDiffElem(quest *genv.FJobQuestDiff, row *cms.FJobQuestRow, count int) {
	if int(quest.Count)+count >= int(row.QuestCount) {
		quest.State = cms.QuestStateComplete
		quest.Count = uint16(row.QuestCount)
	} else {
		quest.Count = quest.Count + uint16(count)
	}
}
*/
