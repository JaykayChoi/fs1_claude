package kaiju

import (
	"encoding/json"
	"fmt"
	"fs1/common/container"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"slices"
	"strconv"
	"time"
)

func (this *FKaiju) onLogin() (l2c.IPacket, error) {
	packet := &l2c.FLogin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if sessionId, err := strconv.ParseUint(packet.SessionId, 10, 64); err != nil {
		return nil, err
	} else {
		this.sessionId = sessionId
	}

	this.header[gHeaderSessionIdKey] = packet.SessionId

	this.accountId = packet.AccountId
	this.userId = packet.UserId
	this.email = packet.Email
	this.accessToken = packet.AccessToken
	this.isAccountCreated = packet.Created

	this.store = genv.NewStore()
	this.store.User = &genv.FUser{
		Name:                    packet.Nickname,
		NameChangeCount:         int(packet.NicknameChangeCount),
		HomesteadExpansionCount: int(packet.HomesteadExpansionCount),
		IsPrologueSeen:          packet.IsPrologueSeen,
	}

	this.cfgSessionTimeout = time.Duration(packet.SessionTimeoutSec) * time.Second
	this.loginTime = timeop.UnixSecNow()

	if packet.TimeZoneUtcOffsetInSec != gTimeZoneUtcOffsetInSec {
		return nil, fmt.Errorf("TimeZoneUtcOffset mismatch: %d != %d",
			packet.TimeZoneUtcOffsetInSec, gTimeZoneUtcOffsetInSec)
	}

	return packet, nil
}

func (this *FKaiju) onPong() (l2c.IPacket, error) {
	packet := &l2c.FPong{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Use the locally-recorded send time stamped by Ping() instead of the
	// removed Pong.ClientUs echo. Latency is precise to the local
	// monotonic-ish clock (time.Now resolution), unaffected by the
	// server-side second-precision ServerUs.
	pingTime := this.lastPingSentTime

	this.lastPingStat = &FPingStat{
		PingTime:       pingTime,
		Latency:        time.Since(pingTime),
		ServerPongTime: time.Unix(int64(packet.ServerUs), 0),
	}

	return packet, nil
}

func (this *FKaiju) onVerifySession() (l2c.IPacket, error) {
	packet := &l2c.FVerify{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.lastVerified = packet

	return packet, nil
}

func (this *FKaiju) onLogout() (l2c.IPacket, error) {
	packet := &l2c.FLogout{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onDeleteAccount() (l2c.IPacket, error) {
	packet := &l2c.FDeleteAccount{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onRegisterNickname() (l2c.IPacket, error) {
	packet := &l2c.FRegisterNickname{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.Name = packet.Nickname

	return packet, nil
}

// COMMENTED OUT: All other onpacket handlers reference missing CMS/Proto/genv types.
// onChangeNickname, onChangeProfile, onAuthChangeServer, onGetServersForComeback,
// onConfirmServerForComeback, onItemStatus, onMateStatus, onMate*, onCheckIn*,
// onShopBuy, onShopDominoDealOpen, onTrackEvent*, onTrackPass*, onCheat*,
// onAdv*, onHeroStatus, onHuntStatus, onSummon*, onJob*, onMail*,
// onItem*, onEquip*, onSkill*, onTalent*, onPreset*, onHeroMasekiAlchemy*,
// onHeroLumi*, onHeroCollection*, onSocial*, onPvp*, onDg*,
// and all helper functions (handleReward, applyItemStatus, applyItemDiff,
// toStore*, fromProto*, loadMate*, loadLumi*, loadMaseki*, forceJobQuest, etc.)
// are all commented out due to missing types.

/*
DELETED CODE - original onpacket handlers below, removed due to missing CMS/genv types:

	packet := &l2c.FDeleteAccount{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onAppleLink() (l2c.IPacket, error) {
	packet := &l2c.FAppleLink{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onGoogleLink() (l2c.IPacket, error) {
	packet := &l2c.FGoogleLink{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onAppleRelink() (l2c.IPacket, error) {
	packet := &l2c.FAppleRelink{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onGoogleRelink() (l2c.IPacket, error) {
	packet := &l2c.FGoogleRelink{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onEmailLink() (l2c.IPacket, error) {
	packet := &l2c.FEmailLink{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onConfirmEmailLink() (l2c.IPacket, error) {
	packet := &l2c.FEmailLinkConfirm{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.email = packet.Email
	if packet.AccessToken == "" {
		return packet, fmt.Errorf("no access token")
	}
	this.accessToken = packet.AccessToken

	return packet, nil
}

func (this *FKaiju) onEmailLogin() (l2c.IPacket, error) {
	packet := &l2c.FEmailLogin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.email = packet.Email
	return packet, nil
}

func (this *FKaiju) onRegisterNickname() (l2c.IPacket, error) {
	packet := &l2c.FRegisterNickname{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.Name = packet.Nickname

	return packet, nil
}

func (this *FKaiju) onChangeNickname() (l2c.IPacket, error) {
	packet := &l2c.FChangeNickname{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.Name = packet.Nickname
	this.store.User.NameChangeCount = int(packet.NicknameChangeCount)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onChangeProfile() (l2c.IPacket, error) {
	packet := &l2c.FChangeProfile{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.ChatProfileImageRow = cms.GetChatProfileImageRow(packet.ChatProfileImageNo)

	return packet, nil
}

func (this *FKaiju) onAuthChangeServer() (l2c.IPacket, error) {
	packet := &l2c.FAuthChangeServer{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onGetServersForComeback() (l2c.IPacket, error) {
	packet := &l2c.FGetServersForComeback{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onConfirmServerForComeback() (l2c.IPacket, error) {
	packet := &l2c.FConfirmServerForComeback{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}
*/

func (this *FKaiju) onItemStatus() (l2c.IPacket, error) {
	packet := &l2c.FItemStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dbItems := container.TransformSlice(packet.Items, func(v1 co.FItem) *wdb.FItem {
		return &wdb.FItem{
			Id:     v1.Id,
			No:     v1.No,
			Amount: int(v1.Amount),
			Lv:     int(v1.Lv),
			Opt:    v1.Opt,
		}
	})

	slices.SortFunc(dbItems, func(a, b *wdb.FItem) int {
		return int(a.No - b.No)
	})

	this.store.Inven = witem.LoadInventoryFromDbItems(this.userId, dbItems)

	for _, itemNo := range packet.DpTransformedItems {
		this.store.Inven.DpTransformedItems[itemNo] = true
	}

	return packet, nil
}

/*
func (this *FKaiju) onMateStatus() (l2c.IPacket, error) {
	packet := &l2c.FMateStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.MateReg = loadMateRegFromProto(packet)

	for _, src := range packet.Mates {
		dst := this.store.Inven.MapByMateNo[src.No]
		dst.FMate = src
	}

	if len(this.store.Inven.MapByMateSkillNo) != int(packet.MateSkillsCount) {
		return nil, fmt.Errorf("MateSkillsCount mismatch")
	}

	return packet, nil
}

func (this *FKaiju) onMateSetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FMateSetPresetName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMateReg := this.store.MateReg
	preset := &myMateReg.Presets[packet.Preset]
	preset.Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onMateSetPresetFlag() (l2c.IPacket, error) {
	packet := &l2c.FMateSetPresetFlag{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMateReg := this.store.MateReg
	preset := &myMateReg.Presets[packet.Preset]
	preset.Flag = packet.Flag

	return packet, nil
}

func (this *FKaiju) onMateSetPresetSlots() (l2c.IPacket, error) {
	packet := &l2c.FMateSetPresetSlots{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMateReg := this.store.MateReg
	preset := &myMateReg.Presets[packet.Preset]
	copy(preset.GirlSlots, packet.GirlSlots)
	copy(preset.LordSlots, packet.LordSlots)

	return packet, nil
}

func (this *FKaiju) onMateWearCos() (l2c.IPacket, error) {
	packet := &l2c.FMateWearCos{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.WearingCos = packet.CosNo

	return packet, nil
}

func (this *FKaiju) onMateBuyCos() (l2c.IPacket, error) {
	packet := &l2c.FMateBuyCos{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.UnlockedCoss = append(myMate.UnlockedCoss, packet.CosNo)
	myMate.WearingCos = packet.CosNo
	this.applyItemDiff(packet.ItemDiff)

	return packet, nil
}

func (this *FKaiju) onMateSetSpCoolSec() (l2c.IPacket, error) {
	packet := &l2c.FMateSetSpCoolSec{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.SpCoolSec = packet.SpCoolSec

	return packet, nil
}

func (this *FKaiju) onMateSetPlacement() (l2c.IPacket, error) {
	packet := &l2c.FMateSetPlacement{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.Placement = packet.Placement

	return packet, nil
}

func (this *FKaiju) onMateLearnSkill() (l2c.IPacket, error) {
	packet := &l2c.FMateLearnSkill{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.applyItemDiff(packet.ItemDiff)

	if len(this.store.Inven.MapByMateSkillNo) != int(packet.MateSkillsCount) {
		return nil, fmt.Errorf("MateSkillsCount mismatch")
	}

	return packet, nil
}

func (this *FKaiju) onMateEnchantSkill() (l2c.IPacket, error) {
	packet := &l2c.FMateEnchantSkill{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateResetSkill() (l2c.IPacket, error) {
	packet := &l2c.FMateResetSkill{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateResetSkillAll() (l2c.IPacket, error) {
	packet := &l2c.FMateResetSkillAll{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateSetSkillSlot() (l2c.IPacket, error) {
	packet := &l2c.FMateSetSkillSlot{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.SkillSlots[packet.Slot] = packet.SkillNo

	if packet.FromSlot != -1 {
		myMate.SkillSlots[packet.FromSlot] = cms.MateSkillNoInvalid
	}

	return packet, nil
}

func (this *FKaiju) onMateUnsetSkillSlot() (l2c.IPacket, error) {
	packet := &l2c.FMateUnsetSkillSlot{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.SkillSlots[packet.Slot] = cms.MateSkillNoInvalid

	return packet, nil
}

func (this *FKaiju) onMateEnchantGear() (l2c.IPacket, error) {
	packet := &l2c.FMateEnchantGear{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.GearLvSlots[packet.SlotType] = packet.Lv

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateResetGear() (l2c.IPacket, error) {
	packet := &l2c.FMateResetGear{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMate := this.store.Inven.MapByMateNo[packet.MateNo]
	myMate.GearLvSlots[packet.SlotType] = packet.Lv
	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateResetGearAll() (l2c.IPacket, error) {
	packet := &l2c.FMateResetGearAll{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	for _, myMate := range this.store.Inven.MapByMateNo {
		for slot := range myMate.GearLvSlots {
			myMate.GearLvSlots[slot] = 1
		}
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateEnchant() (l2c.IPacket, error) {
	packet := &l2c.FMateEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateEnchantMaxLv() (l2c.IPacket, error) {
	packet := &l2c.FMateEnchantMaxLv{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateCommonLvUp() (l2c.IPacket, error) {
	packet := &l2c.FMateCommonLvUp{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMateReg := this.store.MateReg
	myMateReg.LvRow, _ = cms.GetMateLv(int(packet.Lv))

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onMateDuelLvUp() (l2c.IPacket, error) {
	packet := &l2c.FMateDuelLvUp{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMateReg := this.store.MateReg
	myMateReg.DuelLv = int(packet.Lv)

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheckInGetDailyReward() (l2c.IPacket, error) {
	packet := &l2c.FCheckInGetDailyReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	src := toStoreDailyCheckIn(&packet.DailyCheckIn)
	dst := this.store.CheckIn.MapByDaily[packet.DailyCheckIn.No]

	dst.ResetCounter = src.ResetCounter
	dst.CheckInStep = src.CheckInStep
	dst.RewardedStep = src.RewardedStep

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onCheckInGetOnlineReward() (l2c.IPacket, error) {
	packet := &l2c.FCheckInGetOnlineReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	online := this.store.CheckIn.MapByOnline[packet.No]
	online.RewardCount = int(packet.DurationSec) / gconf.TimeRewardIntervalSec
	online.AccCount = 0
	online.AccItems = make(map[cms.FItemNo]*gconf.FItem)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onCheckInGetOnlineAdReward() (l2c.IPacket, error) {
	packet := &l2c.FCheckInGetOnlineAdReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !packet.AdTicket.No.IsInvalid() {
		dst := genv.GetAdTicket(this.store.CheckIn, packet.AdTicket.No)
		toStoreAdTicket(&packet.AdTicket, dst)
	}

	if len(packet.ItemDiff) == 0 {
		return packet, fmt.Errorf("ItemDiff is empty")
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onCheckInGetOfflineAdReward() (l2c.IPacket, error) {
	packet := &l2c.FCheckInGetOfflineAdReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !packet.AdTicket.No.IsInvalid() {
		dst := genv.GetAdTicket(this.store.CheckIn, packet.AdTicket.No)
		toStoreAdTicket(&packet.AdTicket, dst)
	}

	if len(packet.ItemDiff) == 0 {
		return packet, fmt.Errorf("ItemDiff is empty")
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onCheckInSpinRoulette() (l2c.IPacket, error) {
	packet := &l2c.FCheckInSpinRoulette{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ticket := this.store.CheckIn.MapByItemTicket[packet.ItemTicket.No]
	ticket.ConsumedTime = time.Unix(int64(packet.ItemTicket.ConsumedUs), 0)
	ticket.ResetCounter = int(packet.ItemTicket.ResetCounter)
	ticket.ResetTime = time.Unix(int64(packet.ItemTicket.ResetUs), 0)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onShopBuy() (l2c.IPacket, error) {
	packet := &l2c.FShopBuy{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	src := toStoreShopEntry(packet.Shop)
	dst := this.store.Shop.Entries[src.Row.ShopIndex]
	dst.BuyCount = src.BuyCount

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onShopDominoDealOpen() (l2c.IPacket, error) {
	packet := &l2c.FShopDominoDealOpen{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Shop.DominoDeals = toStoreShopDominoDeals(packet.DominoDeals)

	return packet, nil
}

func (this *FKaiju) onTrackEventGazua() (l2c.IPacket, error) {
	packet := &l2c.FTrackEventGazua{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	board := this.FindSummonEventBoard(packet.SummonPackNo)
	fromProtoSummonEvent(&packet.SummonEvent, board)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackEventSelectSummonItem() (l2c.IPacket, error) {
	packet := &l2c.FTrackEventSelectSummonItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	board := this.FindSummonEventBoard(packet.SummonPackNo)
	board.SelectedNo = packet.SelectedNo

	return packet, nil
}

func (this *FKaiju) onTrackEventGetSummonAccReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackEventGetSummonAccReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	board := this.FindSummonEventBoard(packet.SummonPackNo)
	board.AccReward = toStoreAccReward(&packet.AccReward)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackEventPassDeposit() (l2c.IPacket, error) {
	packet := &l2c.FTrackEventPassDeposit{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackPassGetReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackPassGetReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	myPass := trackStore.PassMap[packet.PassPackNo]
	myPass.LastRewardedLv = int(packet.LastRewardedLv)
	myPass.RewardedGroups = packet.RewardedGroups

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackPassGetAccReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackPassGetAccReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	myPass := trackStore.PassMap[packet.PassPackNo]
	myPass.Accum.AccReward = toStoreAccReward(&packet.AccReward)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onCheatItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.handleRewardEx(&packet.Reward)
}

func (this *FKaiju) onCheatNewUniqueItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatNewUniqueItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheatDelUniqueItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatDelUniqueItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheatNewSeasonPass() (l2c.IPacket, error) {
	packet := &l2c.FCheatNewSeasonPass{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheatDarkLvUp() (l2c.IPacket, error) {
	packet := &l2c.FCheatDarkLvUp{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.DarkLv = int(packet.Lv)
	return packet, nil
}

func (this *FKaiju) onCheatSet() (l2c.IPacket, error) {
	packet := &l2c.FCheatSet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onCheatJobCompleteQuest() (l2c.IPacket, error) {
	packet := &l2c.FCheatJobCompleteQuest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	row := cms.JobQuest[packet.QuestNo]
	this.forceJobQuest(row, cms.QuestStateComplete, uint16(row.QuestCount))

	return packet, nil
}

func (this *FKaiju) onCheatEventStepForward() (l2c.IPacket, error) {
	packet := &l2c.FCheatEventStepForward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !packet.Ok {
		return nil, fmt.Errorf("server rejected cheat event forward step")
	}

	// real client should change CMS
	// but test program shares the same CMS with server

	fromProtoEvents(packet.Events, this.store.Track)

	return packet, nil
}

func (this *FKaiju) onCheatGuideQuestGoTo() (l2c.IPacket, error) {
	packet := &l2c.FCheatGuideQuestGoTo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	trackStore.GuideQuest.Row = cms.GuideQuest[packet.NewGuideQuestNo]
	trackStore.GuideQuest.Count = 0

	return packet, nil
}

func (this *FKaiju) onCheatServerAge() (l2c.IPacket, error) {
	packet := &l2c.FCheatServerAge{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if packet.ServerId == this.store.User.RegServer.ServerId {
		this.store.User.RegServer.ServerAge = packet.Age
	}

	return packet, nil
}

func (this *FKaiju) onCheatWasSet() (l2c.IPacket, error) {
	packet := &l2c.FCheatWasSet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if err := this.applyCheatWas(packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onCheatLumiSetExp() (l2c.IPacket, error) {
	packet := &l2c.FCheatLumiSetExp{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myLumi := this.store.User.Lumi
	myLumi.Exp = packet.Exp

	return packet, nil
}

func (this *FKaiju) onCheatMaCompleteCreate() (l2c.IPacket, error) {
	packet := &l2c.FCheatMaCompleteCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)

	return packet, nil
}

func (this *FKaiju) onCheatMaFinishCreate() (l2c.IPacket, error) {
	packet := &l2c.FCheatMaFinishCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheatMaEnchant() (l2c.IPacket, error) {
	packet := &l2c.FCheatMaEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)
	return packet, nil
}

func (this *FKaiju) onAdvStatus() (l2c.IPacket, error) {
	packet := &l2c.FAdvStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Adv = &genv.FAdv{
		FAdvCommon: genv.FAdvCommon{
			Difficulty:         int(packet.Difficulty),
			HighestStageNo:     packet.HighestStageNo,
			HighestStageTime:   i64ToTime(packet.HighestStageUs),
			HighestStageDiff:   int(packet.HighestDifficulty),
			CurrentStageRow:    cms.AdvStage[packet.CurrentStageNo],
			CurrentStageTime:   i64ToTime(packet.CurrentStageUs),
			CurrentStageSpawns: packet.SpawnWaves,
			AreaFlag:           int(packet.AreaFlag),
		},
		FoundMonMap:       toStoreFoundMonsters(packet.FoundMonsters),
		SummonStageRow:    cms.AdvStage[packet.SummonStageNo],
		SummonStageTime:   i64ToTime(packet.SummonStageUs),
		SummonStageSpawns: packet.SummonSpawnWaves,
		SummonRepeatCount: int(packet.SummonRepeatCount),
		SummonDropMult:    int(packet.SummonDropMult),
	}

	fromProtoAdv(&packet.MateAdv, &this.store.MateReg.Adv.FAdvCommon)
	this.store.MateReg.Adv.DropDailyLimit = genv.NewMateAdvDropDailyLimit()
	for _, v := range packet.MadDailyLimits {
		this.store.MateReg.Adv.DropDailyLimit.DropCounts[v.PackNo] = int(v.Amount)
	}

	return packet, nil
}

func (this *FKaiju) onAdvCreate() (l2c.IPacket, error) {
	packet := &l2c.FAdvCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myAdvCommon.CurrentStageTime = i64ToTime(packet.StageUs)
	myAdvCommon.CurrentStageSpawns = packet.SpawnWaves
	myAdvCommon.AreaFlag = int(packet.AreaFlag)
	myAdvCommon.Difficulty = int(packet.Difficulty)

	return packet, nil
}

func (this *FKaiju) onAdvWin() (l2c.IPacket, error) {
	packet := &l2c.FAdvWin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myAdvCommon.CurrentStageTime = i64ToTime(packet.StageUs)
	myAdvCommon.CurrentStageSpawns = packet.SpawnWaves
	myAdvCommon.AreaFlag = int(packet.AreaFlag)
	myAdvCommon.Difficulty = int(packet.Difficulty)
	myAdvCommon.HighestStageNo = packet.HighestStageNo
	myAdvCommon.HighestStageTime = i64ToTime(packet.HighestStageUs)
	myAdvCommon.HighestStageDiff = int(packet.HighestDifficulty)

	this.store.MateReg.Adv.DropDailyLimit = genv.NewMateAdvDropDailyLimit()
	for _, v := range packet.MadDailyLimits {
		this.store.MateReg.Adv.DropDailyLimit.DropCounts[v.PackNo] = int(v.Amount)
	}

	this.handleFoundMonsters(packet.FoundMonsters)
	return packet, this.handleReward(&packet.Reward)

}

func (this *FKaiju) onAdvEncounterAreaBoss() (l2c.IPacket, error) {
	packet := &l2c.FAdvEncounterAreaBoss{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.AreaFlag = int(packet.AreaFlag)

	return packet, nil
}

func (this *FKaiju) onAdvChallengeAreaBoss() (l2c.IPacket, error) {
	packet := &l2c.FAdvChallengeAreaBoss{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myAdvCommon.CurrentStageTime = i64ToTime(packet.StageUs)
	myAdvCommon.CurrentStageSpawns = packet.SpawnWaves
	myAdvCommon.AreaFlag = int(packet.AreaFlag)

	return packet, nil
}

func (this *FKaiju) onAdvSummonAreaBoss() (l2c.IPacket, error) {
	packet := &l2c.FAdvSummonAreaBoss{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myAdv := this.store.Adv

	myAdv.SummonStageRow = cms.AdvStage[packet.StageNo]
	myAdv.SummonStageTime = i64ToTime(packet.StageUs)
	myAdv.SummonStageSpawns = packet.SpawnWaves
	myAdv.SummonRepeatCount = int(packet.RepeatCount)
	myAdv.SummonDropMult = int(packet.DropMult)

	return packet, nil
}

func (this *FKaiju) onAdvWinAreaBoss() (l2c.IPacket, error) {
	packet := &l2c.FAdvWinAreaBoss{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myAdv := this.store.Adv

	myAdv.SummonRepeatCount = int(packet.RepeatCount)
	if myAdv.SummonRepeatCount == 0 {
		myAdv.SummonStageRow = nil
		myAdv.SummonStageTime = time.Time{}
		myAdv.SummonStageSpawns = nil
	} else {
		myAdv.SummonStageRow = cms.AdvStage[packet.StageNo]
		myAdv.SummonStageTime = i64ToTime(packet.StageUs)
		myAdv.SummonStageSpawns = packet.SpawnWaves
	}

	this.handleFoundMonsters(packet.FoundMonsters)

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onAdvLoseAreaBoss() (l2c.IPacket, error) {
	packet := &l2c.FAdvLoseAreaBoss{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myAdv := this.store.Adv

	myAdv.SummonStageRow = nil
	myAdv.SummonStageTime = time.Time{}
	myAdv.SummonStageSpawns = nil
	myAdv.SummonRepeatCount = 0

	return packet, nil
}

func (this *FKaiju) onAdvLose() (l2c.IPacket, error) {
	packet := &l2c.FAdvLose{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.Difficulty = int(packet.Difficulty)
	myAdvCommon.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myAdvCommon.CurrentStageTime = i64ToTime(packet.StageUs)
	myAdvCommon.CurrentStageSpawns = packet.SpawnWaves
	myAdvCommon.AreaFlag = int(packet.AreaFlag)

	return packet, nil
}

func (this *FKaiju) onAdvMoveTo() (l2c.IPacket, error) {
	packet := &l2c.FAdvMoveTo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var myAdvCommon *genv.FAdvCommon
	if packet.AdvType == cms.AdvTypeHero {
		myAdvCommon = &this.store.Adv.FAdvCommon
	} else {
		myAdvCommon = &this.store.MateReg.Adv.FAdvCommon
	}

	myAdvCommon.Difficulty = int(packet.Difficulty)
	myAdvCommon.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myAdvCommon.CurrentStageTime = i64ToTime(packet.StageUs)
	myAdvCommon.CurrentStageSpawns = packet.SpawnWaves
	myAdvCommon.AreaFlag = int(packet.AreaFlag)

	return packet, nil
}

func (this *FKaiju) onHeroStatus() (l2c.IPacket, error) {
	packet := &l2c.FHeroStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	var err error
	myHero := genv.NewUser()
	myHero.RegServer = packet.RegServer
	if myHero.LvRow, err = cms.GetHeroLv(int(packet.Lv)); err != nil {
		return nil, err
	}
	myHero.GirlCombatPower = packet.GirlCombatPower
	myHero.LordCombatPower = packet.LordCombatPower
	myHero.DarkLv = int(packet.DarkLv)
	myHero.PaidInstallment = int(packet.PaidInstallment)

	// talent status
	talentStatus := myHero.TalentStatus
	talentStatus.PresetInfo = genv.NewTalentPresetInfo()
	talentStatus.PresetInfo.TalentPresets = talent.ToTalentPresets(packet.TalentPresets)

	myHero.Equip = toStoreEquip(packet.Equip)

	// weapon mastery
	if len(packet.WeaponMastery) != int(cms.WeaponMasteryTypeMax) {
		return nil, fmt.Errorf("Weapon mastery count mismatch.")
	}

	myHero.WeaponMastery = genv.NewWeaponMastery()

	for i, elem := range packet.WeaponMastery {
		if cms.GetWeaponMasteryMaxSlots(cms.EWeaponMasteryType(i)) != len(elem.Slots) {
			return nil, fmt.Errorf("Weapon mastery type %s count mismatch", cms.EWeaponMasteryType(i).String())
		}
		for j, val := range elem.Slots {
			myHero.WeaponMastery[i][val.MasterySlot] = &elem.Slots[j]
		}
	}

	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)
	myHero.Lumi = loadLumiFromProto(packet)
	myHero.SkillPresets = genv.NewSkillPresets()
	myHero.MasekiPresets = loadMasekiPresetsFromProto(packet)
	myHero.Collection = toStoreCollection(packet.Collection)

	if len(packet.TalentAutoCfg.Cfgs) > 0 {
		myHero.TalentStatus.PresetInfo.AutoCfgs = talent.ToTalentAutoCfg(packet.TalentAutoCfg)
	}

	copy(myHero.CpContents, packet.CpContents)
	myHero.CombatPreset = toStoreCombatPreset(packet.CombatPresets)

	this.store.User = myHero
	return packet, nil
}

func (this *FKaiju) onHuntStatus() (l2c.IPacket, error) {
	packet := &l2c.FHuntStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	CurrentStageRow, ok := cms.AdvStage[packet.CurrentStageNo]
	if !ok {
		CurrentStageRow = nil
	}
	HuntConditionRow, ok := cms.HuntCond[cms.FHuntCondNo(packet.HuntCondNo)]
	if !ok {
		HuntConditionRow = nil
	}

	myHunt := &genv.FHunt{
		Area1No:            packet.Area1No,
		Area2No:            packet.Area2No,
		Area3No:            packet.Area3No,
		CurrentStageRow:    CurrentStageRow,
		CurrentStageTime:   i64ToTime(packet.CurrentStageUs),
		CurrentStageSpawns: packet.SpawnWaves,
		HuntConditionRow:   HuntConditionRow,
		ResetCounter:       int(packet.ResetCounter),
		RemainTimeInSec:    packet.RemainTimeSec,
		TotalStageCount:    int(packet.TotalStageCount),
		AccRewards:         genv.NewHuntRewards(),
		HuntState:          packet.HuntState,
	}

	myHunt.AccRewards.Items = packet.AccRewards
	this.store.HuntContent.Hunt = myHunt
	this.store.HuntContent.TrainingInfo.FromProto(&packet.TrainingStatus)

	return packet, nil
}

func (this *FKaiju) onHuntCreate() (l2c.IPacket, error) {
	packet := &l2c.FHuntCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHunt := this.store.HuntContent.Hunt

	CurrentStageRow, ok := cms.AdvStage[packet.StageNo]
	if !ok {
		CurrentStageRow = nil
	}
	myHunt.CurrentStageRow = CurrentStageRow
	myHunt.ResetCounter = int(packet.ResetCounter)
	myHunt.CurrentStageSpawns = packet.SpawnWaves
	myHunt.RemainTimeInSec = packet.RemainTimeSec
	myHunt.HuntState = packet.HuntState

	return packet, this.applyItemDiff(packet.Items)
}

func (this *FKaiju) onHuntWin() (l2c.IPacket, error) {
	packet := &l2c.FHuntWin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHunt := this.store.HuntContent.Hunt

	myHunt.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myHunt.CurrentStageTime = i64ToTime(packet.StageUs)
	myHunt.CurrentStageSpawns = packet.SpawnWaves
	myHunt.RemainTimeInSec = packet.RemainTimeSec
	myHunt.HuntState = packet.HuntState

	this.handleReward(&packet.Reward)

	return packet, nil
}

func (this *FKaiju) onHuntLose() (l2c.IPacket, error) {
	packet := &l2c.FHuntLose{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHunt := this.store.HuntContent.Hunt

	myHunt.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myHunt.CurrentStageTime = i64ToTime(packet.StageUs)
	myHunt.CurrentStageSpawns = packet.SpawnWaves
	myHunt.RemainTimeInSec = packet.RemainTimeSec
	myHunt.HuntState = packet.HuntState

	return packet, nil
}

func (this *FKaiju) onHuntChange() (l2c.IPacket, error) {
	packet := &l2c.FHuntChange{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHunt := this.store.HuntContent.Hunt

	if myHunt.CurrentStageRow.No == packet.StageNo {
		return nil, fmt.Errorf("Same current stage")
	}

	myHunt.CurrentStageRow = cms.AdvStage[packet.StageNo]
	myHunt.CurrentStageTime = i64ToTime(packet.StageUs)
	myHunt.CurrentStageSpawns = packet.SpawnWaves
	myHunt.RemainTimeInSec = packet.RemainTimeSec
	myHunt.HuntState = packet.HuntState

	return packet, nil
}

func (this *FKaiju) onHuntPause() (l2c.IPacket, error) {
	packet := &l2c.FHuntPause{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if packet.HuntState != cms.HuntStateStopped {
		return nil, fmt.Errorf("Hunt must be stopped")
	}

	myHunt := this.store.HuntContent.Hunt
	myHunt.HuntState = packet.HuntState
	myHunt.RemainTimeInSec = packet.RemainTimeSec

	return packet, nil
}

func (this *FKaiju) onHuntResume() (l2c.IPacket, error) {
	packet := &l2c.FHuntResume{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if packet.HuntState != cms.HuntStatePlaying {
		return nil, fmt.Errorf("Hunt must not be paused")
	}

	myHunt := this.store.HuntContent.Hunt
	myHunt.HuntState = packet.HuntState
	myHunt.RemainTimeInSec = packet.RemainTimeSec

	return packet, nil
}

func (this *FKaiju) onHuntTraining() (l2c.IPacket, error) {
	packet := &l2c.FHuntTrain{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHuntTrainingInfo := this.store.HuntContent.TrainingInfo
	upType := cms.HuntTrainingUpTypeStep
	if myHuntTrainingInfo.Grade != packet.Grade {
		upType = cms.HuntTrainingUpTypeGrade
	} else if myHuntTrainingInfo.Lv != packet.Lv {
		upType = cms.HuntTrainingUpTypeLv
	}

	myHuntTrainingInfo.Grade = packet.Grade
	myHuntTrainingInfo.Lv = packet.Lv
	if packet.Training.PackNo != cms.HuntTrainingPackNoInvalid {
		training, ok := myHuntTrainingInfo.Trainings[packet.Training.PackNo]
		if !ok {
			training = genv.NewHuntTrainingEx(packet.Training.PackNo)
		}
		if myHuntTrainingInfo.Trainings == nil {
			myHuntTrainingInfo.Trainings = make(genv.FHuntTrainings)
		}
		if training = genv.ToHuntTrainingEx(&packet.Training); training != nil {
			myHuntTrainingInfo.Trainings[training.Row.No] = training
		}
	}
	myHuntTrainingInfo.ResetStep(upType)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTalentDarkLevelUp() (l2c.IPacket, error) {
	packet := &l2c.FTalentDarkLvUp{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User

	myHero.DarkLv = int(packet.DarkLv)
	myHero.PaidInstallment = int(packet.PaidInstallment)
	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onTalentCreate() (l2c.IPacket, error) {
	packet := &l2c.FTalentCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	if packet.TalentCandi.No != cms.TalentNoInvalid {
		myHero.TalentStatus.TalentCandi = &packet.TalentCandi
	} else {
		myHero.TalentStatus.TalentCandi = nil
	}

	return packet, nil
}

func (this *FKaiju) onTalentCreateAuto() (l2c.IPacket, error) {
	packet := &l2c.FTalentCreateAuto{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User

	if packet.TalentCandi.No != cms.TalentNoInvalid {
		myHero.TalentStatus.TalentCandi = &packet.TalentCandi
	} else {
		myHero.TalentStatus.TalentCandi = nil
	}

	return packet, nil
}

func (this *FKaiju) onTalentCreateAutoSet() (l2c.IPacket, error) {
	packet := &l2c.FTalentCreateAutoSet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	talentStatus := this.store.User.TalentStatus
	if talentStatus.PresetInfo.AutoCfgs == nil {
		talentStatus.PresetInfo.AutoCfgs = genv.NewFTalentAutoCfgEx()
	}

	talentStatus.PresetInfo.AutoCfgs.Grade = packet.Grade
	talentStatus.PresetInfo.AutoCfgs.Batch = packet.Batch
	talentStatus.PresetInfo.AutoCfgs.Cfgs[packet.Property.Preset] = packet.Property

	return packet, nil
}

func (this *FKaiju) onTalentConfirm() (l2c.IPacket, error) {
	packet := &l2c.FTalentConfirm{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	if packet.NeedTalentUpdate && myHero.TalentStatus.TalentCandi != nil {
		myHero.TalentStatus.TalentCandi.Preset = packet.TargetPreset
		myHero.EmplaceTalent(myHero.TalentStatus.TalentCandi)
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	if len(packet.Reward.OkItems) > 0 {
		return packet, this.handleReward(&packet.Reward)
	}
	return packet, nil
}

func (this *FKaiju) onTalentSetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FTalentPresetNameSet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User

	talentPreset := myHero.TalentStatus.PresetInfo.TalentPresets[packet.Preset]
	talentPreset.Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onTalentUnsetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FTalentPresetNameUnset{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User

	talentPreset := myHero.TalentStatus.PresetInfo.TalentPresets[packet.Preset]
	talentPreset.Name = ""

	return packet, nil
}

func (this *FKaiju) onItemCombine() (l2c.IPacket, error) {
	packet := &l2c.FItemCombine{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onItemDpTransform() (l2c.IPacket, error) {
	packet := &l2c.FItemDpTransform{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Inven.DpTransformedItems[packet.ItemNo] = true

	return packet, nil
}

func (this *FKaiju) onItemCancelDpTransform() (l2c.IPacket, error) {
	packet := &l2c.FItemCancelDpTransform{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.store.Inven.DpTransformedItems, packet.ItemNo)

	return packet, nil
}

func (this *FKaiju) onItemUnbox() (l2c.IPacket, error) {
	packet := &l2c.FItemUnbox{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onItemChangeLock() (l2c.IPacket, error) {
	packet := &l2c.FItemChangeLock{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if len(packet.ItemStatus) != 1 {
		return packet, fmt.Errorf("ItemChangeLock: should be 1 item")
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onItemEnchantOpt() (l2c.IPacket, error) {
	packet := &l2c.FItemEnchantOpt{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSummonStatus() (l2c.IPacket, error) {
	packet := &l2c.FSummonStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Summon = &genv.FSummon{
		Wass:    toStoreWass(packet.Wass),
		Lvs:     make(map[cms.FSummonLvPackNo]*genv.FSummonLv),
		Globals: toStoreSummonGlobals(packet.Globals),
	}

	for i, was := range this.store.Summon.Wass {
		lvNo := was.Row.SummonLvPackNo
		if slv := this.store.Summon.Lvs[lvNo]; slv != nil {
			was.FSummonLv = slv
		} else {
			was.FSummonLv = &genv.FSummonLv{
				Lv:  int(packet.Wass[i].Lv),
				Exp: int(packet.Wass[i].Exp),
			}
			this.store.Summon.Lvs[lvNo] = was.FSummonLv
		}
	}

	this.summonResetCounter = packet.ResetCounter

	return packet, nil
}

func (this *FKaiju) onSummonWasGazua() (l2c.IPacket, error) {
	packet := &l2c.FSummonWasGazua{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if err := this.applyItemDiff(packet.ItemDiff); err != nil {
		return nil, err
	}

	mySummon := this.store.Summon

	packRow := cms.SummonWasPack[packet.No]
	was := mySummon.Wass[packRow.PackIndex]
	was.Exp = int(packet.Exp)
	was.Lv = int(packet.Lv)

	costRow := cms.SummonCost[packet.BtnNo]
	btn := &was.Buttons[costRow.BtnSeq-1]
	btn.Count = packet.BtnCount
	btn.AccCount = packet.BtnAccCount

	return packet, nil
}

func (this *FKaiju) onSummonWasExchange() (l2c.IPacket, error) {
	packet := &l2c.FSummonWasExchange{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onSummonGlobalGazua() (l2c.IPacket, error) {
	packet := &l2c.FSummonGlobalGazua{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	board := this.Store().Summon.FindGlobalBoard(packet.PackNo)
	fromProtoSummonGlobal(&packet.SummonGlobal, board)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onSummonGlobalSelectSummonItem() (l2c.IPacket, error) {
	packet := &l2c.FSummonGlobalSelectSummonItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	board := this.Store().Summon.FindGlobalBoard(packet.PackNo)
	board.SelectedNo = packet.SelectedNo

	return packet, nil
}

func (this *FKaiju) onJobStatus() (l2c.IPacket, error) {
	packet := &l2c.FJobStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Job = &genv.FJob{
		GirlJobRow: cms.Job[packet.GirlJobNo],
		LordJobRow: cms.Job[packet.LordJobNo],
	}

	myJob := this.store.Job

	myJob.QuestPackStates = make([]cms.EJobQuestPackState, len(packet.AllQuestPacks))
	for i, pack := range packet.AllQuestPacks {
		myJob.QuestPackStates[i] = pack.State
	}

	myJob.UnlockedQuestPacks = toUnlockedJobQuestPacks(packet.UnlockedQuestPacks)

	if err := wjob.InitActiveQuestPacks(myJob); err != nil {
		return packet, err
	}

	this.store.JobAwak = genv.NewDefaultJobAwak()
	for i := range packet.AwakEntries {
		this.setJobAwakEntry(&packet.AwakEntries[i])
	}
	for i := range packet.AwakAttrGroups {
		this.setJobAwakAttrGroup(&packet.AwakAttrGroups[i])
	}
	this.store.JobAwak.EnchantCount = int(packet.AwakEnchantCount)
	this.store.JobAwak.EnchantCost = int(packet.AwakEnchantCost)

	return packet, nil
}

func (this *FKaiju) onJobRewardQuest() (l2c.IPacket, error) {
	packet := &l2c.FJobRewardQuest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	row := cms.JobQuest[packet.Quest.No]
	this.forceJobQuest(row, cms.QuestStateRewarded, uint16(row.QuestCount))

	return packet, this.applyItemDiff(packet.Rewards)
}

func (this *FKaiju) onJobPromote() (l2c.IPacket, error) {
	packet := &l2c.FJobPromote{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myJob := this.store.Job

	jobRow := cms.Job[packet.No]
	if packet.Stance == cms.HeroStanceGirl {
		myJob.GirlJobRow = jobRow
	} else {
		myJob.LordJobRow = jobRow
	}

	for i, pack := range packet.AllQuestPacks {
		myJob.QuestPackStates[i] = pack.State
	}

	myJob.UnlockedQuestPacks = toUnlockedJobQuestPacks(packet.UnlockedQuestPacks)

	if err := wjob.InitActiveQuestPacks(myJob); err != nil {
		return packet, err
	}

	return packet, nil
}

func (this *FKaiju) onJobReset() (l2c.IPacket, error) {
	packet := &l2c.FJobReset{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myJob := this.store.Job

	jobRow := cms.Job[packet.No]
	if packet.Stance == cms.HeroStanceGirl {
		myJob.GirlJobRow = jobRow
	} else {
		myJob.LordJobRow = jobRow
	}

	if err := wjob.InitActiveQuestPacks(myJob); err != nil {
		return packet, err
	}

	this.store.JobAwak.EnchantCost = int(packet.AwakEnchantCost)
	for i := range packet.AwakAttrGroups {
		this.setJobAwakAttrGroup(&packet.AwakAttrGroups[i])
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onJobOpenAwak() (l2c.IPacket, error) {
	packet := &l2c.FJobOpenAwak{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.setJobAwakEntry(&co.FJobAwakEntry{
		No:       packet.No,
		IsOpened: true,
	})

	for i := range packet.AttrGroups {
		this.setJobAwakAttrGroup(&packet.AttrGroups[i])
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onJobEnchantAwak() (l2c.IPacket, error) {
	packet := &l2c.FJobEnchantAwak{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.JobAwak.EnchantCount = int(packet.EnchantCount)
	this.store.JobAwak.EnchantCost = int(packet.EnchantCost)

	for i := range packet.AttrGroups {
		this.setJobAwakAttrGroup(&packet.AttrGroups[i])
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onJobExchangeAwak() (l2c.IPacket, error) {
	packet := &l2c.FJobExchangeAwak{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onPresetSetCpSubType() (l2c.IPacket, error) {
	packet := &l2c.FPresetSetCpSubType{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.applyCpSub(&packet.Sub)

	return packet, nil
}

func (this *FKaiju) onPresetSetCpContent() (l2c.IPacket, error) {
	packet := &l2c.FPresetSetCpContent{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.CpContents[packet.Content.ContentType] = packet.Content.Preset
	myHero.CombatPreset.Entries[packet.CombatPreset.Preset].FCombatPreset = packet.CombatPreset

	return packet, nil
}

func (this *FKaiju) onPresetSetCpName() (l2c.IPacket, error) {
	packet := &l2c.FPresetSetCpName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.CombatPreset.Entries[packet.Preset].Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onPresetSetMasekiName() (l2c.IPacket, error) {
	packet := &l2c.FPresetSetMasekiName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiPresets.Presets[packet.Preset].Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onPresetBindMaseki() (l2c.IPacket, error) {
	packet := &l2c.FPresetBindMaseki{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	presets := this.store.User.MasekiPresets.Presets[:]
	presets[packet.Preset].Slots[packet.SlotIndex] = packet.ItemId

	return packet, nil
}

func (this *FKaiju) onPresetUnbindMaseki() (l2c.IPacket, error) {
	packet := &l2c.FPresetUnbindMaseki{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	presets := this.store.User.MasekiPresets.Presets[:]
	presets[packet.Preset].Slots[packet.SlotIndex] = cms.ItemIdInvalid

	return packet, nil
}

func (this *FKaiju) onPresetDecomposeMaseki() (l2c.IPacket, error) {
	packet := &l2c.FPresetDecomposeMaseki{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	for _, pos := range packet.RemovedAt {
		presets := this.store.User.MasekiPresets.Presets[:]
		presets[pos.Preset].Slots[pos.SlotIndex] = cms.ItemIdInvalid
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}
func (this *FKaiju) onSocialRegisterRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialRegisterRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.RegServer = packet.RegServer

	return packet, nil
}

func (this *FKaiju) onSocialGetAdvRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetAdvRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	dst := &this.store.Ranking.Entries[cms.RankingTypeStage]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetAntRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetAntRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	packRow := cms.RankingPack[packet.PackNo]
	dst := &this.store.Ranking.Entries[packRow.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetDgMainRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetDgMainRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	packRow := cms.RankingPack[packet.PackNo]
	dst := &this.store.Ranking.Entries[packRow.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetEventRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetEventRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	packRow := cms.RankingPack[packet.PackNo]
	dst := &this.store.Ranking.Entries[packRow.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetFestivalRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetFestivalRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	packRow := cms.RankingPack[packet.PackNo]
	dst := &this.store.Ranking.Entries[packRow.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetFestivalStageRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetFestivalStageRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	dst := &this.store.Ranking.Entries[cms.RankingTypeFestivalStage]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialFriendAccept() (l2c.IPacket, error) {
	packet := &l2c.FSocialFriendAccept{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSocialLookupPlayer() (l2c.IPacket, error) {
	packet := &l2c.FSocialLookupPlayer{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onSocialTranslateChat() (l2c.IPacket, error) {
	packet := &l2c.FSocialTranslateChat{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onSocialGuildStatus() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.lastGuildStatus = packet

	this.store.User.UserGuild = &co.FUserGuild{
		GuildId:            packet.Guild.GuildId,
		GuildDonationCount: packet.DonationCount,
	}

	return packet, nil
}

func (this *FKaiju) onSocialGuildCreate() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.UserGuild.GuildId = packet.Guild.GuildId

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onSocialGuildJoin() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildJoin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.UserGuild.GuildId = packet.Guild.GuildId

	return packet, nil
}

func (this *FKaiju) onSocialGuildChangeEmblem() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildChangeEmblem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onSocialGuildDisband() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildDisband{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.UserGuild.GuildId = cms.GuildIdInvalid
	this.store.User.UserGuild.GuildDonationCount = 0

	return packet, nil
}

func (this *FKaiju) onSocialGuildGetRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildGetRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	packRow := cms.RankingPack[packet.PackNo]
	dst := &this.store.Ranking.Entries[packRow.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onSocialGuildGetMemberRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGuildGetMemberRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onSocialGetArenaRanking() (l2c.IPacket, error) {
	packet := &l2c.FSocialGetArenaRanking{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Ranking == nil {
		this.store.Ranking = genv.NewRanking()
	}

	dst := &this.store.Ranking.Entries[packet.RankingType]
	dst.MyRefreshTime = time.Now()
	if packet.TopTimeUs != cms.FI64Id(cms.DateTimeZeroUs) {
		dst.TopRefreshTime = i64ToTime(packet.TopTimeUs)
	}

	return packet, nil
}

func (this *FKaiju) onEquipRewards() (l2c.IPacket, error) {
	packet := &l2c.FEquipRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if len(packet.ItemStatus) == 0 {
		return nil, fmt.Errorf("No equip rewards")
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSetEquip() (l2c.IPacket, error) {
	packet := &l2c.FEquipSet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myEquip := this.store.User.Equip
	myEquip.EquipSlot[packet.SlotType] = genv.ToEquipSlot(&packet.Change)
	this.applyCpSub(&packet.CpSub)

	return packet, nil
}

func (this *FKaiju) onEnchantEquip() (l2c.IPacket, error) {
	packet := &l2c.FEquipEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onEquipEnchantWithCommon() (l2c.IPacket, error) {
	packet := &l2c.FEquipEnchantWithCommon{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onEnchantMaxLvEquip() (l2c.IPacket, error) {
	packet := &l2c.FEquipMaxLvEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onEnchantWeaponMastery() (l2c.IPacket, error) {
	packet := &l2c.FWeaponMasteryEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myWeaponMastery := this.store.User.WeaponMastery
	if myWeaponMastery == nil {
		err := fmt.Errorf("WeaponMastery of Kaiju is nil.")
		return nil, err
	}

	weaponMasterySlot := myWeaponMastery[packet.MasteryType][packet.MasterySlot]
	weaponMasterySlot.Step = packet.Step
	weaponMasterySlot.Lv = packet.Lv
	weaponMasterySlot.PaidInstallment = packet.PaidInstallment

	this.applyItemDiff(packet.ItemDiff)

	return packet, nil
}

func (this *FKaiju) onResetWeaponMastery() (l2c.IPacket, error) {
	packet := &l2c.FWeaponMasteryReset{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !cms.IsValidWeaponMasteryType(int32(packet.MasteryType)) {
		return nil, fmt.Errorf("invalid weapon mastery: %d", packet.MasteryType)
	}

	this.store.User.WeaponMastery.Reset(packet.MasteryType)
	this.applyItemDiff(packet.ItemDiff)

	return packet, nil
}

func (this *FKaiju) onHeroMasekiAlchemyStartCreate() (l2c.IPacket, error) {
	packet := &l2c.FHeroMasekiAlchemyStartCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)

	return packet, nil
}

func (this *FKaiju) onHeroMasekiAlchemyFinishCreate() (l2c.IPacket, error) {
	packet := &l2c.FHeroMasekiAlchemyFinishCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onHeroMasekiAlchemyEnchant() (l2c.IPacket, error) {
	packet := &l2c.FHeroMasekiAlchemyEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.MasekiAlchemy = toStoreMasekiAlchemy(&packet.MasekiAlchemy)

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onHeroLumiSetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FHeroLumiSetPresetName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Lumi.Presets[packet.Preset].Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onHeroLumiGazua() (l2c.IPacket, error) {
	packet := &l2c.FHeroLumiGazua{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Lumi.Presets[packet.LumiPreset.Preset] = packet.LumiPreset
	myHero.Lumi.FLumiLv = packet.LumiLv

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onHeroLumiChangeLock() (l2c.IPacket, error) {
	packet := &l2c.FHeroLumiChangeLock{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Lumi.Presets[packet.Preset].Slots[packet.SlotIndex].Locked = packet.Locked

	return packet, nil
}

func (this *FKaiju) onHeroLumiGetLvReward() (l2c.IPacket, error) {
	packet := &l2c.FHeroLumiGetLvReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Lumi.FLumiLv = packet.LumiLv

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onHeroCollectionUnlock() (l2c.IPacket, error) {
	packet := &l2c.FHeroCollectionUnlock{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Collection.Entries[packet.Entry.No] = packet.Entry

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onHeroCollectionEnchantStar() (l2c.IPacket, error) {
	packet := &l2c.FHeroCollectionEnchantStar{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Collection.Entries[packet.Entry.No] = packet.Entry

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onHeroCollectionEnchantLv() (l2c.IPacket, error) {
	packet := &l2c.FHeroCollectionEnchantLv{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myHero := this.store.User
	myHero.Collection.Entries[packet.Entry.No] = packet.Entry

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSkillRewards() (l2c.IPacket, error) {
	packet := &l2c.FSkillRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if len(packet.ItemStatus) == 0 {
		return nil, fmt.Errorf("No equip rewards")
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSkillEnchant() (l2c.IPacket, error) {
	packet := &l2c.FSkillEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSkillEnchantMaxLv() (l2c.IPacket, error) {
	packet := &l2c.FSkillMaxLvEnchant{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onSkillSetPreset() (l2c.IPacket, error) {
	packet := &l2c.FSkillSetPreset{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	mySkillPresets := this.Store().User.SkillPresets
	(*mySkillPresets)[packet.SkillPreset.Preset] = &packet.SkillPreset

	return packet, nil
}

func (this *FKaiju) onSkillSetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FSkillSetPresetName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	mySkillPresets := this.Store().User.SkillPresets
	skillPreset := (*mySkillPresets)[packet.Preset]
	skillPreset.Name = packet.Name

	return packet, nil
}

func (this *FKaiju) onSkillUnsetPresetName() (l2c.IPacket, error) {
	packet := &l2c.FSkillUnsetPresetName{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	mySkillPresets := this.Store().User.SkillPresets
	skillPreset := (*mySkillPresets)[packet.Preset]
	skillPreset.Name = ""

	return packet, nil
}

func (this *FKaiju) onMailStatus() (l2c.IPacket, error) {
	packet := &l2c.FMailStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	refreshMailbox(this.store, packet.Mails, packet.MoreMailsAvailable)

	return packet, nil
}

func (this *FKaiju) onTrackStatus() (l2c.IPacket, error) {
	packet := &l2c.FTrackStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Track == nil {
		this.store.Track = genv.NewTrack()
	}

	// Clear old data
	this.store.Track.FestivalScheduleMap = make(map[cms.FFestivalScheduleNo]*genv.FFestivalSchedule)
	this.store.Track.PassMap = make(map[cms.FPassPackNo]*genv.FPass)
	this.store.Track.QuestGroupMap = make(map[cms.FQuestPackNo]*genv.FQuestGroup)
	this.store.Track.PlayTracks = make(map[string]int32)

	fromProtoFestivals(packet.Festivals, this.store.Track)
	fromProtoEvents(packet.Events, this.store.Track)
	fromProtoPasses(packet.Passes, this.store.Track)
	fromProtoQuestGroups(packet.QuestGroups, this.store.Track)
	fromProtoPlayTracks(packet.PlayTracks, this.store.Track)
	fromProtoGuideQuest(packet.GuideQuest, this.store.Track)
	fromProtoDayMissions(packet.DayMissions, this.store.Track)
	fromProtoHuntWantedQuests(packet.HuntWantedQuests, this.store.Track)

	return packet, nil
}

func (this *FKaiju) onCheckInStatus() (l2c.IPacket, error) {
	packet := &l2c.FCheckInStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.CheckIn == nil {
		this.store.CheckIn = genv.NewCheckIn()
	} else {
		this.store.CheckIn.MapByDaily = make(map[cms.FDailyRewardPackNo]*genv.FDailyCheckIn)
		this.store.CheckIn.MapByOnline = make(map[cms.FTimeRewardPackNo]*genv.FOnlineCheckIn)
	}
	this.lastCheckInStatus = packet

	for i := range packet.DailyCheckIns {
		src := &packet.DailyCheckIns[i]
		this.store.CheckIn.MapByDaily[src.No] = toStoreDailyCheckIn(src)
	}

	for i := range packet.Online {
		dst := &genv.FOnlineCheckIn{
			Row:            cms.TimeRewardPack[packet.Online[i].PackNo],
			CheckInTime:    time.Now().Add(time.Duration(packet.NextCheckInSec) * time.Second),
			AccCount:       int(packet.Online[i].DurationSec) / gconf.TimeRewardIntervalSec,
			AccItems:       make(map[cms.FItemNo]*gconf.FItem),
			MaxDurationSec: int(packet.Online[i].MaxDurationSec),
		}
		for _, item := range packet.Online[i].DisplayItems {
			row := cms.Item[item.No]
			dst.AccItems[item.No] = &gconf.FItem{Row: row, Amount: int(item.Amount)}
		}
		this.store.CheckIn.MapByOnline[dst.Row.No] = dst
	}

	if err := this.applyItemDiff(packet.Offline.ItemDiff); err != nil {
		return packet, err
	}

	if err := this.applyItemStatus(packet.ItemTicketStatus); err != nil {
		return packet, err
	}

	for i := range packet.AdTickets {
		src := &packet.AdTickets[i]
		dst := this.store.CheckIn.AdTickets[i]
		toStoreAdTicket(src, dst)
	}

	for i := range packet.ItemTickets {
		src := &packet.ItemTickets[i]
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	this.store.CheckIn.Friends = packet.Friends

	return packet, nil
}

func (this *FKaiju) onShopStatus() (l2c.IPacket, error) {
	packet := &l2c.FShopStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.Shop = &genv.FShop{
		Entries:     toStoreShopEntries(packet.Shops),
		DominoDeals: toStoreShopDominoDeals(packet.DominoDeals),
	}

	return packet, nil
}

func (this *FKaiju) onMailReceiveItems() (l2c.IPacket, error) {
	packet := &l2c.FMailReceiveItems{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myMailbox := this.store.Mailbox
	mail, ok := myMailbox.Mails.Get(packet.MailState.MailId)
	if !ok {
		return nil, fmt.Errorf("No matching mail for %d", packet.MailState.MailId)
	}
	mail.RewardedUs = packet.RewardedUs
	mail.State = packet.MailState.State

	this.applyItemStatus(packet.ItemStatus)

	return packet, nil
}

func (this *FKaiju) onMailReceiveAllItems() (l2c.IPacket, error) {
	packet := &l2c.FMailReceiveAllItems{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	refreshMailbox(this.store, packet.Mails, packet.MoreMailsAvailable)

	this.applyItemStatus(packet.ItemStatus)

	return packet, nil
}

func (this *FKaiju) onMailDelete() (l2c.IPacket, error) {
	packet := &l2c.FMailDelete{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	refreshMailbox(this.store, packet.Mails, packet.MoreMailsAvailable)

	return packet, nil
}

func (this *FKaiju) onDgStatus() (l2c.IPacket, error) {
	packet := &l2c.FDgStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Dungeon == nil {
		this.store.Dungeon = genv.NewDungeon()
	}
	myDungeon := this.store.Dungeon
	myInven := this.store.Inven

	antStatus := packet.DgAntStatus

	for _, antScore := range antStatus.AntScores {
		ant := getOrCreateAntIfnotExists(myDungeon, antScore.AntPackNo)
		ant.DgScore = antScore.Score
	}

	for _, antQuest := range antStatus.AntQuests {
		ant := getOrCreateAntIfnotExists(myDungeon, antQuest.AntPackNo)
		for _, qEntry := range antQuest.QuestEntries {
			ant.SetQuestEntry(qEntry.State, &qEntry)
		}
	}
	for _, antCamper := range antStatus.AntCampers {
		ant := getOrCreateAntIfnotExists(myDungeon, antCamper.AntPackNo)
		dgCamper := antCamper.Camper
		ant.Campers[dgCamper.Slot] = genv.NewCamper(dgCamper.Slot, myInven.MapByMateNo[dgCamper.MateNo])
		ant.Campers[dgCamper.Slot].StartedTime = time.Unix(int64(dgCamper.StartedUs), 0)
	}

	myDungeon.ClearTrainings()
	for _, training := range antStatus.Trainings {
		myDungeon.Trainings[training.TrainingNo] = &training
	}

	myDungeon.ClearFacilities()
	for _, facility := range antStatus.Facilities {
		myDungeon.Facilities[facility.No] = &genv.FDgFacilityEx{
			FDgFacility: co.FDgFacility{
				No: facility.No,
				Lv: facility.Lv,
			},
			Row: cms.DgAnt04[facility.No],
		}
	}

	myDungeon.Mains.FromProto(packet.DgMainStatus.DgMains)

	return packet, nil
}

func (this *FKaiju) onDgGuildRaidStatus() (l2c.IPacket, error) {
	packet := &l2c.FDgGuildRaidStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	row := cms.GuildRaid[packet.GuildRaidNo]
	if row == nil {
		return nil, fmt.Errorf("invalid guild raid no: %d", packet.GuildRaidNo)
	}

	this.DgGuildRaidInfo = FDgGuildRaidInfo{
		FDgGuildRaidStatus: *packet,
		GuildRaidRow:       row,
		UnrewardedBossCnt:  packet.UnrewardedBossCnt,
	}

	return packet, nil
}

func (this *FKaiju) onDgEnterGuildRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterGuildRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	row := cms.GuildRaid[packet.GuildRaidNo]
	if row == nil {
		return nil, fmt.Errorf("invalid guild raid no: %d", packet.GuildRaidNo)
	}

	this.DgGuildRaidInfo.GuildRaidNo = packet.GuildRaidNo
	this.DgGuildRaidInfo.GuildRaidRow = row
	this.DgGuildRaidInfo.CurAccDamage = packet.StartDamage

	return packet, nil
}

func (this *FKaiju) onDgFetchGuildRaidClearRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgFetchGuildRaidClearRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.DgGuildRaidInfo.RewardedRaidNo = packet.RewardedRaidNo

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEndGuildRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEndGuildRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	row := cms.GuildRaid[packet.NextRaidNo]
	this.DgGuildRaidInfo.GuildRaidNo = packet.NextRaidNo
	this.DgGuildRaidInfo.GuildRaidRow = row
	this.DgGuildRaidInfo.CurAccDamage = packet.NextStartDamage
	this.DgGuildRaidInfo.WinAccDamage = packet.WinAccDamage
	this.DgGuildRaidInfo.SupportTokenCnt = packet.SupportTokenCnt
	this.DgGuildRaidInfo.IsKiller = packet.IsKiller
	this.DgGuildRaidInfo.UnrewardedBossCnt = packet.UnrewardedBossCnt

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEnterAnt() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterAnt{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myInven := this.store.Inven

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, packet.AntPackNo)
	if packet.StageNo != cms.DgStageNoInvalid {
		ant.CurrentStageRow = cms.DgStage[packet.StageNo]
		ant.CurrentStageSpawns = packet.SpawnWaves
	}
	for _, qEntry := range packet.QuestEntries {
		ant.SetQuestEntry(qEntry.State, &qEntry)
	}
	for _, dgCamper := range packet.Campers {
		ant.Campers[dgCamper.Slot] = genv.NewCamper(dgCamper.Slot, myInven.MapByMateNo[dgCamper.MateNo])
		ant.Campers[dgCamper.Slot].StartedTime = time.Unix(int64(dgCamper.StartedUs), 0)
	}

	return packet, nil
}

func (this *FKaiju) onDgWinAnt() (l2c.IPacket, error) {
	packet := &l2c.FDgWinAnt{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, packet.AntPackNo)
	ant.StageNo = packet.StageNo
	ant.CurrentStageRow = cms.DgStage[packet.StageNo]
	ant.CurrentStageSpawns = packet.SpawnWaves
	for _, qEntry := range packet.QuestEntries {
		ant.SetQuestEntry(qEntry.State, &qEntry)
	}

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onDgAntRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgAntRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := this.store.Dungeon.Ants[packet.AntPackNo]
	ant.SetQuestEntry(packet.QuestEntry.State, &packet.QuestEntry)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgSweepAnt() (l2c.IPacket, error) {
	packet := &l2c.FDgSweepAnt{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, packet.AntPackNo)
	for _, qEntry := range packet.QuestEntries {
		ant.SetQuestEntry(qEntry.State, &qEntry)
	}

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onDgLoseAnt() (l2c.IPacket, error) {
	packet := &l2c.FDgLoseAnt{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := this.store.Dungeon.Ants[packet.AntPackNo]
	ant.StartTime = time.Time{}
	ant.FinishedTime = time.Time{}

	return packet, nil
}

func (this *FKaiju) onDgStartTraining() (l2c.IPacket, error) {
	packet := &l2c.FDgStartTraining{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myDungeon := this.store.Dungeon
	myDungeon.Trainings[packet.Training.TrainingNo] = &packet.Training

	return packet, nil
}

func (this *FKaiju) onDgFinishTraining() (l2c.IPacket, error) {
	packet := &l2c.FDgFinishTraining{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if packet.Success {
		myDungeon := this.store.Dungeon
		myDungeon.Trainings[packet.Training.TrainingNo] = &packet.Training
	}

	for _, adTicket := range packet.AdTickets {
		dst := genv.GetAdTicket(this.store.CheckIn, adTicket.No)
		toStoreAdTicket(&adTicket, dst)
	}
	for _, itemTicket := range packet.ItemTickets {
		dst := toStoreItemTicket(&itemTicket)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, nil
}

func (this *FKaiju) onDgBoostTraining() (l2c.IPacket, error) {
	packet := &l2c.FDgBoostTraining{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myDungeon := this.store.Dungeon
	myDungeon.Trainings[packet.Training.TrainingNo] = &packet.Training

	for _, adTicket := range packet.AdTickets {
		dst := genv.GetAdTicket(this.store.CheckIn, adTicket.No)
		toStoreAdTicket(&adTicket, dst)
	}
	for _, itemTicket := range packet.ItemTickets {
		dst := toStoreItemTicket(&itemTicket)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, nil
}

func (this *FKaiju) onDgInstantFinishTraining() (l2c.IPacket, error) {
	packet := &l2c.FDgInstantFinishTraining{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myDungeon := this.store.Dungeon
	myDungeon.Trainings[packet.Training.TrainingNo] = &packet.Training

	for _, adTicket := range packet.AdTickets {
		dst := genv.GetAdTicket(this.store.CheckIn, adTicket.No)
		toStoreAdTicket(&adTicket, dst)
	}
	for _, itemTicket := range packet.ItemTickets {
		dst := toStoreItemTicket(&itemTicket)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onDgJoinAntCamping() (l2c.IPacket, error) {
	packet := &l2c.FDgJoinAntCamping{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myInven := this.store.Inven
	protoCamer := packet.AntCamper.Camper

	ant := this.store.Dungeon.Ants[packet.AntCamper.AntPackNo]
	ant.Campers[protoCamer.Slot] = genv.NewCamper(protoCamer.Slot, myInven.MapByMateNo[protoCamer.MateNo])
	ant.Campers[protoCamer.Slot].StartedTime = time.Unix(int64(protoCamer.StartedUs), 0)

	return packet, nil
}

func (this *FKaiju) onDgEstimateAntCampingRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgEstimateAntCampingRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onDgConfirmAntCampingRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgConfirmAntCampingRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := this.store.Dungeon.Ants[packet.AntPackNo]
	for _, protoCamper := range packet.Campers {
		delete(ant.Campers, protoCamper.Slot)
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgBuyFacility() (l2c.IPacket, error) {
	packet := &l2c.FDgBuyFacility{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if _, ok := this.store.Dungeon.Facilities[packet.Facility.No]; !ok {
		this.store.Dungeon.Facilities[packet.Facility.No] = &genv.FDgFacilityEx{
			FDgFacility: packet.Facility,
			Row:         cms.DgAnt04[packet.Facility.No],
		}
	}

	for _, adTicket := range packet.AdTickets {
		dst := genv.GetAdTicket(this.store.CheckIn, adTicket.No)
		toStoreAdTicket(&adTicket, dst)
	}
	for _, itemTicket := range packet.ItemTickets {
		dst := toStoreItemTicket(&itemTicket)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onDgEnchantFacility() (l2c.IPacket, error) {
	packet := &l2c.FDgEnchantFacility{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if _, ok := this.store.Dungeon.Facilities[packet.Facility.No]; !ok {
		this.store.Dungeon.Facilities[packet.Facility.No] = &genv.FDgFacilityEx{
			FDgFacility: packet.Facility,
			Row:         cms.DgAnt04[packet.Facility.No],
		}
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgStartReyjaPlay() (l2c.IPacket, error) {
	packet := &l2c.FDgStartReyjaPlay{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, cms.RescureAntPackNo)
	ant.StartTime = time.Unix(int64(packet.StartedUs), 0)

	return packet, nil
}

func (this *FKaiju) onDgEndReyjaPlay() (l2c.IPacket, error) {
	packet := &l2c.FDgEndReyjaPlay{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, cms.ReyjaAntPackNo)
	ant.DgScore = packet.Score
	ant.FinishedTime = time.Now()

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEnchantShelter() (l2c.IPacket, error) {
	packet := &l2c.FDgEnchantShelter{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if packet.Success {
		shelter := this.store.Dungeon.Shelter
		if shelter == nil {
			shelter = genv.NewDgShelterEx()
			this.store.Dungeon.Shelter = shelter
		}
		shelter.Concentration = packet.Concentration
		shelter.Attrs[packet.Attr.No] = &genv.FDgShelterAttrEx{
			FDgShelterAttr: packet.Attr,
			Row:            cms.DgAnt06[packet.Attr.No],
		}
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEndFreyja() (l2c.IPacket, error) {
	packet := &l2c.FDgEndFreyja{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	ant := getOrCreateAntIfnotExists(this.store.Dungeon, packet.AntPackNo)
	ant.DgScore = packet.Score
	ant.FinishedTime = time.Now()

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEstimateFreyjaRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgEstimateFreyjaRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	for _, reward := range packet.Rewards {
		ant := getOrCreateAntIfnotExists(this.store.Dungeon, reward.AntPackNo)
		for _, cand := range reward.ChallengeRewards {
			ant.ChallengeRewards[cand.No] = cand
		}
	}

	return packet, nil
}

func (this *FKaiju) onDgConfirmFreyjaRewards() (l2c.IPacket, error) {
	packet := &l2c.FDgConfirmFreyjaRewards{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	for _, reward := range packet.Rewards {
		ant := getOrCreateAntIfnotExists(this.store.Dungeon, reward.AntPackNo)
		for _, cand := range reward.ChallengeRewards {
			ant.ChallengeRewards[cand.No] = cand
		}
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgEnterMain() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterMain{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dgMain := getOrCreateMainIfnotExists(this.store.Dungeon, packet.MainCatNo)
	if packet.StageNo != cms.DgStageNoInvalid {
		dgMain.CurrentStageRow = cms.DgStage[packet.StageNo]
		dgMain.CurrentStageSpawns = packet.SpawnWaves
	} else {
		dgMain.CurrentStageRow = nil
	}

	return packet, nil
}

func (this *FKaiju) onDgWinMain() (l2c.IPacket, error) {
	packet := &l2c.FDgWinMain{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dgMain := getOrCreateMainIfnotExists(this.store.Dungeon, packet.MainCatNo)
	if packet.StageNo != cms.DgStageNoInvalid {
		dgMain.CurrentStageRow = cms.DgStage[packet.StageNo]
	} else {
		dgMain.CurrentStageRow = nil
	}
	dgMain.CurrentStageSpawns = packet.SpawnWaves
	dgMain.HighestStep = packet.HighestStep

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onDgLoseMain() (l2c.IPacket, error) {
	packet := &l2c.FDgLoseMain{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dgMain, _ := this.store.Dungeon.Mains[packet.MainCatNo]
	dgMain.StartTime = time.Time{}
	dgMain.FinishedTime = time.Time{}

	return packet, nil
}

func (this *FKaiju) onDgEnterMainRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterMainRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dgMain := getOrCreateMainIfnotExists(this.store.Dungeon, packet.MainCatNo)
	dgMain.CurrentStageRow = cms.GetFirstDgMainStage(dgMain.MainCategoryRow)

	return packet, nil
}

func (this *FKaiju) onDgEndMainRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEndMainRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dgMain := getOrCreateMainIfnotExists(this.store.Dungeon, packet.MainCatNo)
	dgMain.Score = packet.Score

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgSweepMain() (l2c.IPacket, error) {
	packet := &l2c.FDgSweepMain{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onDgEnterEvent() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterEvent{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	evt := getOrCreateEventIfnotExists(this.store.Track, packet.EvtTemplPackNo, packet.EvtCatNo)
	if packet.StageNo != cms.DgStageNoInvalid {
		evt.CurrentStageRow = cms.DgStage[packet.StageNo]
		evt.CurrentStageSpawns = packet.SpawnWaves
	} else {
		evt.CurrentStageRow = nil
	}

	return packet, nil
}

func (this *FKaiju) onDgWinEvent() (l2c.IPacket, error) {
	packet := &l2c.FDgWinEvent{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	evt := getOrCreateEventIfnotExists(this.store.Track, packet.EvtTemplPackNo, packet.EvtCatNo)
	if packet.StageNo != cms.DgStageNoInvalid {
		evt.CurrentStageRow = cms.DgStage[packet.StageNo]
	} else {
		evt.CurrentStageRow = nil
	}
	evt.CurrentStageSpawns = packet.SpawnWaves
	evt.HighestStep = packet.HighestStep

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onDgLoseEvent() (l2c.IPacket, error) {
	packet := &l2c.FDgLoseEvent{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	evt := this.store.Track.GetDungeon(packet.EvtTemplPackNo, packet.EvtCatNo)
	evt.StartTime = time.Time{}
	evt.FinishedTime = time.Time{}

	return packet, nil
}

func (this *FKaiju) onDgEnterEventRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEnterEventRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	evt := getOrCreateEventIfnotExists(this.store.Track, packet.EvtTemplPackNo, packet.EvtCatNo)
	evt.CurrentStageRow = cms.GetFirstDgEventStage(evt.EvtCategoryRow)

	return packet, nil
}

func (this *FKaiju) onDgEndEventRaid() (l2c.IPacket, error) {
	packet := &l2c.FDgEndEventRaid{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	evt := getOrCreateEventIfnotExists(this.store.Track, packet.EvtTemplPackNo, packet.EvtCatNo)
	evt.Score = packet.Score

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onDgSweepEvent() (l2c.IPacket, error) {
	packet := &l2c.FDgSweepEvent{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if !packet.ItemTicket.No.IsInvalid() {
		src := &packet.ItemTicket
		dst := toStoreItemTicket(src)
		dst.Item = this.store.Inven.MapByItemNo[dst.Row.TicketItemNo].ToStackItem()
		this.store.CheckIn.MapByItemTicket[dst.Row.No] = dst
	}

	return packet, this.handleReward(&packet.Reward)
}

func (this *FKaiju) onCheatCompletePassQuest() (l2c.IPacket, error) {
	packet := &l2c.FCheatCompletePassQuest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	myPass := trackStore.PassMap[packet.PassPackNo]
	if myPass == nil {
		return nil, fmt.Errorf("no matching pass for %d", packet.PassPackNo)
	}
	if len(myPass.Accum.Quests) == 0 {
		genv.ResetQuestsForPass(&myPass.Accum)
	}
	for _, quest := range myPass.Accum.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateComplete
		}
	}

	return packet, nil
}

func (this *FKaiju) onCheatCompleteQuest() (l2c.IPacket, error) {
	packet := &l2c.FCheatCompleteQuest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	questGroup := this.store.Track.QuestGroupMap[packet.QuestPackNo]
	if len(questGroup.Quests) == 0 {
		genv.ResetQuestsForQuestGroup(questGroup)
	}
	for _, quest := range questGroup.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateComplete
		}
	}

	return packet, nil
}

func (this *FKaiju) onTrackPassRewardQuest() (l2c.IPacket, error) {
	packet := &l2c.FTrackPassRewardQuest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	myPass := trackStore.PassMap[packet.PassPackNo]
	if len(myPass.Accum.Quests) == 0 {
		genv.ResetQuestsForPass(&myPass.Accum)
	}
	for _, quest := range myPass.Accum.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateRewarded
		}
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackQuestReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackQuestReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fromProtoTrackDiff(&packet.TrackDiff, this.store.Track)

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackGuideQuestReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackGuideQuestReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	trackStore := this.store.Track
	if packet.Rewarded {
		trackStore.GuideQuest.Rewarded = true
	} else {
		trackStore.GuideQuest.Row = cms.GuideQuest[packet.NewGuideQuestNo]
		trackStore.GuideQuest.Count = 0
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onTrackCouponRedeem() (l2c.IPacket, error) {
	packet := &l2c.FTrackCouponRedeem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onPvpArenaRegister() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaRegister{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.RegServer = packet.RegServer

	return packet, nil
}

func (this *FKaiju) onPvpArenaHome() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaHome{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.RegServer = packet.RegServer

	if packet.PreSettlementMarginSec <= 0 || packet.PostSettlementMarginSec <= 0 {
		panic("invalid margin seconds in pvp arena home")
	}

	myArena := this.store.User.Pvp.Arena
	myArena.RankingRecords = make(map[cms.ERankingType][]co.FArenaRecord)

	for _, rr := range packet.RankingRecords {
		myArena.RankingRecords[rr.RankingType] = rr.Records
	}

	return packet, nil
}

func (this *FKaiju) onPvpArenaGetCandidates() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaGetCandidates{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	myArena := this.store.User.Pvp.Arena
	myArena.RankingType = cms.ArenaPack[packet.ArenaPackNo].RankingPackNoRow.RankingType
	myArena.Candidates = packet.Candidates

	return packet, nil
}

func (this *FKaiju) onPvpArenaEnter() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaEnter{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.Pvp.Arena.EnterTime = time.Now()
	return packet, this.applyItemDiff(packet.ItemDiff)
}

func (this *FKaiju) onPvpArenaWin() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaWin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.lastArenaRecord.IsWin = true
	this.lastArenaRecord.MyScoreDiff = packet.MyScoreDiff
	this.lastArenaRecord.OppScoreDiff = packet.OppScoreDiff

	return packet, this.applyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onPvpArenaLose() (l2c.IPacket, error) {
	packet := &l2c.FPvpArenaLose{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.lastArenaRecord.IsWin = false
	this.lastArenaRecord.MyScoreDiff = packet.MyScoreDiff
	this.lastArenaRecord.OppScoreDiff = packet.OppScoreDiff

	return packet, nil
}

func (this *FKaiju) handleReward(reward *co.FReward) error {
	lvRow, err := cms.GetHeroLv(int(reward.Lv))
	if err != nil {
		return err
	}
	this.store.User.LvRow = lvRow

	if err = this.applyJobQuests(reward.JobQuests); err != nil {
		return err
	}

	return this.applyItemDiff(reward.OkItems)
}

func (this *FKaiju) handleRewardEx(reward *co.FRewardEx) error {
	lvRow, err := cms.GetHeroLv(int(reward.Lv))
	if err != nil {
		return err
	}
	this.store.User.LvRow = lvRow

	if err = this.applyJobQuests(reward.JobQuests); err != nil {
		return err
	}

	return this.applyItemStatus(reward.OkItemStatus)
}

func (this *FKaiju) handleFoundMonsters(founds []co.FFoundMon) {
	myAdv := this.store.Adv
	for _, src := range founds {
		dst := myAdv.FoundMonMap[src.No]
		if dst == nil {
			myAdv.FoundMonMap[src.No] = toStoreFoundMon(&src)
		} else {
			dst.KillCount += int(src.KillCount)
			dst.LastWinTime = time.Unix(int64(src.LastWinUs), 0)
		}
	}
}

func (this *FKaiju) applyItemStatus(items []co.FItem) error {
	if len(items) == 0 {
		return nil
	}

	for i := range items {
		src := &items[i]
		if src.Id == cms.ItemIdInvalid {
			return fmt.Errorf("invalid item id: no %d", src.No)
		}

		row := cms.Item[src.No]
		if cms.IsUniqueType(row.ItemType) {
			if err := this.applyUniqueItem(src, row); err != nil {
				return err
			}
		} else {
			if err := this.applyStackItem(src, row); err != nil {
				return err
			}
		}
	}
	return nil
}

func (this *FKaiju) applyItemDiff(items []co.FItem) error {
	if len(items) == 0 {
		return nil
	}

	for i := range items {
		src := &items[i]
		if src.Id == cms.ItemIdInvalid {
			return fmt.Errorf("invalid item id: no %d", src.No)
		}

		row := cms.Item[src.No]
		if cms.IsUniqueType(row.ItemType) {
			if err := this.applyUniqueItemDiff(src, row); err != nil {
				return err
			}
		} else {
			if err := this.applyStackItemDiff(src, row); err != nil {
				return err
			}
		}
	}
	return nil
}

func (this *FKaiju) applyUniqueItem(src *co.FItem, row *cms.FItemRow) error {
	if src.Amount == 0 {
		this.removeUniqueItem(src)
		return nil
	}
	if src.Amount == 1 {
		item := this.GetInven().MapByItemId[src.Id]
		if item == nil {
			this.createUniqueItem(src, row)
		} else {
			uitem := item.ToUniqueItem()
			uitem.Lv = int(src.Lv)
			uitem.Opt = src.Opt
			obj, _ := witem.UnmarshalUniqueItemOpt(src.Opt, row)
			uitem.OptObj = obj
		}
		return nil
	}

	return fmt.Errorf("unique item amount must be 1 or 0: no %d", src.No)
}

func (this *FKaiju) applyUniqueItemDiff(src *co.FItem, row *cms.FItemRow) error {
	if src.Amount == -1 {
		this.removeUniqueItem(src)
		return nil
	}
	if src.Amount == 1 {
		this.createUniqueItem(src, row)
		return nil
	}

	return fmt.Errorf("unique item amount must be 1 or -1: no %d", src.No)
}

func (this *FKaiju) applyStackItem(src *co.FItem, row *cms.FItemRow) error {
	ig := this.GetInven().MapByItemNo[src.No]
	if ig == nil {
		this.createStackItem(src, row)
	} else {
		sg := ig.ToStackItem()
		sg.Amount = int(src.Amount)
		sg.SetLv(int(src.Lv))
	}
	return nil
}

func (this *FKaiju) applyStackItemDiff(src *co.FItem, row *cms.FItemRow) error {
	ig := this.GetInven().MapByItemNo[src.No]
	if ig == nil {
		this.createStackItem(src, row)
	} else {
		sg := ig.ToStackItem()
		sg.Amount += int(src.Amount)
		sg.SetLv(int(src.Lv))
	}
	return nil
}

func (this *FKaiju) createStackItem(src *co.FItem, row *cms.FItemRow) {
	sg := &genv.FStackItem{
		Id:     src.Id,
		Row:    row,
		Amount: int(src.Amount),
		Lv:     int(src.Lv),
	}
	this.GetInven().MapByItemId[sg.Id] = sg
	this.GetInven().MapByItemNo[sg.Row.No] = sg
	if sg.Row.EquipNoRow != nil {
		this.GetInven().MapByEquipNo[sg.Row.EquipNo] = sg
	} else if sg.Row.SkillItemNoRow != nil {
		this.GetInven().MapBySkillItemNo[sg.Row.SkillItemNo] = sg
	} else if sg.Row.MateSkillNoRow != nil {
		this.GetInven().MapByMateSkillNo[sg.Row.MateSkillNo] = sg
	} else if sg.Row.MateNoRow != nil {
		this.GetInven().MapByMateNo[sg.Row.MateNo] = genv.NewMate(sg)
	} else if sg.Row.MonToFindNoRow != nil {
		this.GetInven().MapByMonToFindNo[sg.Row.MonToFindNo] = sg
	}
}

func (this *FKaiju) removeUniqueItem(src *co.FItem) {
	item := this.GetInven().MapByItemId[src.Id]
	if item == nil {
		zapper.Error("Unique item not found", "UserId", this.UserId(), "ItemId", src.Id)
		return
	}

	ui := item.ToUniqueItem()
	ug := ui.Group

	delete(ug.Items, src.Id)
	delete(this.GetInven().MapByItemId, src.Id)
}

func (this *FKaiju) createUniqueItem(src *co.FItem, row *cms.FItemRow) {
	var ug *genv.FUniqueItemGroup
	ig := this.GetInven().MapByItemNo[src.No]

	if ig == nil {
		ug = &genv.FUniqueItemGroup{
			Row:   row,
			Items: make(map[cms.FItemId]*genv.FUniqueItem),
		}
		this.GetInven().MapByItemNo[row.No] = ug
	} else {
		ug = ig.ToUniqueGroup()
	}

	ui := &genv.FUniqueItem{
		Id:    src.Id,
		Lv:    int(src.Lv),
		Opt:   src.Opt,
		Group: ug,
	}

	obj, _ := witem.UnmarshalUniqueItemOpt(src.Opt, row)
	ui.OptObj = obj

	ug.Items[src.Id] = ui
	this.GetInven().MapByItemId[src.Id] = ui
}

func (this *FKaiju) applyCheatWas(packet *l2c.FCheatWasSet) error {
	mySummon := this.store.Summon

	packRow := cms.SummonWasPack[packet.No]
	was := mySummon.Wass[packRow.PackIndex]
	was.Exp = int(packet.Exp)
	was.Lv = int(packet.Lv)

	return nil
}

func (this *FKaiju) applyJobQuests(src []co.FJobQuest) error {
	for i := range src {
		if err := this.applyJobQuest(&src[i]); err != nil {
			return err
		}
	}
	return nil
}

func (this *FKaiju) applyJobQuest(src *co.FJobQuest) error {
	myJob := this.store.Job

	row := cms.JobQuest[src.No]
	if row == nil {
		return fmt.Errorf("no job quest: %d", src.No)
	}

	pack := wjob.FindUnlockedQuestPack(myJob, row.JobQuestPackNo)
	if pack == nil {
		return fmt.Errorf("no unlocked job quest pack: %d", row.JobQuestPackNo)
	}

	quest := pack.Quests[row.IndexInPack]
	quest.State = src.State
	quest.Count = src.Count
	return nil
}

func (this *FKaiju) forceJobQuest(row *cms.FJobQuestRow, state cms.EQuestState, count uint16) {
	myJob := this.store.Job

	pack := wjob.FindUnlockedQuestPack(myJob, row.JobQuestPackNo)

	quest := pack.Quests[row.IndexInPack]
	quest.State = state
	quest.Count = count
}

func (this *FKaiju) setJobAwakEntry(src *co.FJobAwakEntry) {
	_, entry := wjob.GetAwakEntry(this.store.JobAwak, src.No)
	entry.IsOpened = src.IsOpened
}

func (this *FKaiju) setJobAwakAttrGroup(src *co.FJobAwakAttrGroup) {
	group := wjob.GetAwakAttrGroup(this.store.JobAwak, src.No)
	group.Lv = int(src.Lv)
}

func (this *FKaiju) applyCpSub(sub *co.FCpSub) {
	if sub.Preset == -1 {
		return
	}

	myHero := this.store.User
	entry := &myHero.CombatPreset.Entries[sub.Preset]
	entry.SubPresets[sub.SubType] = sub.SubPreset
}

func toStoreFoundMonsters(proto []co.FFoundMon) map[cms.FMonNo]*genv.FFoundMon {
	founds := make(map[cms.FMonNo]*genv.FFoundMon)
	for _, elem := range proto {
		founds[elem.No] = toStoreFoundMon(&elem)
	}

	return founds
}

func toStoreFoundMon(pmon *co.FFoundMon) *genv.FFoundMon {
	return &genv.FFoundMon{
		Row:          cms.Mon[pmon.No],
		Way:          pmon.Way,
		FindTime:     time.Unix(int64(pmon.FindUs), 0),
		FirstWinTime: time.Unix(int64(pmon.FirstWinUs), 0),
		LastWinTime:  time.Unix(int64(pmon.LastWinUs), 0),
		KillCount:    int(pmon.KillCount),
	}
}

func toStoreWass(proto []co.FWas) []*genv.FWas {
	wass := container.TransformSlice(proto, toStoreWas)

	return wass
}

func toStoreWas(v1 co.FWas) *genv.FWas {
	was := &genv.FWas{
		Row: cms.SummonWasPack[v1.No],
	}

	copy(was.Buttons[:], v1.Buttons)

	return was
}

func toStoreSummonGlobals(proto []co.FSummonGlobal) []*genv.FSummonGlobalBoard {
	globals := container.TransformSlice(proto, toStoreSummonGlobal)

	return globals
}

func toStoreSummonGlobal(v1 co.FSummonGlobal) *genv.FSummonGlobalBoard {
	return &genv.FSummonGlobalBoard{
		Row:        cms.SummonGlobalPack[v1.PackNo],
		Slots:      v1.Slots,
		SelectedNo: v1.SelectedNo,
	}
}

func fromProtoSummonGlobal(summonGlobal *co.FSummonGlobal, board *genv.FSummonGlobalBoard) {
	board.Row = cms.SummonGlobalPack[summonGlobal.PackNo]
	board.Slots = summonGlobal.Slots
	board.SelectedNo = summonGlobal.SelectedNo
}

func toStoreShopEntries(proto []co.FShop) []*genv.FShopEntry {
	entries := container.TransformSlice(proto, toStoreShopEntry)

	return entries
}

func toStoreShopDominoDeals(proto []co.FDominoDeal) map[cms.FDominoDealPackNo]*genv.FShopDominoDeal {
	deals := make(map[cms.FDominoDealPackNo]*genv.FShopDominoDeal)
	for _, v1 := range proto {
		deal := &genv.FShopDominoDeal{
			PackRow:    cms.DominoDealPack[v1.PackNo],
			OpenedTime: time.Unix(int64(v1.OpenedUs), 0),
		}
		deals[v1.PackNo] = deal
	}
	return deals
}

func toStoreShopEntry(v1 co.FShop) *genv.FShopEntry {
	entry := &genv.FShopEntry{
		Row:          cms.Shop[v1.No],
		ResetCounter: int(v1.ResetCounter),
		BuyCount:     int(v1.BuyCount),
	}

	return entry
}

func toStoreDailyCheckIn(v1 *co.FDailyCheckIn) *genv.FDailyCheckIn {
	return &genv.FDailyCheckIn{
		Row:          cms.DailyRewardPack[v1.No],
		ResetCounter: int(v1.ResetCounter),
		CheckInStep:  int(v1.CheckInStep),
		RewardedStep: int(v1.RewardedStep),
	}
}

func toStoreAdTicket(src *co.FContentTicket, dst *genv.FAdTicket) {
	dst.Amount = int(src.Amount)
	dst.ConsumedTime = time.Unix(int64(src.ConsumedUs), 0)
	dst.ResetCounter = int(src.ResetCounter)
	dst.ResetTime = time.Unix(int64(src.ResetUs), 0)
	dst.SetMaxAmountBoostByValue(int(src.MaxAmountBoost))
	dst.IsLoaded = true // to check if server sent the ticket
}

func toStoreItemTicket(src *co.FContentTicket) *genv.FItemTicket {
	ret := &genv.FItemTicket{
		FCoreTicket: genv.FCoreTicket{
			Row:          cms.ContentTicket[src.No],
			ConsumedTime: time.Unix(int64(src.ConsumedUs), 0),
			ResetCounter: int(src.ResetCounter),
			ResetTime:    time.Unix(int64(src.ResetUs), 0),
		},
	}
	ret.SetMaxAmountBoostByValue(int(src.MaxAmountBoost))
	ret.SetDurationBoostByValue(int(src.DurationBoost))
	return ret
}

func toStoreEquip(equipSlots []co.FEquipSlot) *genv.FEquip {
	ret := genv.NewEquip()

	for i := range equipSlots {
		ret.EquipSlot[i] = genv.ToEquipSlot(&equipSlots[i])
	}

	return ret
}

func toStoreMasekiAlchemy(ma *co.FMasekiAlchemy) *genv.FMasekiAlchemy {
	ret := genv.NewMasekiAlchemy()
	ret.Grade = int(ma.Grade)
	ret.Lv = int(ma.Lv)
	ret.Step = int(ma.Step)
	ret.CreateFinishTime = time.Unix(int64(ma.CreateFinishUs), 0)
	return ret
}

func toStoreCollection(collection []co.FCollectionEntry) *genv.FCollection {
	ret := genv.NewCollection()

	for _, entry := range collection {
		ret.Entries[entry.No] = entry
	}

	return ret
}

func toStoreCombatPreset(combatPresets []co.FCombatPreset) *genv.FCombatPreset {
	ret := genv.NewCombatPreset()

	for i := range combatPresets {
		src := &combatPresets[i]
		dst := &ret.Entries[i]
		dst.Name = src.Name
		copy(dst.SubPresets, src.SubPresets)
	}

	return ret
}

func toStoreAccReward(src *co.FAccReward) genv.FAccReward {
	var row *cms.FAccRewardPackRow
	if !src.PackNo.IsInvalid() {
		row = cms.AccRewardPack[src.PackNo]
	}

	dst := genv.FAccReward{
		Row:          row,
		Point:        int(src.Point),
		RewardedStep: int(src.RewardedStep),
	}
	copy(dst.RepeatCount[:], src.RepeatCount)

	return dst
}

func toStoreSummon(src []co.FSummonEvent) *genv.FSummonEvent {
	boards := make([]*genv.FSummonEventBoard, len(src))
	for i := range src {
		boards[i] = &genv.FSummonEventBoard{}
		fromProtoSummonEvent(&src[i], boards[i])
	}

	return &genv.FSummonEvent{
		Boards: boards,
	}
}

func toStoreDungeon(evtTemplPackNo cms.FEventTemplatePackNo, src []co.FDgEvent) genv.FDgEventExs {
	ret := make(genv.FDgEventExs)

	for _, evt := range src {
		cand := genv.NewDgEventEx(cms.EventTemplatePack[evtTemplPackNo], cms.DgEventCategory[evt.EvtCatNo])
		cand.CurCombatStep = evt.HighestStep
		cand.Score = evt.Score

		ret[evt.EvtCatNo] = cand
	}

	return ret
}

func toStoreEvent(evtTemplPackNo cms.FEventTemplatePackNo, src *co.FEvent) *genv.FEvent {
	return &genv.FEvent{
		Row:     cms.EventTemplatePack[src.PackNo],
		Summon:  toStoreSummon(src.Summons),
		Dungeon: toStoreDungeon(evtTemplPackNo, src.Dungeons),
	}
}

func toStoreFestival(src *co.FFestival) *genv.FFestivalSchedule {
	return &genv.FFestivalSchedule{
		Row:          cms.FestivalSchedule[src.FestivalScheduleNo],
		Score:        int(src.Score),
		RewardedStep: int(src.RewardedStep),
	}
}

func toStoreQuests(src []co.FQuest) []*genv.FQuest {
	ret := make([]*genv.FQuest, 0, len(src))

	for _, q := range src {
		ret = append(ret, &genv.FQuest{
			QuestNo: q.No,
			State:   q.State,
			Count:   int(q.Count),
		})
	}
	return ret
}

func toStoreQuestGroup(src *co.FQuestGroup) *genv.FQuestGroup {
	return &genv.FQuestGroup{
		Row:       cms.QuestPack[src.PackNo],
		Quests:    toStoreQuests(src.Quests),
		AccReward: toStoreAccReward(&src.AccReward),
	}
}

func fromProtoAdv(adv *co.FAdv, myAdv *genv.FAdvCommon) {
	myAdv.Difficulty = int(adv.Difficulty)
	myAdv.HighestStageNo = adv.HighestStageNo
	myAdv.HighestStageTime = i64ToTime(adv.HighestStageUs)
	myAdv.HighestStageDiff = int(adv.HighestDifficulty)
	myAdv.CurrentStageRow = cms.AdvStage[adv.CurrentStageNo]
	myAdv.CurrentStageTime = i64ToTime(adv.CurrentStageUs)
	myAdv.CurrentStageSpawns = adv.SpawnWaves
	myAdv.AreaFlag = int(adv.AreaFlag)
}

func fromProtoSummonEvent(summonEvent *co.FSummonEvent, board *genv.FSummonEventBoard) {
	board.Row = cms.SummonEventPack[summonEvent.PackNo]
	board.AccReward = toStoreAccReward(&summonEvent.AccReward)
	board.Slots = summonEvent.Slots
	board.SelectedNo = summonEvent.SelectedNo
}

func fromProtoTrackDiff(trackDiff *co.FTrackDiff, myTrack *genv.FTrack) {
	fromProtoFestivals(trackDiff.Festival, myTrack)
	fromProtoPassAccum(trackDiff.Pass, myTrack)
	fromProtoQuestGroups(trackDiff.QuestGroup, myTrack)
	fromProtoPlayTracks(trackDiff.PlayTrack, myTrack)
}

func fromProtoFestivals(festivals []co.FFestival, myTrack *genv.FTrack) {
	for i := range festivals {
		src := &festivals[i]
		myTrack.FestivalScheduleMap[src.FestivalScheduleNo] = toStoreFestival(src)
	}
}

func fromProtoEvents(events []co.FEvent, myTrack *genv.FTrack) {
	myTrack.EventMap = make(map[cms.FEventTemplatePackNo]*genv.FEvent)

	for i := range events {
		src := &events[i]
		myTrack.EventMap[src.PackNo] = toStoreEvent(src.PackNo, src)
	}
}

func fromProtoPasses(passes []co.FPass, myTrack *genv.FTrack) {
	for i := range passes {
		src := &passes[i]
		myTrack.PassMap[src.PackNo] = &genv.FPass{
			Row:            cms.PassPack[src.PackNo],
			LastRewardedLv: int(src.LastRewardedLv),
			RewardedGroups: src.RewardedGroups,
			Accum: genv.FPassAccum{
				Row:       cms.PassPack[src.Accum.PackNo],
				PassLv:    int(src.Accum.PassLv),
				AccReward: toStoreAccReward(&src.Accum.AccReward),
				Quests:    toStoreQuests(src.Accum.Quests),
			},
		}
	}
}

func fromProtoPassAccum(passes []co.FPassAccum, trackStore *genv.FTrack) {
	for i := range passes {
		src := &passes[i]

		myTrack, ok := trackStore.PassMap[src.PackNo]
		if ok {
			myTrack.Accum.PassLv = int(src.PassLv)
			myTrack.Accum.AccReward = toStoreAccReward(&src.AccReward)
			myTrack.Accum.Quests = toStoreQuests(src.Quests)
		} else {
			myTrack = &genv.FPass{
				Row: cms.PassPack[src.PackNo],
				Accum: genv.FPassAccum{
					Row:       cms.PassPack[src.PackNo],
					PassLv:    int(src.PassLv),
					AccReward: toStoreAccReward(&src.AccReward),
					Quests:    toStoreQuests(src.Quests),
				},
			}
			trackStore.PassMap[src.PackNo] = myTrack
		}
	}
}

func fromProtoQuestGroups(src []co.FQuestGroup, trackStore *genv.FTrack) {
	for i := range src {
		group := &src[i]
		trackStore.QuestGroupMap[group.PackNo] = toStoreQuestGroup(group)
	}
}

func fromProtoPlayTracks(src []co.FPlayTrack, myTrack *genv.FTrack) {
	for _, playTrack := range src {
		myTrack.PlayTracks[playTrack.Key] = playTrack.Value
	}
}

func fromProtoGuideQuest(src co.FGuideQuest, myTrack *genv.FTrack) {
	myTrack.GuideQuest.Row = cms.GuideQuest[src.No]
	myTrack.GuideQuest.Count = int(src.Count)
	myTrack.GuideQuest.Rewarded = src.Rewarded
}

func fromProtoDayMissions(src []co.FDayMission, myTrack *genv.FTrack) {
	for _, mission := range src {
		myTrack.DayMissionMap[mission.PackNo] = &genv.FDayMission{
			Row:           cms.DayMissionPack[mission.PackNo],
			Day:           int(mission.Day),
			ClearRewarded: mission.ClearRewarded,
		}
	}
}

func fromProtoHuntWantedQuests(src []co.FHuntWantedQuest, myTrack *genv.FTrack) {
	myTrack.HuntWantedQuests = &genv.FHuntWantedQuests{
		Quests: make(map[cms.FHuntWantedNo]*genv.FHuntWantedQuest),
	}
	for _, quest := range src {
		myTrack.HuntWantedQuests.Quests[quest.No] = &genv.FHuntWantedQuest{
			Row:   cms.HuntWanted[quest.No],
			State: quest.State,
			Count: int(quest.Count),
		}
	}
}

func toUnlockedJobQuestPacks(src []co.FJobQuestPackDetail) []*genv.FJobQuestPack {
	questPacks := make([]*genv.FJobQuestPack, len(src))
	for i, detail := range src {
		elem := &genv.FJobQuestPack{
			Index: i,
			Row:   cms.JobQuestPack[detail.Pack.No],
		}
		elem.Quests = container.TransformSlice(detail.Quests, func(v1 co.FJobQuest) *genv.FJobQuest {
			return &genv.FJobQuest{
				State: v1.State,
				Count: v1.Count,
			}
		})
		questPacks[i] = elem
	}
	return questPacks
}

func loadMateRegFromProto(packet *l2c.FMateStatus) *genv.FMateReg {
	myMate := genv.NewMateReg()
	myMate.LvRow, _ = cms.GetMateLv(int(packet.Lv))
	myMate.DuelLv = int(packet.DuelLv)
	myMate.Adv = &genv.FMateAdv{}

	for i := range packet.Presets {
		src := &packet.Presets[i]
		dst := &myMate.Presets[i]
		dst.FMatePreset = *src
	}

	return myMate
}

func loadMasekiPresetsFromProto(packet *l2c.FHeroStatus) *genv.FMasekiPresets {
	myPresets := genv.NewMasekiPresets()

	for i := range packet.MasekiPresets {
		src := &packet.MasekiPresets[i]
		dst := &myPresets.Presets[i]
		dst.FMasekiPreset = *src
	}

	return myPresets
}

func loadLumiFromProto(packet *l2c.FHeroStatus) *genv.FLumi {
	myLumi := genv.NewLumi()

	myLumi.FLumiLv = packet.LumiLv
	copy(myLumi.Presets[:], packet.LumiPresets)

	return myLumi
}

func i64ToTime(val cms.FI64Id) time.Time {
	return time.Unix(int64(val), 0)
}

func refreshMailbox(store *genv.FStore, mails []co.FMail, moreMailsAvailable bool) {
	ret := genv.NewMailbox()

	for _, val := range mails {
		attachedItems := container.TransformSlice(val.AttachedItems,
			func(item co.FStackDropItem) *gconf.FItem {
				return &gconf.FItem{
					Row:    cms.Item[item.No],
					Amount: int(item.Amount),
				}
			})
		wmail.AddToMailbox(ret, &genv.FMailEx{
			FMail:         val,
			AttachedItems: attachedItems,
		})
	}
	ret.MoreMailsAvailable = moreMailsAvailable

	if store.Mailbox == nil {
		store.Mailbox = ret
		return
	}

	store.Mailbox.Mails = ret.Mails
	store.Mailbox.SentTimes = ret.SentTimes
	store.Mailbox.MoreMailsAvailable = ret.MoreMailsAvailable
}

func getOrCreateAntIfnotExists(myDungeon *genv.FDungeon, antPackNo cms.FDgAntPackNo) *genv.FDgAntEx {
	ant := myDungeon.Ants[antPackNo]
	if ant != nil {
		return ant
	}

	ant = genv.NewAnt(antPackNo)
	myDungeon.Ants[antPackNo] = ant

	return ant
}

func getOrCreateMainIfnotExists(myDungeon *genv.FDungeon, mainCatNo cms.FDgMainCategoryNo) *genv.FDgMainEx {
	dgMain, ok := myDungeon.Mains[mainCatNo]
	if ok {
		return dgMain
	}
	dgMain = genv.NewDgMainEx(cms.DgMainCategory[mainCatNo])
	myDungeon.Mains[mainCatNo] = dgMain

	return dgMain
}

func getOrCreateEventIfnotExists(myTrack *genv.FTrack, evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo) *genv.FDgEventEx {
	if _, ok := myTrack.EventMap[evtTemplPackNo]; !ok {
		event := genv.NewDefaultEvent(cms.EventTemplatePack[evtTemplPackNo])
		myTrack.EventMap[evtTemplPackNo] = event
	}
	evt := myTrack.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt != nil {
		return evt
	}
	evt = genv.NewDgEventEx(cms.EventTemplatePack[evtTemplPackNo], cms.DgEventCategory[evtCatNo])
	myTrack.SetDgEvent(evt)

	return evt
}
*/
