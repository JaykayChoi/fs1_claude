// collections of global functions to assist kaiju
package kaiju

import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"slices"
	"time"
)

func FindSummonCostOfHighCount(pack *cms.FSummonWasPackRow) *cms.FSummonCostRow {
	var highCost *cms.FSummonCostRow
	highCount := int32(0)
	for _, cost := range pack.SummonCostNoRows {
		if cost.DailyLimit > 0 {
			continue
		}

		if cost.SummonCountMin > highCount {
			highCost = cost
			highCount = cost.SummonCountMin
		}
	}
	return highCost
}

func FindFirstSummonLvOfPity(pack *cms.FSummonWasPackRow) *cms.FSummonLvRow {
	for _, lv := range pack.SummonLvPackNoRow.SummonLvNoRows {
		if lv.PityCount > 0 {
			return lv
		}
	}
	return nil
}

func FindItemToUnbox() *cms.FItemRow {
	for _, row := range cms.ItemArr {
		if row.ItemType == cms.ItemTypeItemBox {
			return row
		}
	}

	return nil
}

func FindDominoDealPackInPeriod() *cms.FDominoDealPackRow {
	for _, packRow := range cms.DominoDealPackArr {
		if packRow.UseTrackingType {
			continue
		}
		if cms.IsDominoDealInPeriod(packRow, time.Now()) {
			return packRow
		}
	}
	return nil
}

func FindDominoDealPackInTrack(trackType cms.ETrackingType) *cms.FDominoDealPackRow {
	for _, packRow := range cms.DominoDealPackArr {
		if !packRow.UseTrackingType {
			continue
		}

		if packRow.UnlockTrackingType == trackType {
			return packRow
		}
	}
	return nil
}

func PickAreaBossToSummon(kj *FKaiju) *cms.FAreaBoss {
	found := kj.GetAdv().FoundMonMap
	difficulty := kj.GetAdv().HighestStageDiff
	stageNo := kj.GetAdv().HighestStageNo
	candi := make([]*cms.FAreaBoss, 0)

	for _, boss := range cms.AreaBossMap {
		if !cms.CanGoToStageOfWave(boss.Wave, difficulty, stageNo) {
			continue
		}
		monNo := boss.Spawn.MonNo
		if _, ok := found[monNo]; ok {
			candi = append(candi, boss)
		}
	}

	if len(candi) == 0 {
		return nil
	}

	return candi[random.Intn(len(candi))]
}

func PickHuntCreate(kj *FKaiju) *c2l.FHuntCreate {
	myAdv := kj.GetAdv()

	if myAdv.HighestStageNo.IsInvalid() {
		return nil
	}

	areaNumbers := make([]cms.FAdvAreaNo, 0)

	difficulty := myAdv.HighestStageDiff
	StageNo := myAdv.HighestStageNo
	stageRow := cms.AdvStage[StageNo]
	areaRow := stageRow.AdvAreaNoRow
	if int(stageRow.StageIndex) == len(areaRow.AdvStageNo)-1 {
		areaNumbers = append(areaNumbers, areaRow.No)
	}

	for len(areaNumbers) < 3 {
		areaRow, _ = cms.GetPrevArea(areaRow, difficulty)
		if areaRow == nil {
			break
		}
		areaNumbers = append(areaNumbers, areaRow.No)
	}

	if len(areaNumbers) < 3 {
		return nil
	}

	return &c2l.FHuntCreate{
		Area1No:    areaNumbers[0],
		Area2No:    areaNumbers[1],
		Area3No:    areaNumbers[2],
		HuntCondNo: cms.HuntCondArr[0].No,
	}
}

func PickEquipSet(kj *FKaiju) (*c2l.FEquipSet, *cms.FEquipRow) {
	for _, item := range kj.GetInven().MapByEquipNo {
		equipRow := item.Row.EquipNoRow
		equipSlot := equipRow.EquipPackNoRow.Slot
		existing := kj.GetHero().Equip.EquipSlot[equipSlot]
		if existing == nil || existing.EffectNo < equipRow.No {
			return &c2l.FEquipSet{
				SlotType: equipSlot,
				Change: co.FEquipSlot{
					EffectNo: equipRow.No,
					LookNo:   equipRow.No,
				},
			}, equipRow
		}
	}
	return nil, nil
}

func PickAncientDivineWeaponM() *cms.FEquipRow {
	for _, row := range cms.EquipArr {
		if row.EquipPackNoRow.Slot != cms.EquipSlotTypeDivineWeaponM {
			continue
		}
		if row.ItemNoRow.ItemGrade != cms.ItemGradeAncient {
			continue
		}
		return row
	}
	return nil
}

func PickSummonWas(kj *FKaiju) (*c2l.FSummonWasGazua, *cms.FSummonCostRow) {
	mySummon := kj.GetSummon()

	type fCandi struct {
		packet  *c2l.FSummonWasGazua
		costRow *cms.FSummonCostRow
	}

	candis := make([]*fCandi, 0)

	for _, was := range mySummon.Wass {
		for _, costRow := range was.Row.SummonCostNoRows {
			if costRow.PayType != cms.PayTypeItem {
				continue
			}
			btn := &was.Buttons[costRow.BtnSeq-1]
			if costRow.DailyLimit > 0 && btn.Count >= costRow.DailyLimit {
				continue
			}
			costAmount := costRow.Amount
			costAmount2 := costRow.Amount2
			if kj.CountItem(costRow.ItemNo) < int(costAmount) {
				if kj.CountItem(costRow.Item2No) < int(costAmount2) {
					continue
				} else {
					costAmount = 0
				}
			} else {
				costAmount2 = 0
			}
			candis = append(candis, &fCandi{
				packet: &c2l.FSummonWasGazua{
					ResetCounter: kj.SummonResetCounter(),
					No:           was.Row.No,
					BtnNo:        costRow.No,
					BtnCount:     btn.Count,
					CostAmount:   costAmount,
					CostAmount2:  costAmount2,
				},
				costRow: costRow,
			})
		}
	}
	if len(candis) == 0 {
		return nil, nil
	}
	candi := candis[random.Intn(len(candis))]
	return candi.packet, candi.costRow
}

func PickPassGroupOfPassItemNotOwned(kj *FKaiju) *cms.FPassGroupRow {
	for _, packRow := range cms.PassPackArr {
		if cms.IsPassExpired(packRow) {
			continue
		}
		for _, groupRow := range packRow.PassGroupNoRows {
			if groupRow.PassItemNoRow == nil {
				continue
			}
			if witem.HasSeasonPass(kj.GetInven(), packRow, groupRow.PassItemNo) {
				continue
			}
			return groupRow
		}
	}
	return nil
}

func PickFirstMasekiItem() *cms.FItemRow {
	for _, row := range cms.ItemArr {
		if row.ItemType != cms.ItemTypeMaseki {
			continue
		}

		// pick enchantable maseki
		optionRow := cms.GetMasekiOptionByItemGrade(row.ItemGrade)
		if optionRow.OptionCount3 == 0 {
			continue
		}

		return row
	}

	return nil
}

func PickFirstOwnedMasekiItem(kj *FKaiju) genv.IItem {
	for _, item := range kj.GetInven().MapByItemId {
		if item.GetRow().ItemType != cms.ItemTypeMaseki {
			continue
		}
		return item
	}

	return nil
}

func PickArenaRevengeTarget(kj *FKaiju, rtype cms.ERankingType) cms.FUserId {
	myArena := kj.GetHero().Pvp.Arena

	records := myArena.RankingRecords[rtype]

	for i := len(records) - 1; i >= 0; i-- {
		record := &records[i]
		if record.IsAttacked && !record.IsWin {
			return record.Opponent.UserId
		}
	}

	return cms.UserIdInvalid
}

func GatherMaContentStat(kj *FKaiju, typ cms.EContentStatType) float64 {
	myMa := kj.Store().Hero.MasekiAlchemy
	index := cms.GetMaEnchantIndex(myMa.Grade, myMa.Lv, myMa.Step)
	maStat := cms.MaEnchantToStat[index]
	sum := float64(0)
	for _, s := range maStat.Content {
		if s.Type == typ {
			sum += s.Val
		}
	}

	return num.Min(cms.GetContentStatLimit(typ), sum)
}

func DecideConfirmTalent(kj *FKaiju) cms.ETalentConfirmType {
	myHero := kj.GetHero()
	status := myHero.TalentStatus
	candi := myHero.TalentStatus.TalentCandi
	if candi == nil {
		return cms.TalentConfirmTypeAccept
	}

	talentPreset, ok := status.PresetInfo.TalentPresets[candi.Preset]
	if !ok {
		return cms.TalentConfirmTypeAccept
	}

	existing, ok := talentPreset.Talents[candi.Slot]
	if !ok {
		return cms.TalentConfirmTypeAccept
	}

	if existing.Grade < candi.Grade {
		return cms.TalentConfirmTypeAccept
	}
	if existing.Grade > candi.Grade {
		return cms.TalentConfirmTypeReject
	}
	if existing.Level < candi.Level {
		return cms.TalentConfirmTypeAccept
	}
	return cms.TalentConfirmTypeReject
}

func DecideCreateTalentAutoCfg(kj *FKaiju) *c2l.FTalentCreateAutoSet {
	myHero := kj.GetHero()
	autoCfgs := myHero.TalentStatus.PresetInfo.AutoCfgs
	packet := PickCreateTalentAutoCfg(cms.HeroStanceGirl, 0, myHero.DarkLv)

	if autoCfgs == nil {
		return packet
	}

	if autoCfgs.Grade == packet.Grade {
		return nil
	}

	return packet
}

func DarkLvUpCost(curDarkLv int) (int, int) {
	row := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(curDarkLv)]
	return int(row.ReqGold), int(row.Divide)
}

func PickCreateTalentAutoCfg(stance cms.EHeroStance, preset, darkLv int) *c2l.FTalentCreateAutoSet {
	grade := cms.MaxAllowedTalentGradeRange[int32(darkLv)]
	if grade.GradeMax > 0 {
		// more probability to accept
		grade.GradeMax--
	}
	row := cms.TalentCreateRatioPack[cms.FTalentCreateRatioPackNo(darkLv)]
	batch := row.AutoCreateCount
	return &c2l.FTalentCreateAutoSet{
		Grade: grade.GradeMax,
		Batch: batch,
		Property: co.FTalentAutoCfgProperty{
			Preset: int32(preset),
			Use:    true,
		},
	}
}

func PickShopEntryToBuyToInven(kj *FKaiju) *genv.FShopEntry {
	myShop := kj.GetShop()
	for _, entry := range myShop.Entries {
		if entry.Row.ShopGoodsPackNoRow.UsePost {
			continue
		}
		if entry.Row.PrevShopNoRow != nil {
			continue
		}
		if !cms.IsShopInPeriod(entry.Row) {
			continue
		}
		if entry.Row.ShopPackNoRow.ShopPurpose != cms.ShopPurposeMain {
			continue
		}
		if entry.Row.LimitedSaleType == cms.LimitedSaleTypeNone {
			return entry
		}
		if entry.BuyCount < int(entry.Row.LimitedSaleCount) {
			return entry
		}
	}
	return nil
}

func PickCashShopEntryToBuyToInven(kj *FKaiju) *genv.FShopEntry {
	myShop := kj.GetShop()
	for _, entry := range myShop.Entries {
		if entry.Row.ShopGoodsPackNoRow.UsePost {
			continue
		}
		if entry.Row.PrevShopNoRow != nil {
			continue
		}
		if !cms.IsShopInPeriod(entry.Row) {
			continue
		}
		if entry.Row.ShopPackNoRow.ShopPurpose != cms.ShopPurposeMain {
			continue
		}
		if entry.Row.PayType != cms.PayTypeCash {
			continue
		}
		if entry.Row.LimitedSaleType == cms.LimitedSaleTypeNone {
			return entry
		}
		if entry.BuyCount < int(entry.Row.LimitedSaleCount) {
			return entry
		}
	}
	return nil
}

func PickCacheItemToBuyToInven(kj *FKaiju, productId string) *genv.FShopEntry {
	myShop := kj.GetShop()
	for _, entry := range myShop.Entries {
		if entry.GetAppleProductId() == productId || entry.GetGoogleProductId() == productId {
			return entry
		}
	}
	return nil
}

func PickShopEntryToBuyStartLinkedToMailbox(kj *FKaiju) *genv.FShopEntry {
	myShop := kj.GetShop()
	for _, entry := range myShop.Entries {
		if !entry.Row.ShopGoodsPackNoRow.UsePost {
			continue
		}
		if entry.Row.PrevShopNoRow != nil {
			continue
		}
		if entry.Row.NextShopNoRow == nil {
			continue
		}
		if !cms.IsShopInPeriod(entry.Row) {
			continue
		}
		if entry.Row.ShopPackNoRow.ShopPurpose != cms.ShopPurposeMain {
			continue
		}
		if entry.BuyCount < int(entry.Row.LimitedSaleCount) {
			return entry
		}
	}
	return nil
}

func PickShopEntryToBuyNextLinkedToMailbox(kj *FKaiju, entry *genv.FShopEntry) *genv.FShopEntry {
	if entry.Row.LimitedSaleType != cms.LimitedSaleTypeForever {
		return nil
	}
	if entry.BuyCount < int(entry.Row.LimitedSaleCount) {
		return entry
	}
	if entry.Row.NextShopNoRow == nil {
		return nil
	}

	myShop := kj.GetShop()
	return myShop.Entries[entry.Row.NextShopNoRow.ShopIndex]
}

func FindShopEntryByShopNo(kj *FKaiju, shopNo cms.FShopNo) *genv.FShopEntry {
	myShop := kj.GetShop()
	for _, entry := range myShop.Entries {
		if entry.Row.No == shopNo {
			return entry
		}
	}
	return nil
}

func PickFirstMail(kj *FKaiju) *genv.FMailEx {
	myMailbox := kj.Store().Mailbox
	front := myMailbox.Mails.Front()
	if front == nil {
		return nil
	}
	return front.Value
}

func GetMailTitle(mail *genv.FMailEx) string {
	if !mail.HeaderTextNo.IsInvalid() {
		return cms.Text[mail.HeaderTextNo].Text
	}
	if len(mail.HeaderLocalTexts) > 0 {
		return mail.HeaderLocalTexts[0].Content
	}
	return "Empty Title"
}

func GetMailBody(mail *genv.FMailEx) string {
	if !mail.BodyTextNo.IsInvalid() {
		return cms.Text[mail.BodyTextNo].Text
	}
	if len(mail.BodyLocalTexts) > 0 {
		return mail.BodyLocalTexts[0].Content
	}
	return "Empty Body"
}

func CanMassiveEnchantEquip(item *genv.FStackItem) bool {
	equipRow := item.Row.EquipNoRow

	if item.GetLv() == 0 {
		return false
	}
	if item.GetLv() >= int(equipRow.MaxLv) {
		return false
	}
	if !cms.IsMassiveEnchantableEquipSlot(equipRow.EquipPackNoRow.Slot) {
		return false
	}

	enchantPackRow := equipRow.EquipEnchantPackNoRow
	cost := cms.GetEnchantCost(enchantPackRow, item.Lv)
	return item.Amount >= cost+1
}

func MaxReqLvForJob() int {
	max := 0
	for _, row := range cms.Job {
		max = num.Max(max, int(row.ReqHeroLv))
	}
	return max
}

func FindFirstOpenedJobAwakEntry(myAwak *genv.FJobAwak) *genv.FJobAwakEntry {
	for _, entry := range myAwak.Entries {
		if entry.IsOpened {
			return entry
		}
	}
	return nil
}

// first return value is the cost of enchanting to max level
// second return value is max level
func CalcCostOfJobEnchantAwakToMaxLv(entry *genv.FJobAwakEntry) (int, int) {
	enchantRows := entry.Row.EnchantPackNoRow.JobAwakeningEnchantNoRows
	cost := 0
	for _, row := range enchantRows {
		cost += int(row.Amount)
	}
	return cost, len(enchantRows)
}

func PickMythicMate() *cms.FMateRow {
	for _, row := range cms.MateArr {
		if row.MateItemNoRow.ItemGrade == cms.ItemGradeMythic {
			return row
		}
	}
	return nil
}

func FindMateCosToWear(myMate *genv.FMate) *cms.FMateCosRow {
	cosPackRow := myMate.Item.Row.MateNoRow.MateCosPackNoRow
	for _, cosRow := range cosPackRow.MateCosNoRows {
		if cosRow.No == myMate.WearingCos {
			continue
		}
		if cms.IsFreeMateCos(cosRow) {
			return cosRow
		}
		if slices.Index(myMate.UnlockedCoss, cosRow.No) != -1 {
			return cosRow
		}
	}
	return nil
}

func FindMateCosToBuy(myMate *genv.FMate) *cms.FMateCosRow {
	cosPackRow := myMate.Item.Row.MateNoRow.MateCosPackNoRow
	for _, cosRow := range cosPackRow.MateCosNoRows {
		if cosRow.No == myMate.WearingCos {
			continue
		}
		if cms.IsFreeMateCos(cosRow) {
			continue
		}
		if myMate.IsUnlockedCos(cosRow.No) {
			continue
		}
		return cosRow
	}
	return nil
}

func FindMateSkillToSet(myMate *genv.FMate) (int32, *cms.FMateSkillRow) {
	slot := int32(-1)
	for i, skillNo := range myMate.SkillSlots {
		if !skillNo.IsInvalid() {
			continue
		}
		slot = int32(i)
		break
	}
	if slot == -1 {
		return -1, nil
	}

	slotRow := cms.GetMateSkillSlotRow(myMate.Item.Row.MateNoRow, int32(slot))
	for _, row := range cms.MateSkillArr {
		if row.MateSkillSlotType != slotRow.SkillSlotType {
			continue
		}
		if slices.Index(myMate.SkillSlots, row.No) != -1 {
			continue
		}
		return slot, row
	}

	return -1, nil
}

func FindMateNormalSkillSlots(myMate *genv.FMate) []int {
	mateRow := myMate.Item.Row.MateNoRow
	maxSkillSlots := cms.GetMateSkillSlotMax(mateRow)
	slots := make([]int, 0)
	for i := 0; i < maxSkillSlots; i++ {
		slotRow := cms.GetMateSkillSlotRow(mateRow, int32(i))
		if slotRow.SkillSlotType == cms.MateSkillSlotTypeNormal {
			slots = append(slots, i)
		}
	}
	return slots
}

func FindPlayableEvent() *cms.FEventTemplatePackRow {
	for _, row := range cms.EventTemplatePackArr {
		if !cms.IsEventPlayExpired(row) {
			return row
		}
	}

	return nil
}

func FindPlayableDgEventRaid() (*cms.FEventTemplatePackRow, *cms.FDgEventCategoryRow) {
	for _, packRow := range cms.EventTemplatePackArr {
		if !cms.IsValidRegion(packRow.Regions, gconf.Locale) {
			continue
		}
		if cms.IsEventPlayExpired(packRow) {
			continue
		}
		for _, row := range packRow.EventTemplateNoRows {
			if row.BtnType != cms.EventBtnTypeDgEventPack {
				continue
			}
			evtPackRow, ok := cms.DgEventPack[cms.FDgEventPackNo(row.Value)]
			if !ok {
				return nil, nil
			}
			for _, evtCatPackRow := range evtPackRow.DgEventCategoryPackNoRows {
				for _, evtCatRow := range evtCatPackRow.DgEventCategoryNoRows {
					if cms.IsDgEventPlayExpired(packRow.DgEventTemplateNoRow, evtCatRow.DgEventCategoryPackNoRow) {
						continue
					}
					if evtCatRow.DgRaidPackNoRow != nil {
						return packRow, evtCatRow
					}
				}
			}
		}
	}

	return nil, nil
}

func GatherSummonEventSlotPityCounts(packRow *cms.FSummonEventPackRow) []int32 {
	counts := make([]int32, len(packRow.SummonEventNoRows))
	for i, row := range packRow.SummonEventNoRows {
		counts[i] = row.PityCount
	}

	return counts
}

func CalcSummonEventPointToGetAllAccReward(packRow *cms.FAccRewardPackRow) int {
	point := 0
	for _, row := range packRow.AccRewardNoRows {
		if row.UseRepeat {
			point += int(row.RepeatLimit * row.Lv)
			continue
		}
		point = int(row.Lv)
	}

	return point
}

func PickPublicCouponToRedeem() *cms.FPublicCouponPackRow {
	for _, packRow := range cms.PublicCouponPackArr {
		if !cms.IsPublicCouponInPeriod(packRow) {
			continue
		}
		return packRow
	}
	return nil
}

func PickVipCouponToRedeem() *cms.FVipCouponCodeRow {
	for _, packRow := range cms.VipCouponPackArr {
		if !cms.IsVipCouponInPeriod(packRow) {
			continue
		}
		for _, row := range packRow.VipCouponCodeNoRows {
			return row
		}
	}
	return nil
}

func CheatToUnlock(kj *FKaiju, unlockRow *cms.FUnlockRow) error {
	serverAge := kj.store.Hero.RegServer.ServerAge
	if serverAge < unlockRow.OpenDays {
		kj.CheatServerAge(kj.store.Hero.RegServer.ServerId, unlockRow.OpenDays)
		if kj.GetLastErr() != nil {
			return kj.GetLastErr()
		}

		kj.TrackStatus()
		if kj.GetLastErr() != nil {
			return kj.GetLastErr()
		}
	}

	switch unlockRow.UnlockType {
	case cms.UnlockTypeHeroLv:
		if kj.GetHero().LvRow.Lv >= unlockRow.ConditionValue1 {
			return nil
		}
		lvRow, _ := cms.GetHeroLv(int(unlockRow.ConditionValue1))
		kj.ContinueOnNoError(func() { kj.CheatItem(cms.ItemNoExp, int(lvRow.ExpAcc)) })
	case cms.UnlockTypeDarkLv:
		if kj.GetHero().DarkLv >= int(unlockRow.ConditionValue1) {
			return nil
		}
		kj.ContinueOnNoError(func() { kj.CheatDarkLvUp(int(unlockRow.ConditionValue1)) })
	case cms.UnlockTypeStageClear:
		canGo := cms.CanGoToStageOfDifficulty(int(unlockRow.ConditionValue1),
			unlockRow.WaveNoRow.AdvStageNo,
			kj.GetAdv().HighestStageDiff, kj.GetAdv().HighestStageNo)
		if canGo {
			return nil
		}
		if kj.GetAdv().CurrentStageRow == nil {
			kj.ContinueOnNoError(func() { kj.AdvCreate() })
		}
		stageRow := unlockRow.WaveNoRow.AdvStageNoRow
		difficulty := int(num.Max(stageRow.AdvAreaNoRow.OpenDifficulty, unlockRow.ConditionValue1+1))
		areaSeq, stageSeq, _ := cms.FromStageName(stageRow.Name)
		kj.ContinueOnNoError(func() { kj.CheatAdvGoTo(difficulty, areaSeq, stageSeq) })
		kj.ContinueOnNoError(func() { kj.AdvWin(kj.GetAdv().CurrentStageRow.No, false) })
		kj.ContinueOnNoError(func() { kj.AdvWin(kj.GetAdv().CurrentStageRow.No, false) })
	case cms.UnlockTypeAnyItem:
		startItemNo := cms.FItemNo(unlockRow.ConditionValue1)
		endItemNo := cms.FItemNo(unlockRow.ConditionValue2)
		for itemNo := startItemNo; itemNo <= endItemNo; itemNo++ {
			if kj.CountItem(itemNo) > 0 {
				return nil
			}
		}
		kj.ContinueOnNoError(func() { kj.CheatItem(startItemNo, 1) })
	case cms.UnlockTypeMasekiAlchemyGrade:
		curGrade := kj.GetHero().MasekiAlchemy.Grade
		targetGrade := int(unlockRow.ConditionValue1)
		if curGrade >= targetGrade {
			return nil
		}
		kj.ContinueOnNoError(func() { kj.CheatMaEnchant(targetGrade, 1, 1) })
	case cms.UnlockTypeGuideQuestClear:
		questNo := cms.FGuideQuestNo(unlockRow.ConditionValue1)
		myTrack := kj.store.Track
		if myTrack.GuideQuest.Row.No-1 >= questNo {
			return nil
		}
		kj.ContinueOnNoError(func() { kj.CheatGuideQuestGoTo(questNo + 1) })
	}

	return kj.GetLastErr()
}
