package checkin

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/num"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/friend"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

type fOfflinePack struct {
	packNo         cms.FTimeRewardPackNo
	items          map[cms.FItemNo]*gconf.FItem
	rewardCount    int
	maxDurationSec int
}

type fOnlineStatusYard struct {
	// input
	c         *gin.Context
	s         *session.FSession
	checkIn   *genv.FCheckIn
	hero      *genv.FUser
	TrackDiff *genv.FTrackDiff

	// output
	logoutTime      time.Time
	offlineCount    int
	offlinePacks    []*fOfflinePack
	offlineItemDiff *genv.FItemDiff
	newCheckInTime  time.Time
	onlineCount     int
}

var gErrNoDailyCheckIn = errors.New("no daily check-in")
var gErrNoOnlineCheckIn = errors.New("no online check-in")
var gErrNoOfflinePack = errors.New("no offline pack")
var gErrTicketMismatch = errors.New("ticket mismatch")
var gErrNoRoulette = errors.New("no roulette")

func Route(secure *gin.RouterGroup) {
	secure.POST("/checkin/status", handleStatus)
	secure.POST("/checkin/getDailyReward", handleGetDailyReward)
	secure.POST("/checkin/getOnlineReward", handleGetOnlineReward)
	secure.POST("/checkin/getOnlineAdReward", handleGetOnlineAdReward)
	secure.POST("/checkin/getOfflineAdReward", handleGetOfflineAdReward)
	secure.POST("/checkin/spinRoulette", handleSpinRoulette)
}

func handleStatus(c *gin.Context) {
	packet := &c2l.FCheckInStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	myHero := s.Store().User
	if myHero == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoUser)
		return
	}

	if s.Store().Inven == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoInven)
		return
	}

	if s.Store().CheckIn == nil {
		myCheckIn, err := getOrCreateCheckIn(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().CheckIn = myCheckIn
	}

	myCheckIn := s.Store().CheckIn
	shouldRefreshMail := false

	if hasRewardMail, err := refreshRanking(s); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	} else if hasRewardMail {
		shouldRefreshMail = true
	}

	if hasGmMail, err := wmail.RefreshGmMails(s); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	} else if hasGmMail {
		shouldRefreshMail = true
	}

	if err := checkAndResetAdTickets(s.UserId(), myCheckIn, myHero); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	itYard := &fItemTicketStatusYard{
		c:       c,
		s:       s,
		checkIn: myCheckIn,
		inven:   s.Store().Inven,
		hero:    s.Store().User,
	}

	if err := checkAndResetItemTickets(itYard); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := checkAndResetDailyCheckIn(s.UserId(), myCheckIn); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	osYard := &fOnlineStatusYard{
		c:         c,
		s:         s,
		checkIn:   myCheckIn,
		hero:      s.Store().User,
		TrackDiff: genv.NewTrackDiff(s, cms.QuestDomainGlobal),
	}

	if err := checkAndResetOnlineCheckIn(osYard); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	nextCheckInTime := osYard.newCheckInTime.Add(gconf.TimeRewardInterval)
	nextCheckInSec := num.Max(1, int32(time.Until(nextCheckInTime).Seconds())+1)

	protoRoulettes := make([]co.FRoulette, 0, len(cms.RoulettePacksToSave))
	for _, packRow := range cms.RoulettePacksToSave {
		roulette := getRouletteToSave(packRow, myCheckIn)
		if roulette != nil {
			protoRoulettes = append(protoRoulettes, co.FRoulette{
				PackNo:   packRow.No,
				TryCount: int32(roulette.TryCount),
			})
		}
	}

	myCheckIn.Friends = friend.GetInvitorFriends(s.AccountId())

	out := &l2c.FCheckInStatus{
		DailyCheckIns:     mapToProtoDailyCheckIns(myCheckIn.MapByDaily),
		NextCheckInSec:    nextCheckInSec,
		Online:            makeProtoOnline(osYard),
		AdTickets:         genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets:       genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
		ItemTicketStatus:  witem.DiffToProtoStatus(itYard.s, itYard.itemDiff, itYard.inven),
		RefreshMail:       shouldRefreshMail,
		TrackDiff:         genv.ToProtoTrackDiff(osYard.TrackDiff),
		ToggleContents:    gconf.ToProtoToggleContents(),
		Roulettes:         protoRoulettes,
		MateAdvAttackMult: gconf.Var().MateAdvAttackMult,
		Friends:           myCheckIn.Friends,
	}

	makeProtoOffline(osYard, &out.Offline)

	c.JSON(http.StatusOK, out)
}

func getOrCreateCheckIn(s *session.FSession) (*genv.FCheckIn, error) {
	return wdb.GetCheckIn(s.UserId())
}

func makeProtoOffline(yard *fOnlineStatusYard, out *co.FOfflineReward) {
	if yard.offlineItemDiff == nil || yard.offlineItemDiff.OkCount == 0 {
		// just send max duration
		maxDurationBonus := int32(yard.hero.ContentStat[cms.ContentStatTypeOfflineMaxTime])
		out.Packs = make([]co.FTimeReward, len(cms.OfflineRewardPackRows))
		for i := range out.Packs {
			out.Packs[i].PackNo = cms.OfflineRewardPackRows[i].No
			out.Packs[i].MaxDurationSec = cms.OfflineRewardPackRows[i].MaxDuration + maxDurationBonus
		}
		return
	}

	out.ItemDiff = witem.ItemDiffToProtoItems(yard.s, yard.offlineItemDiff)
	out.Packs = make([]co.FTimeReward, len(yard.offlinePacks))
	for i, pack := range yard.offlinePacks {
		makeProtoOfflineTimeReward(pack, &out.Packs[i])
	}
}

func makeProtoOfflineTimeReward(pack *fOfflinePack, reward *co.FTimeReward) {
	reward.PackNo = pack.packNo
	reward.DisplayItems = mapToProtoStackDropItems(pack.items)
	reward.DurationSec = int32(getDurationOfTimeReward(pack.rewardCount).Seconds())
	reward.MaxDurationSec = int32(pack.maxDurationSec)
}

func makeProtoOnline(yard *fOnlineStatusYard) []co.FTimeReward {
	if len(yard.checkIn.MapByOnline) == 0 {
		return nil
	}

	rewards := make([]co.FTimeReward, len(yard.checkIn.MapByOnline))

	i := 0
	for _, online := range yard.checkIn.MapByOnline {
		makeProtoOnlineTimeReward(online, &rewards[i])
		i++
	}

	return rewards
}

func makeProtoOnlineTimeReward(online *genv.FOnlineCheckIn, reward *co.FTimeReward) {
	reward.PackNo = online.Row.No

	if online.RewardCount == 0 {
		return
	}

	reward.DurationSec = int32(getDurationOfTimeReward(online.AccCount).Seconds())
	reward.DisplayItems = mapToProtoStackDropItems(online.AccItems)
	reward.MaxDurationSec = int32(online.MaxDurationSec)
}

func mapToProtoStackDropItems(m map[cms.FItemNo]*gconf.FItem) []co.FStackDropItem {
	items := make([]co.FStackDropItem, len(m))
	i := 0
	for _, v := range m {
		items[i].No = v.Row.No
		items[i].Amount = cms.FI64Id(v.Amount)
		i++
	}
	return items
}

func mapToProtoDailyCheckIns(m map[cms.FDailyRewardPackNo]*genv.FDailyCheckIn) []co.FDailyCheckIn {
	return container.MapToSliceFunc(m, toProtoDailyCheckIn)
}

func toProtoDailyCheckIn(v1 *genv.FDailyCheckIn) co.FDailyCheckIn {
	return co.FDailyCheckIn{
		No:           v1.Row.No,
		ResetCounter: int32(v1.ResetCounter),
		CheckInStep:  int32(v1.CheckInStep),
		RewardedStep: int32(v1.RewardedStep),
	}
}
*/
