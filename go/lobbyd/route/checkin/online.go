package checkin

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

type fGetOnlineRewardYard struct {
	s        *session.FSession
	hero     *genv.FUser
	online   *genv.FOnlineCheckIn
	accCount int
	itemDiff *genv.FItemDiff
}

type fGetOnlineAdRewardYard struct {
	s         *session.FSession
	hero      *genv.FUser
	online    *genv.FOnlineCheckIn
	adTicket  *genv.FAdTicket
	dbConsume *wdb.FConsumeAdTicket
	itemDiff  *genv.FItemDiff
}

type fGetOfflineAdRewardYard struct {
	s         *session.FSession
	hero      *genv.FUser
	offline   *cms.FTimeRewardPackRow
	adTicket  *genv.FAdTicket
	dbConsume *wdb.FConsumeAdTicket
	itemDiff  *genv.FItemDiff
}

type fValidateAdTicketYard struct {
	s             *session.FSession
	rewardPackRow *cms.FTimeRewardPackRow

	// output
	adTicket  *genv.FAdTicket
	dbConsume *wdb.FConsumeAdTicket
	ticketNo  cms.FContentTicketNo
}

func handleGetOnlineReward(c *gin.Context) {
	packet := &c2l.FCheckInGetOnlineReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetOnlineRewardPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("RewardCount", yard.accCount))

	for _, v := range yard.online.AccItems {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    v.Row,
			Amount: v.Amount,
		}, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetTimeReward, 1, int(packet.No), 0, trackDiff)

	if err := wdb.RewardOnlineCheckIn(&wdb.FRewardOnlineCheckIn{
		UserId:    yard.s.UserId(),
		Online:    yard.online,
		ItemDiff:  yard.itemDiff,
		TrackDiff: trackDiff,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	yard.online.AccCount = 0
	yard.online.AccItems = make(map[cms.FItemNo]*gconf.FItem)
	yard.online.RewardCount = 0
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	out := &l2c.FCheckInGetOnlineReward{
		No:          packet.No,
		ItemDiff:    witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		DurationSec: protoDurationOfTimeRewardSec(yard.accCount),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleGetOnlineAdReward(c *gin.Context) {
	packet := &c2l.FCheckInGetOnlineAdReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetOnlineAdRewardPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("AdTicketNo", int(packet.AdTicketNo)))

	itemMap := make(map[cms.FItemNo]*gconf.FItem)
	amountRatio := yard.hero.ContentStat[cms.ContentStatTypeOnlineAmountIncr]
	for i := 0; i < gconf.AdBonusCount; i++ {
		rollTimeRewardPack(yard.s.Rng(), yard.hero, yard.online.Row.CounterpartPackNoRow,
			amountRatio, itemMap)
	}
	for _, v := range itemMap {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    v.Row,
			Amount: v.Amount,
		}, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetTimeReward, 1, int(packet.No), 0, trackDiff)

	if err := wdb.RewardOnOfflineAd(&wdb.FRewardOnOfflineAd{
		UserId:   yard.s.UserId(),
		ItemDiff: yard.itemDiff,
		Consume:  yard.dbConsume,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wticket.ApplyConsumeAd(yard.adTicket, yard.dbConsume)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	out := &l2c.FCheckInGetOnlineAdReward{
		No:        packet.No,
		AdTicket:  genv.ToProtoContentTicket(yard.adTicket),
		ItemDiff:  witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleGetOfflineAdReward(c *gin.Context) {
	packet := &c2l.FCheckInGetOfflineAdReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetOfflineAdRewardPacket(c, packet)
	if yard == nil {
		return
	}

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("AdTicketNo", int(packet.AdTicketNo)))

	itemMap := make(map[cms.FItemNo]*gconf.FItem)
	amountRatio := yard.hero.ContentStat[cms.ContentStatTypeOfflineAmountIncr]
	for i := 0; i < gconf.AdBonusCount; i++ {
		rollTimeRewardPack(yard.s.Rng(), yard.hero, yard.offline, amountRatio, itemMap)
	}
	for _, v := range itemMap {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    v.Row,
			Amount: v.Amount,
		}, yard.itemDiff)
	}

	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetTimeReward, 1, int(packet.No), 0, trackDiff)

	if err := wdb.RewardOnOfflineAd(&wdb.FRewardOnOfflineAd{
		UserId:    yard.s.UserId(),
		ItemDiff:  yard.itemDiff,
		Consume:   yard.dbConsume,
		TrackDiff: trackDiff,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wticket.ApplyConsumeAd(yard.adTicket, yard.dbConsume)
	yard.s.Store().CheckIn.HasOfflineReward = false
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	out := &l2c.FCheckInGetOfflineAdReward{
		No:       packet.No,
		AdTicket: genv.ToProtoContentTicket(yard.adTicket),
		ItemDiff: witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateGetOnlineRewardPacket(c *gin.Context,
	packet *c2l.FCheckInGetOnlineReward) *fGetOnlineRewardYard {

	s := session.Default(c)

	myCheckIn := s.Store().CheckIn
	if myCheckIn == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, rtutil.GErrNoCheckIn)
		return nil
	}

	if s.Store().User == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, rtutil.GErrNoUser)
		return nil
	}

	online, ok := myCheckIn.MapByOnline[packet.No]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoOnlineCheckIn)
		return nil
	}

	if online.AccCount == 0 || len(online.AccItems) == 0 {
		rtutil.JsonSerr(c, serr.CodeCheckInNoOnlineReward)
		return nil
	}

	return &fGetOnlineRewardYard{
		s:        s,
		hero:     s.Store().User,
		online:   online,
		accCount: online.AccCount,
		itemDiff: genv.NewItemDiff(),
	}
}

func validateGetOnlineAdRewardPacket(c *gin.Context,
	packet *c2l.FCheckInGetOnlineAdReward) *fGetOnlineAdRewardYard {

	s := session.Default(c)

	myCheckIn := s.Store().CheckIn
	if myCheckIn == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, rtutil.GErrNoCheckIn)
		return nil
	}

	if s.Store().User == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, rtutil.GErrNoUser)
		return nil
	}

	online, ok := myCheckIn.MapByOnline[packet.No]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoOnlineCheckIn)
		return nil
	}

	vYard := &fValidateAdTicketYard{
		s:             s,
		rewardPackRow: online.Row,
		ticketNo:      packet.AdTicketNo,
	}
	if code, err := validateAdTicket(vYard); code != serr.CodeNoError {
		rtutil.JsonSerrOpt(c, code, err)
		return nil
	}

	return &fGetOnlineAdRewardYard{
		s:         s,
		hero:      s.Store().User,
		online:    online,
		adTicket:  vYard.adTicket,
		dbConsume: vYard.dbConsume,
		itemDiff:  genv.NewItemDiff(),
	}
}

func validateGetOfflineAdRewardPacket(c *gin.Context,
	packet *c2l.FCheckInGetOfflineAdReward) *fGetOfflineAdRewardYard {

	s := session.Default(c)

	myCheckIn := s.Store().CheckIn
	if myCheckIn == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoCheckIn)
		return nil
	}

	if s.Store().User == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoUser)
		return nil
	}

	if !myCheckIn.HasOfflineReward {
		rtutil.JsonSerr(c, serr.CodeCheckInNoOfflineReward)
		return nil
	}

	offline := cms.GetOfflineRewardPackRow(packet.No)
	if offline == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoOfflinePack)
		return nil
	}

	vYard := &fValidateAdTicketYard{
		s:             s,
		rewardPackRow: offline,
		ticketNo:      packet.AdTicketNo,
	}
	if code, err := validateAdTicket(vYard); code != serr.CodeNoError {
		rtutil.JsonSerrOpt(c, code, err)
		return nil
	}

	return &fGetOfflineAdRewardYard{
		s:         s,
		hero:      s.Store().User,
		offline:   offline,
		adTicket:  vYard.adTicket,
		dbConsume: vYard.dbConsume,
		itemDiff:  genv.NewItemDiff(),
	}
}

func validateAdTicket(yard *fValidateAdTicketYard) (serr.ECodeType, error) {
	if yard.rewardPackRow.ContentTicketNo != yard.ticketNo {
		return serr.CodeInvalidParam, gErrTicketMismatch
	}

	adTicket := genv.GetAdTicket(yard.s.Store().CheckIn, yard.ticketNo)

	//TODO: verify if Ad is watched

	dbConsume, code := wticket.PrepareConsumeAd(adTicket, yard.s, &yard.s.Store().User.ContentStat)

	if code != serr.CodeNoError {
		return code, nil
	}

	yard.adTicket = adTicket
	yard.dbConsume = dbConsume

	return serr.CodeNoError, nil
}

func checkAndResetOnlineCheckIn(yard *fOnlineStatusYard) error {
	if err := resetExistingOnlineCheckIn(yard); err != nil {
		return err
	}

	return createOnlineCheckIn(yard)
}

// handles existing online check-ins
func resetExistingOnlineCheckIn(yard *fOnlineStatusYard) error {
	if len(yard.checkIn.MapByOnline) == 0 {
		yard.newCheckInTime = yard.s.GetLoginTime()
		return nil
	}

	if yard.s.GetLoginTime() != yard.checkIn.LoginTime {
		return resetExistingOnlineCheckInWhenLogin(yard)
	}

	return resetExistingOnlineCheckInWhileOnline(yard)
}

func createOnlineCheckIn(yard *fOnlineStatusYard) error {
	for _, row := range cms.OnlineRewardPackRows {
		online := yard.checkIn.MapByOnline[row.No]
		if online == nil {
			maxDurationBonus := int(yard.hero.ContentStat[cms.ContentStatTypeOnlineMaxTime])
			online = &genv.FOnlineCheckIn{
				Row:            row,
				CheckInTime:    yard.newCheckInTime,
				RewardRng:      random.NewUnlocked(),
				AccItems:       make(map[cms.FItemNo]*gconf.FItem),
				MaxDurationSec: int(row.MaxDuration) + maxDurationBonus,
			}
			err := wdb.InsertOnlineCheckIn(yard.s.UserId(), online)
			if err != nil {
				return err
			}
			yard.checkIn.MapByOnline[row.No] = online
			continue
		}
	}
	return nil
}

func resetExistingOnlineCheckInWhenLogin(yard *fOnlineStatusYard) error {
	// when login, last check-in time is logout time
	// new check-in time is the end of offline reward time to ensure there is no loss of reward
	// online count is 0 here

	calcOnlineCheckInTimeWhenLogin(yard)

	// no offline period to reward
	// check-in time is the same as previous check-in time
	if yard.offlineCount == 0 {
		yard.checkIn.LoginTime = yard.s.GetLoginTime()
		yard.checkIn.HasOfflineReward = false
		for _, online := range yard.checkIn.MapByOnline {
			rollOnlineCheckInReward(online, yard.hero)
		}
		return nil
	}

	rewardOffline(yard)

	for _, offlinePack := range yard.offlinePacks {
		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeGetTimeReward, 1, int(offlinePack.packNo), 0, yard.TrackDiff)
	}

	// Honor the validation result instead of discarding it: a failing
	// offline-reward diff (overflow / storage-capacity / insufficient) must abort
	// before the DB reset + inventory apply below, consistent with this
	// function's error flow. serr.FError satisfies error; the != nil guard
	// avoids returning a typed-nil. NOTE: this whole file is currently dead code
	// (block-commented); corrected here so the restored call site is right.
	if serr := witem.ValidateOptionalDiff(yard.c, yard.s, yard.offlineItemDiff); serr != nil {
		return serr
	}

	dbReset := newDbResetOnlineCheckIn(yard)
	err := wdb.ResetOnlineCheckInWithOfflineReward(dbReset, yard.offlineItemDiff, yard.TrackDiff)
	if err != nil {
		return err
	}

	// all done, apply the changes
	witem.ApplyToInventory(yard.s, yard.offlineItemDiff)
	yard.checkIn.LoginTime = yard.s.GetLoginTime()
	yard.checkIn.HasOfflineReward = true
	for _, online := range yard.checkIn.MapByOnline {
		online.CheckInTime = yard.newCheckInTime
		rollOnlineCheckInReward(online, yard.hero)
	}
	wtrack.ApplyTrackDiff(yard.s, yard.TrackDiff)

	return nil
}

func resetExistingOnlineCheckInWhileOnline(yard *fOnlineStatusYard) error {
	calcOnlineCheckInTimeWhileOnline(yard)

	err := wdb.ResetOnlineCheckIns(newDbResetOnlineCheckIn(yard))
	if err != nil {
		return err
	}

	for _, online := range yard.checkIn.MapByOnline {
		online.CheckInTime = yard.newCheckInTime
		online.RewardCount += yard.onlineCount
		rollOnlineCheckInReward(online, yard.hero)
	}

	return nil
}

func calcOnlineCheckInTimeWhenLogin(yard *fOnlineStatusYard) {
	for _, row := range yard.checkIn.MapByOnline {
		yard.logoutTime = row.CheckInTime
		break
	}

	if yard.logoutTime.After(yard.s.GetLoginTime()) {
		yard.newCheckInTime = yard.logoutTime
		zapper.Warn("Recent online check-in time is after login time",
			"AccountId", yard.s.NumAccountId(), "UserId", yard.s.NumUserId())
		return
	}

	yard.offlineCount = getCountOfTimeReward(yard.logoutTime, yard.s.GetLoginTime())
	if yard.offlineCount != 0 {
		yard.newCheckInTime = yard.logoutTime.Add(getDurationOfTimeReward(yard.offlineCount))
	} else {
		yard.newCheckInTime = yard.logoutTime
	}
}

func calcOnlineCheckInTimeWhileOnline(yard *fOnlineStatusYard) {
	recentCheckInTime := time.Time{}
	for _, row := range yard.checkIn.MapByOnline {
		recentCheckInTime = row.CheckInTime
		break
	}

	now := time.Now()
	yard.onlineCount = getCountOfTimeReward(recentCheckInTime, now)
	if yard.onlineCount < 0 {
		yard.onlineCount = 0
	}
	if yard.onlineCount == 0 {
		yard.newCheckInTime = recentCheckInTime
		return
	}

	yard.newCheckInTime = recentCheckInTime.Add(getDurationOfTimeReward(yard.onlineCount))
}

func rewardOffline(yard *fOnlineStatusYard) {
	yard.offlinePacks = make([]*fOfflinePack, 0, len(cms.OfflineRewardPackRows))
	yard.offlineItemDiff = genv.NewItemDiff()

	maxDurationBonus := int(yard.hero.ContentStat[cms.ContentStatTypeOfflineMaxTime])
	amountRatio := yard.hero.ContentStat[cms.ContentStatTypeOfflineAmountIncr]

	for _, row := range cms.OfflineRewardPackRows {
		itemsByPack := make(map[cms.FItemNo]*gconf.FItem)
		maxDuration := int(row.MaxDuration) + maxDurationBonus
		rewardCount := num.Min(yard.offlineCount, maxDuration/gconf.TimeRewardIntervalSec)
		mateReg := yard.s.Store().MateReg
		for i := 0; i < rewardCount; i++ {
			rollTimeRewardPack(yard.s.Rng(), yard.hero, row, amountRatio, itemsByPack)
			rollMateAdvTimeReward(yard.s.Rng(), mateReg, itemsByPack)
		}

		for _, v := range itemsByPack {
			witem.IncItemGroupToDiff(yard.s, &genv.FItem{
				Row:    v.Row,
				Amount: v.Amount,
			}, yard.offlineItemDiff)
		}

		yard.offlinePacks = append(yard.offlinePacks, &fOfflinePack{
			packNo:         row.No,
			items:          itemsByPack,
			rewardCount:    rewardCount,
			maxDurationSec: maxDuration,
		})
	}
}

func newDbResetOnlineCheckIn(yard *fOnlineStatusYard) *wdb.FResetOnlineCheckIns {
	return &wdb.FResetOnlineCheckIns{
		UserId:       yard.s.UserId(),
		CheckInTime:  yard.newCheckInTime,
		OnlineCount:  yard.onlineCount,
		AffectedRows: len(yard.checkIn.MapByOnline),
	}
}

func rollOnlineCheckInReward(online *genv.FOnlineCheckIn, hero *genv.FUser) {
	maxDurationBonus := int(hero.ContentStat[cms.ContentStatTypeOnlineMaxTime])
	amountRatio := hero.ContentStat[cms.ContentStatTypeOnlineAmountIncr]
	online.MaxDurationSec = int(online.Row.MaxDuration) + maxDurationBonus

	rewardCount := num.Min(online.RewardCount, online.MaxDurationSec/gconf.TimeRewardIntervalSec)

	for ; online.AccCount < rewardCount; online.AccCount++ {
		rollTimeRewardPack(online.RewardRng, hero, online.Row, amountRatio, online.AccItems)
	}
}

func rollTimeRewardPack(rng *random.FGen, hero *genv.FUser, packRow *cms.FTimeRewardPackRow,
	amountRatio float64, items map[cms.FItemNo]*gconf.FItem) {

	index := num.Clamp(hero.DarkLv, 1, len(packRow.TimeRewardNoRows))
	row := packRow.TimeRewardNoRows[index-1]

	amount := int(row.Amount) + int(float64(row.Amount)*amountRatio)
	witem.AddAmountToConfMap(row.ItemNoRow, amount, items)
	amount2 := int(row.Amount2) + int(float64(row.Amount2)*amountRatio)
	witem.AddAmountToConfMap(row.Item2NoRow, amount2, items)

	if row.RewardItemPackNoRow != nil {
		for i := 0; i < int(row.Amount3); i++ {
			rollItemRewardPack(rng, row.RewardItemPackNoRow, items)
		}
	}
}

func rollMateAdvTimeReward(rng *random.FGen, mateReg *genv.FMateReg,
	items map[cms.FItemNo]*gconf.FItem) {

	if mateReg == nil || mateReg.Adv == nil || mateReg.Adv.HighestStageDiff == 0 {
		return
	}

	row := cms.GetMateAdvTimeRewardRow(mateReg.Adv.HighestStageDiff)

	rollItemRewardPackWithAmountRate(rng, row.RewardItemPackNoRow, row.AmountRate, items)
}

func rollItemRewardPack(rng *random.FGen, packRow *cms.FItemRewardGroupPackRow,
	items map[cms.FItemNo]*gconf.FItem) {

	dice := 0
	if len(packRow.ItemRewardGroupNoRows) != 1 {
		dice = rng.Index10K(packRow.Weights)
	}
	groupRow := packRow.ItemRewardGroupNoRows[dice]

	dice2 := rng.Index10K(groupRow.Weights)
	row := groupRow.ItemRewardNoRows[dice2]

	amount := int(row.AmountMin)
	if row.AmountMin != row.AmountMax {
		amount = rng.RangeInc(int(row.AmountMin), int(row.AmountMax))
	}

	witem.AddAmountToConfMap(row.ItemNoRow, amount, items)
}

func rollItemRewardPackWithAmountRate(rng *random.FGen, packRow *cms.FItemRewardGroupPackRow,
	amountRate float32, items map[cms.FItemNo]*gconf.FItem) {

	dice := 0
	if len(packRow.ItemRewardGroupNoRows) != 1 {
		dice = rng.Index10K(packRow.Weights)
	}
	groupRow := packRow.ItemRewardGroupNoRows[dice]

	dice2 := rng.Index10K(groupRow.Weights)
	row := groupRow.ItemRewardNoRows[dice2]

	amount := int(row.AmountMin)
	if row.AmountMin != row.AmountMax {
		amount = rng.RangeInc(int(row.AmountMin), int(row.AmountMax))
	}

	amount = amount + int(float32(amount)*(amountRate-1.0))

	witem.AddAmountToConfMap(row.ItemNoRow, amount, items)
}

func getCountOfTimeReward(prev, next time.Time) int {
	return int(next.Sub(prev) / gconf.TimeRewardInterval)
}

func getDurationOfTimeReward(count int) time.Duration {
	return time.Duration(count) * gconf.TimeRewardInterval
}

func protoDurationOfTimeRewardSec(count int) int32 {
	return int32(count * gconf.TimeRewardIntervalSec)
}
*/
