package world

import (
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
)

// type FKIllDelegate struct {
// 	s         genv.ISession
// 	itemDiff  *genv.FItemDiff
// 	trackDiff *genv.FTrackDiff
// }

type FItemApplyListener struct {
	s               genv.ISession
	diff            *genv.FItemDiff
	heroStatFlag    int
	contentStatFlag int
	// FS1: MapByEquipNo 등 미구현으로 count 비교 불가. 구현 시 아래 필드 복원.
	// countEquipItems     int
	// countSkillItems     int
	// countMateItems      int
	// countMateSkillItems int
}

// var gErrUnknownItem = errors.New("unknown item")
// var gErrCannotVerifyAdMob = errors.New("cannot verify admob notification")

// var gCpSubTypeToHeroStatFlag = [...]int{
// 	genv.UserStatFlagTalent,  // cms.CpSubTypeGirlTalent
// 	0,                        // cms.CpSubTypeGirlSkill
// 	genv.UserStatFlagEquip,   // cms.CpSubTypeGirlWeaponLook
// 	genv.UserStatFlagEquip,   // cms.CpSubTypeGirlAcc
// 	genv.UserStatFlagMaseki,  // cms.CpSubTypeGirlMaseki
// 	genv.UserStatFlagMastery, // cms.CpSubTypeGirlLumi
// 	genv.UserStatFlagTalent,  // cms.CpSubTypeLordTalent
// 	0,                        // cms.CpSubTypeLordSkill
// 	genv.UserStatFlagEquip,   // cms.CpSubTypeLordWeaponLook
// 	genv.UserStatFlagEquip,   // cms.CpSubTypeLordAcc
// 	genv.UserStatFlagMaseki,  // cms.CpSubTypeLordMaseki
// 	genv.UserStatFlagMastery, // cms.CpSubTypeLordLumi
// 	genv.UserStatFlagEquip,   // cms.CpSubTypeCostume
// 	0,                        // cms.CpSubTypeMate
// }

// var MagicDefaultEquip *cms.FEquipRow
// var PhysicalDefaultEquip *cms.FEquipRow
// var DefaultEquipNos [cms.EquipSlotTypeMax]cms.FEquipNo

// var gValidNicknameRegex *regexp.Regexp

func Init() error {
	// if err := initResetContents(); err != nil {
	// 	return err
	// }

	genv.GResetCounter = ResetCounter
	genv.GServerResetCounter = ServerResetCounter
	// genv.GConsumeAd = ConsumeAd
	// genv(L1) 는 wdb(L2) 를 import 할 수 없어 함수 변수로 주입 — FTrack.FlushDirty 가 사용
	genv.GWdbUpdatePlayTrack = wdb.UpdatePlayTracks
	// genv.GWdbUpdateHuntWantedQuest = wdb.UpdateHuntWantedQuest
	// genv.GWdbUpdateAchievement = wdb.UpdateAchievement

	witem.Init(NewItemApplyListener)
	wfacility.Init()
	wfleet.Init()
	wmail.Init()
	// prepareDefaultEquips()

	// if int(cms.UnlockTypeMax) != len(wunlock.GUnlockTypeCheckerFnArr) {
	// 	return fmt.Errorf("count of unlock type checkers is unexpected")
	// }

	// if len(gCpSubTypeToHeroStatFlag) != int(cms.CpSubTypeMax) {
	// 	return fmt.Errorf("count of cp sub type to hero stat flag is unexpected")
	// }

	// var err error
	// const koNicknamePattern = `^[a-zA-Z0-9가-힣]+$`
	// const globalNicknamePattern = `^[a-zA-Z0-9가-힣ぁ-んァ-ヶー一-鿿㐀-䷿áéíóúüñÁÉÍÓÚÜÑ]+$`

	// if gconf.GameRule.UseGlobalNicknamePolicy {
	// 	gValidNicknameRegex, err = regexp.Compile(globalNicknamePattern)
	// } else {
	// 	gValidNicknameRegex, err = regexp.Compile(koNicknamePattern)
	// }
	// if err != nil {
	// 	return fmt.Errorf("failed to compile nickname regex: %w", err)
	// }

	return nil
}

func Shutdown() {
	// shutdownResetContents()
}

// func NewKillDelegate(s genv.ISession, questDomain cms.EQuestDomain, rng *random.FGen) *FKIllDelegate {
// 	return &FKIllDelegate{
// 		s:         s,
// 		itemDiff:  genv.NewItemDiffWithRng(rng),
// 		trackDiff: genv.NewTrackDiff(s, questDomain),
// 	}
// }

// func NewKillDelegateWithDiff(s genv.ISession, itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) *FKIllDelegate {
// 	return &FKIllDelegate{
// 		s:         s,
// 		itemDiff:  itemDiff,
// 		trackDiff: trackDiff,
// 	}
// }

func NewItemApplyListener(s genv.ISession, diff *genv.FItemDiff) witem.IApplyListener {
	return &FItemApplyListener{
		s:    s,
		diff: diff,
	}

	// countEquipItems := len(s.Store().Inven.MapByEquipNo)
	// countSkillItems := len(s.Store().Inven.MapBySkillItemNo)
	// countMateItems := len(s.Store().Inven.MapByMateNo)
	// countMateSkillItems := len(s.Store().Inven.MapByMateSkillNo)

	// return &FItemApplyListener{
	// 	s:                   s,
	// 	diff:                diff,
	// 	countEquipItems:     countEquipItems,
	// 	countSkillItems:     countSkillItems,
	// 	countMateItems:      countMateItems,
	// 	countMateSkillItems: countMateSkillItems,
	// }
}

// func ApplyKilledToStore(s *session.FSession, killed *genv.FMonKillInfo) {
// 	witem.ApplyToInventory(s, killed.ItemDiff)
// 	wtrack.ApplyTrackDiff(s, killed.TrackDiff)
// }

// // call ValidateWaveRecord to validate the packet before ProcKill
// func ValidateWaveRecord(spawns []co.FSpawnWave, records []co.FWaveRecord) error {
// 	//TODO: temporary until the client is fixed
// 	if len(spawns) < len(records) {
// 		return fmt.Errorf("wave count mimatch: spawns %d !=  records %d", len(spawns), len(records))
// 	}

// 	for i, wave := range records {
// 		//TODO: temporary until the client is fixed
// 		if len(wave.IsWin) > len(spawns[i].Monsters) {
// 			return fmt.Errorf("monster count overflow: spawns %d < records %d",
// 				len(spawns[i].Monsters), len(wave.IsWin))
// 		}
// 	}

// 	return nil
// }

// func ProcKill(s genv.ISession, qd cms.EQuestDomain, spawns []co.FSpawnWave,
// 	records []co.FWaveRecord, rng *random.FGen) *genv.FMonKillInfo {
// 	for i, wave := range records {
// 		for j, isWin := range wave.IsWin {
// 			if !isWin {
// 				spawns[i].Monsters[j].No = cms.MonNoInvalid
// 			}
// 		}
// 	}

// 	return wmon.ProcKill(spawns, NewKillDelegate(s, qd, rng))
// }

// func ProcKillWithKillInfo(s genv.ISession, qd cms.EQuestDomain, spawns []co.FSpawnWave,
// 	records []co.FWaveRecord, rng *random.FGen, killed *genv.FMonKillInfo, finalize bool) {
// 	for i, wave := range records {
// 		for j, isWin := range wave.IsWin {
// 			if !isWin {
// 				spawns[i].Monsters[j].No = cms.MonNoInvalid
// 			}
// 		}
// 	}

// 	wmon.ProcKillImpl(spawns, NewKillDelegateWithDiff(s, killed.ItemDiff, killed.TrackDiff), killed, finalize)
// }

// func MakeEmptyReward(s *session.FSession, reward *co.FReward) {
// 	reward.Lv = s.Store().User.LvRow.Lv
// }

// func MakeReward(s *session.FSession, killed *genv.FMonKillInfo, reward *co.FReward) {
// 	MakeRewardBasic(s, killed.ItemDiff, reward)
// 	reward.JobQuests = wjob.QuestDiffToProto(killed.TrackDiff.JobQuest)
// }

// func MakeRewardEx(s *session.FSession, killed *genv.FMonKillInfo, reward *co.FRewardEx) {
// 	reward.OkItemStatus = witem.DiffToProtoStatus(s, killed.ItemDiff, s.Store().Inven)
// 	reward.NgItems = killed.ItemDiff.OverflowItems
// 	reward.Lv = s.Store().User.LvRow.Lv
// 	reward.JobQuests = wjob.QuestDiffToProto(killed.TrackDiff.JobQuest)
// }

// func MakeRewardBasic(s *session.FSession, itemDiff *genv.FItemDiff, reward *co.FReward) {
// 	reward.OkItems = witem.ItemDiffToProtoItems(s, itemDiff)
// 	reward.NgItems = itemDiff.OverflowItems
// 	reward.Lv = s.Store().User.LvRow.Lv
// }

// func GetCommonByAdvType(advType cms.EAdvType, store *genv.FStore) *genv.FAdvCommon {
// 	if advType == cms.AdvTypeMate {
// 		return &store.MateReg.Adv.FAdvCommon
// 	}

// 	return &store.Adv.FAdvCommon
// }

// func CalcSummonCount(costRow *cms.FSummonCostRow, btnCount int32) int {
// 	count := costRow.SummonCountMin + btnCount
// 	count = num.Min(costRow.SummonCountMax, count)
// 	return int(count)
// }

// // when the API handles only exchange of items
// // db & inventory update is done in this call
// func ExchangeStackItemWithNo(c *gin.Context, s *session.FSession,
// 	fromItemNo cms.FItemNo, fromAmount int, toItemNo cms.FItemNo, toAmount int,
// 	itemDiff *genv.FItemDiff) bool {

// 	fromRow := cms.Item[fromItemNo]
// 	toRow := cms.Item[toItemNo]
// 	if fromRow == nil || toRow == nil {
// 		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrUnknownItem)
// 		return false
// 	}

// 	return ExchangeStackItem(c, s, fromRow, fromAmount, toRow, toAmount, itemDiff)
// }

// func ExchangeStackItem(c *gin.Context, s *session.FSession,
// 	fromItemRow *cms.FItemRow, fromAmount int, toItemRow *cms.FItemRow, toAmount int,
// 	itemDiff *genv.FItemDiff) bool {

// 	myInven := s.Store().Inven

// 	ig := myInven.MapByItemNo[fromItemRow.No]
// 	if ig == nil || ig.CanDecAmount(fromAmount) != nil {
// 		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
// 		return false
// 	}
// 	witem.ConsumeStackItemToDiff(ig.ToStackItem(), fromAmount, itemDiff)

// 	witem.IncItemGroupToDiff(s, &genv.FItem{
// 		Row:    toItemRow,
// 		Amount: toAmount,
// 	}, itemDiff)

// 	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
// 		rtutil.JsonSerrFull(c, err)
// 		return false
// 	}

// 	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
// 		rtutil.JsonSerr(c, serr.CodeInsufficientHuntCost)
// 		return false
// 	}

// 	witem.ApplyToInventory(s, itemDiff)
// 	return true
// }

// // only for stack item
// // error response is done in this call
// func NewConsumedItemDiff(c *gin.Context, s *session.FSession,
// 	costNo cms.FItemNo, costAmount int) *genv.FItemDiff {

// 	myInven := s.Store().Inven
// 	consumeItem := witem.GetStackable(myInven, costNo)
// 	if consumeItem == nil || consumeItem.GetAmount() < costAmount {
// 		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
// 		return nil
// 	}

// 	itemDiff := genv.NewItemDiff()
// 	witem.ConsumeStackItemToDiff(consumeItem, costAmount, itemDiff)
// 	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
// 		rtutil.JsonSerrFull(c, err)
// 		return nil
// 	}

// 	return itemDiff
// }

// // indicates that no preset is affected
// func NewInvalidCpSub() co.FCpSub {
// 	return co.FCpSub{Preset: -1}
// }

// func IsValidPresetName(name string) bool {
// 	len := int32(utf8.RuneCountInString(name))
// 	return len >= cms.PresetNameMinLength && len <= cms.PresetNameMaxLength
// }

// func PrepareDbCpSubTypeByContent(s genv.ISession, content cms.ECpContent,
// 	subType cms.ECpSubType, subPreset int32) *wdb.FCpSubTypeToSave {

// 	cpEntry := s.Store().User.GetCpEntryByContent(content)
// 	return &wdb.FCpSubTypeToSave{
// 		UserId:    s.UserId(),
// 		Entry:     cpEntry,
// 		SubType:   subType,
// 		SubPreset: subPreset,
// 	}
// }

// func PrepareDbCpSubTypeByPreset(s genv.ISession, preset int32,
// 	targetType cms.ECpSubType, targetVal int32) *wdb.FCpSubTypeToSave {

// 	cpEntry := s.Store().User.GetCpEntry(preset)
// 	return &wdb.FCpSubTypeToSave{
// 		UserId:    s.UserId(),
// 		Entry:     cpEntry,
// 		SubType:   targetType,
// 		SubPreset: targetVal,
// 	}
// }

// func PrepareDbCpContent(s genv.ISession, ctype cms.ECpContent,
// 	targetPreset int32) *wdb.FCpContentToSave {

// 	curEntry := s.Store().User.GetCpEntryByContent(ctype)
// 	targetEntry := s.Store().User.GetCpEntry(targetPreset)

// 	dbContent := &wdb.FCpContentToSave{
// 		UserId:  s.UserId(),
// 		Content: ctype,
// 		Entry:   targetEntry,
// 	}

// 	for i, subType := range wdb.GCpSubTypesToFill {
// 		if targetEntry.SubPresets[subType] != 0 {
// 			dbContent.SubPresets[i] = targetEntry.SubPresets[subType]
// 			continue
// 		}
// 		if curEntry.SubPresets[subType] == 0 {
// 			continue
// 		}
// 		dbContent.SubPresets[i] = curEntry.SubPresets[subType]
// 		dbContent.ShouldFill = true
// 	}

// 	return dbContent
// }

// func ApplyCpSubType(s genv.ISession, subType *wdb.FCpSubTypeToSave) {
// 	entry := subType.Entry
// 	entry.IsLoaded = true
// 	entry.SubPresets[subType.SubType] = subType.SubPreset

// 	flags := genv.UserStatFlagCp
// 	flags |= gCpSubTypeToHeroStatFlag[subType.SubType]

// 	SetHeroStatDirty(s, flags)
// }

// func ApplyCpToEquip(cpEntry *genv.FCpEntry, equip *genv.FEquip) {
// 	applyCpSubType := func(cpSubType cms.ECpSubType) {
// 		subPreset := cpEntry.SubPresets[cpSubType]
// 		if subPreset == 0 {
// 			return
// 		}

// 		equipNo := cms.FEquipNo(subPreset)
// 		equipRow := cms.Equip[equipNo]
// 		if equipRow == nil {
// 			return
// 		}
// 		switch cpSubType {
// 		case cms.CpSubTypeCostume:
// 			equip.EquipSlot[cms.EquipSlotTypeCostumeM].EffectNo = equipNo
// 			equip.EquipSlot[cms.EquipSlotTypeCostumeM].EffectRow = equipRow
// 			equip.EquipSlot[cms.EquipSlotTypeCostumeP].EffectNo = cms.EquipNoInvalid
// 			equip.EquipSlot[cms.EquipSlotTypeCostumeP].EffectRow = nil
// 		case cms.CpSubTypeGirlWeaponLook, cms.CpSubTypeLordWeaponLook:
// 			slotType := equipRow.EquipPackNoRow.Slot
// 			pairSlotType, err := getWeaponSlotOfLookPair(slotType)
// 			if err != nil {
// 				return
// 			}
// 			equip.EquipSlot[slotType].LookNo = equipNo
// 			equip.EquipSlot[slotType].LookRow = equipRow
// 			if slotType != pairSlotType {
// 				equip.EquipSlot[pairSlotType].LookNo = cms.EquipNoInvalid
// 				equip.EquipSlot[pairSlotType].LookRow = nil
// 			}
// 		case cms.CpSubTypeGirlAcc:
// 			equip.EquipSlot[cms.EquipSlotTypeAccM].EffectNo = equipNo
// 			equip.EquipSlot[cms.EquipSlotTypeAccM].EffectRow = equipRow
// 		case cms.CpSubTypeLordAcc:
// 			equip.EquipSlot[cms.EquipSlotTypeAccP].EffectNo = equipNo
// 			equip.EquipSlot[cms.EquipSlotTypeAccP].EffectRow = equipRow
// 		}
// 	}

// 	// 소녀의 무기 외형
// 	applyCpSubType(cms.CpSubTypeGirlWeaponLook)
// 	// 마왕의 무기 외형
// 	applyCpSubType(cms.CpSubTypeLordWeaponLook)
// 	// 소녀 코스튬 효과
// 	applyCpSubType(cms.CpSubTypeCostume)
// 	// 소녀 액세서리 효과
// 	applyCpSubType(cms.CpSubTypeGirlAcc)
// 	// 마왕 액세서리 효과
// 	applyCpSubType(cms.CpSubTypeLordAcc)
// }

// func ConsumeAd(s genv.ISession) error {
// 	if gconf.CheatBypassConsumeAd.Load() {
// 		return nil
// 	}

// 	if witem.HasContract(s.Store().Inven, cms.ItemNoAdRemover) {
// 		return nil
// 	}

// 	now := time.Now()

// 	myAd := s.Store().Ad
// 	if myAd == nil {
// 		// pass first ad consumption
// 		myAd = &genv.FAd{}
// 		s.Store().Ad = myAd
// 	}

// 	if myAd.AccCount < gconf.AdPassCount {
// 		updateAdVerified(myAd, now)
// 		return nil
// 	}

// 	if now.Sub(myAd.LastConsumedTime) > gconf.AdPassDuration {
// 		updateAdVerified(myAd, now)
// 		return nil
// 	}

// 	if !gconf.AdMob.Enabled {
// 		updateAdVerified(myAd, now)
// 		return nil
// 	}

// 	// admob verification
// 	accountIdStr := fmt.Sprintf("%d", s.AccountId())
// 	resp, err := admob.FetchAdMobTransactionInfo(accountIdStr)
// 	if err != nil {
// 		return fmt.Errorf("failed to verify admob: %w", err)
// 	}
// 	if len(resp.Data.Timestamp) == 0 {
// 		return fmt.Errorf("failed to verify admob: empty data")
// 	}
// 	timestamp, err := strconv.Atoi(resp.Data.Timestamp)
// 	if err != nil {
// 		return fmt.Errorf("failed to verify admob: %w", err)
// 	}

// 	adMobTime := time.UnixMilli(int64(timestamp))
// 	notiBeginTime := myAd.LastConsumedTime.Add(-gconf.AdNotiMargin)
// 	if adMobTime.Before(notiBeginTime) {
// 		return gErrCannotVerifyAdMob
// 	}
// 	if adMobTime.After(now) {
// 		return gErrCannotVerifyAdMob
// 	}
// 	updateAdVerified(myAd, now)
// 	return nil
// }

// func ConvertAdTicket2ItemTicket(s *session.FSession, adTicketRow *cms.FContentTicketRow,
// 	itemTicketRow *cms.FContentTicketRow, itemDiff *genv.FItemDiff) (*genv.FAdTicket, *genv.FItem, error) {
// 	myCheckIn := s.Store().CheckIn

// 	if adTicketRow == nil || adTicketRow.ContentTicketType != cms.ContentTicketTypeAdReset {
// 		return nil, nil, fmt.Errorf("invalid ContentTicketRow for ad")
// 	}
// 	if itemTicketRow == nil || itemTicketRow.TicketItemNoRow == nil {
// 		return nil, nil, fmt.Errorf("invalid ContentTicketRow for item")
// 	}
// 	if itemTicketRow.ContentTicketType != cms.ContentTicketTypeItemRegen && itemTicketRow.ContentTicketType != cms.ContentTicketTypeItemReset {
// 		return nil, nil, fmt.Errorf("non item type ticket: %d", itemTicketRow.No)
// 	}

// 	adTicket := genv.GetAdTicket(myCheckIn, adTicketRow.No)
// 	if adTicket == nil {
// 		return nil, nil, fmt.Errorf("no ad ticket: %d", adTicketRow.No)
// 	}

// 	targetItem := &genv.FItem{
// 		Row:    itemTicketRow.TicketItemNoRow,
// 		Amount: 1,
// 	}

// 	// 보유한 아이템 티켓 갯수가 0 일때만 변환 가능
// 	itemTicket := myCheckIn.MapByItemTicket[itemTicketRow.No]
// 	if itemTicket == nil {
// 		return nil, nil, fmt.Errorf("unavailable item ticket: %d", itemTicketRow.No)
// 	}
// 	if itemTicket.GetAmount() > 0 {
// 		return nil, nil, fmt.Errorf("has non-zero item ticket: %d", itemTicket.GetAmount())
// 	}

// 	witem.IncItemGroupToDiff(s, targetItem, itemDiff)
// 	return adTicket, targetItem, nil
// }

// func (this *FKIllDelegate) ItemDiff() *genv.FItemDiff {
// 	return this.itemDiff
// }

// func (this *FKIllDelegate) TrackDiff() *genv.FTrackDiff {
// 	return this.trackDiff
// }

// func (this *FKIllDelegate) Handle(spawn *co.FMonSpawn, monRow *cms.FMonRow) {
// 	witem.HandleDropToDiff(this.s, &spawn.Drop, this.itemDiff)

// 	if spawn.Rarity == cms.MonRarityBoss {
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillAreaBoss, 1, 0, 0, this.trackDiff)
// 	}

// 	// TrackingTypeKillMonGrade, TrackingTypeKillMonType, TrackingTypeKillMonVariationPackNo
// 	wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonGrade, 1,
// 		int(monRow.MonGrade), 0, this.trackDiff)
// 	wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonType, 1,
// 		int(monRow.MonTypePackNo), 0, this.trackDiff)
// 	if monRow.MonVariationPackNoRow != nil {
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonVariationPackNo, 1,
// 			int(monRow.MonVariationPackNo), 0, this.trackDiff)
// 	}

// 	// adv, hunt
// 	switch this.trackDiff.QuestDomain {
// 	case cms.QuestDomainAdv:
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonGradeAdv, 1,
// 			int(monRow.MonGrade), 0, this.trackDiff)
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonTypeAdv, 1,
// 			int(monRow.MonTypePackNo), 0, this.trackDiff)
// 		if monRow.MonVariationPackNoRow != nil {
// 			wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonVariationPackNoAdv, 1,
// 				int(monRow.MonVariationPackNo), 0, this.trackDiff)
// 		}
// 	case cms.QuestDomainHunt:
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonGradeHunt, 1,
// 			int(monRow.MonGrade), 0, this.trackDiff)
// 		wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonTypeHunt, 1,
// 			int(monRow.MonTypePackNo), 0, this.trackDiff)
// 		if monRow.MonVariationPackNoRow != nil {
// 			wtrack.AccumulateToDiff(this.s, cms.TrackingTypeKillMonVariationPackNoHunt, 1,
// 				int(monRow.MonVariationPackNo), 0, this.trackDiff)
// 		}
// 	}
// }

// func (this *FKIllDelegate) Finalize() {
// 	witem.FinalizeDropToDiff(this.s, this.itemDiff)
// }

func (this *FItemApplyListener) OnAction(action genv.IItemAction) error {
	// FS1: CMS에 ContentStatPackNoRow, EquipNoRow, SkillItemNoRow, MateNoRow, MateSkillNoRow 미구현.
	// FS1: cms.ItemNoExp, cms.GetHeroLvByExp, genv.GFriendLvUp 미구현.
	// 구현 시 아래 로직 복원.
	// 	itemRow := action.AppliedGroup().GetRow()

	// 	switch action.Type() {
	// 	case genv.ItemActionTypeIncUnique:
	// 		if itemRow.ContentStatPackNoRow != nil {
	// 			this.contentStatFlag |= genv.ContentStatFlagItem
	// 		}
	// 	case genv.ItemActionTypeLvStack:
	// 		if itemRow.EquipNoRow != nil {
	// 			this.heroStatFlag |= genv.UserStatFlagEquip
	// 		} else if itemRow.SkillItemNoRow != nil {
	// 			this.heroStatFlag |= genv.UserStatFlagSkill
	// 		} else if itemRow.MateNoRow != nil {
	// 			this.heroStatFlag |= genv.UserStatFlagMate
	// 		} else if itemRow.MateSkillNoRow != nil {
	// 			this.heroStatFlag |= genv.UserStatFlagMate
	// 		}
	// 	}

	// 	switch itemRow.No {
	// 	case cms.ItemNoExp:
	// 		// weakness: no transaction with items
	// 		hero := this.s.Store().User
	// 		oldLevel := hero.LvRow.Lv
	// 		newLvRow := cms.GetHeroLvByExp(action.AppliedGroup().GetAmount())
	// 		if oldLevel == newLvRow.Lv {
	// 			break
	// 		}
	// 		hero.LvRow = newLvRow
	// 		this.heroStatFlag |= genv.UserStatFlagBase

	// 		genv.GFriendLvUp(this.s.UserId(), int(newLvRow.Lv))
	// 	}

	return nil
}

func (this *FItemApplyListener) OnComplete() error {
	// FS1: FInven.MapByEquipNo 등 미구현. 구현 시 아래 count 비교 로직 복원.
	// 	countEquipItemsAfter := len(this.s.Store().Inven.MapByEquipNo)
	// 	if this.countEquipItems != countEquipItemsAfter {
	// 		this.heroStatFlag |= genv.UserStatFlagEquip
	// 	}
	// 	countSkillItemsAfter := len(this.s.Store().Inven.MapBySkillItemNo)
	// 	if this.countSkillItems != countSkillItemsAfter {
	// 		this.heroStatFlag |= genv.UserStatFlagSkill
	// 	}
	// 	countMateItemsAfter := len(this.s.Store().Inven.MapByMateNo)
	// 	if this.countMateItems != countMateItemsAfter {
	// 		this.heroStatFlag |= genv.UserStatFlagMate
	// 	}
	// 	countMateSkillItemsAfter := len(this.s.Store().Inven.MapByMateSkillNo)
	// 	if this.countMateSkillItems != countMateSkillItemsAfter {
	// 		this.heroStatFlag |= genv.UserStatFlagMate
	// 	}
	// 	if this.heroStatFlag != 0 {
	// 		SetHeroStatDirty(this.s, this.heroStatFlag)
	// 	}

	// 	if this.contentStatFlag != 0 {
	// 		UpdateContentStat(this.s, this.contentStatFlag)
	// 	}

	return nil
}

// func prepareDefaultEquips() {
// 	// We assume that the EquipPack.No == EquipPack.Slot, and actually it is.
// 	// EquipPack.Slot is an one-based index.
// 	MagicDefaultEquip = cms.EquipPackArr[0].EquipNoRows[0]
// 	PhysicalDefaultEquip = cms.EquipPackArr[1].EquipNoRows[0]

// 	var equipNos [cms.EquipSlotTypeMax]cms.FEquipNo

// 	equipNos[cms.EquipSlotTypeWeaponM] = MagicDefaultEquip.No
// 	equipNos[cms.EquipSlotTypeWeaponP] = PhysicalDefaultEquip.No

// 	DefaultEquipNos = equipNos
// }

// func updateAdVerified(myAd *genv.FAd, now time.Time) {
// 	myAd.AccCount++
// 	myAd.LastConsumedTime = now
// }

// func getWeaponSlotOfLookPair(slotType cms.EEquipSlotType) (cms.EEquipSlotType, error) {
// 	switch slotType {
// 	case cms.EquipSlotTypeWeaponM:
// 		return cms.EquipSlotTypeDivineWeaponM, nil
// 	case cms.EquipSlotTypeDivineWeaponM:
// 		return cms.EquipSlotTypeWeaponM, nil
// 	case cms.EquipSlotTypeWeaponP:
// 		return cms.EquipSlotTypeDivineWeaponP, nil
// 	case cms.EquipSlotTypeDivineWeaponP:
// 		return cms.EquipSlotTypeWeaponP, nil
// 	default:
// 		return slotType, fmt.Errorf("no weapon slot type: %v", slotType)
// 	}
// }

// func IsValidName(name string) bool {
// 	nicknameLen := int32(utf8.RuneCountInString(name))
// 	if nicknameLen < cms.NicknameMinLength || nicknameLen > cms.NicknameMaxLength {
// 		return false
// 	}

// 	if gconf.GameRule.CheckMissingHangulGlyph && cms.HasMissingHangulGlyph(name) {
// 		return false
// 	}

// 	// Regular expression to match alphanumeric characters and Hangul
// 	return gValidNicknameRegex.MatchString(name)
// }
