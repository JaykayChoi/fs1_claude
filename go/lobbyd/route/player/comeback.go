package player

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"
	"slices"
	"time"

	"github.com/gin-gonic/gin"
)

func handleGetServersForComeback(c *gin.Context) {
	packet := &c2l.FGetServersForComeback{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	isEventApplied := CanApplyComebackEvent(s)

	dbServers, err := wdb.GetComebackServers(s.AccountId(), s.Store().Hero.RegServer.ServerId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	protoServers, err := fillToProtoComebackServers(dbServers, isEventApplied)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := &l2c.FGetServersForComeback{
		Config:         gconf.ComebackAccount.Proto,
		IsEventApplied: isEventApplied,
		Servers:        protoServers,
	}

	c.JSON(http.StatusOK, out)
}

func handleConfirmServerForComeback(c *gin.Context) {
	packet := &c2l.FConfirmServerForComeback{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	isEventApplied := CanApplyComebackEvent(s)
	if isEventApplied != packet.IsEventApplied {
		rtutil.JsonSerrWithError(c, serr.CodeContentReset, errors.New("event applied state mismatch"))
		return
	}

	dbServers, err := wdb.GetComebackServers(s.AccountId(), s.Store().Hero.RegServer.ServerId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	index := slices.IndexFunc(dbServers, func(s *wdb.FComebackServer) bool {
		return s.ServerId == packet.ServerId
	})

	if index == -1 {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, errors.New("invalid server id"))
		return
	}

	selectedServer := dbServers[index]
	fillComebackServer(selectedServer, isEventApplied)

	if selectedServer.BanStatus != cms.UserBanStatusNone {
		rtutil.JsonSerrWithError(c, serr.CodeAlreadyRewarded, errors.New("user is banned"))
		return
	}

	if selectedServer.RebateDiamond <= 0 {
		rtutil.JsonSerrWithError(c, serr.CodeNoRewardToGet, errors.New("no rebate available"))
		return
	}

	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    cms.ItemRowDiamond,
		Amount: int(selectedServer.RebateDiamond),
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.ConfirmComebackServer(selectedServer, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	rtutil.Log(c,
		zapper.Int("FromServerId", int(selectedServer.ServerId)),
		zapper.Int("FromUserId", int(selectedServer.UserId)),
		zapper.String("FromNickname", selectedServer.Nickname),
		zapper.Int("PaidCash", int(selectedServer.PaidCash)),
		zapper.Int("RebateDiamond", int(selectedServer.RebateDiamond)),
		zapper.Bool("IsEventApplied", isEventApplied),
	)

	out := &l2c.FConfirmServerForComeback{
		IsEventApplied: isEventApplied,
		ComebackServer: selectedServer.FComebackServer,
		ItemStatus:     witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func fillToProtoComebackServers(
	servers []*wdb.FComebackServer,
	isEventApplied bool,
) ([]co.FComebackServer, error) {

	protoServers := make([]co.FComebackServer, 0, len(servers))

	for _, server := range servers {
		fillComebackServer(server, isEventApplied)
		protoServers = append(protoServers, server.FComebackServer)
	}

	return protoServers, nil
}

func fillComebackServer(server *wdb.FComebackServer, isEventApplied bool) {
	trackKey := fmt.Sprintf("%d:0:0", cms.TrackingTypeSpendCash)
	server.PaidCash = server.PlayTracks[trackKey]
	server.RebateDiamond = calcRebateDiamond(server.PaidCash, isEventApplied)
}

func calcRebateDiamond(paidCash int32, isEventApplied bool) int32 {
	if paidCash == 0 {
		return 0
	}

	totalDiamond := paidCash / cms.DiamondToCashRatio
	var rate float64
	if isEventApplied {
		rate = gconf.ComebackAccount.EventRebateDiamondRate
	} else {
		rate = gconf.ComebackAccount.NormalRebateDiamondRate
	}
	rebate := math.Round(float64(totalDiamond) * rate)
	return int32(rebate)
}

func CanApplyComebackEvent(s *session.FSession) bool {
	cfg := gconf.ComebackAccount
	if !cfg.IsEventEnabled {
		return false
	}

	now := time.Now()
	if now.Before(cfg.EventStartTime) || now.After(cfg.EventEndTime) {
		return false
	}

	myComeback := s.Comeback()
	if myComeback.ComebackTime.IsZero() {
		return false
	}

	inactiveDays := timeop.DateDiffAsDays(myComeback.LoginBeforeComebackTime, myComeback.ComebackTime)

	return inactiveDays >= cfg.InactiveDays
}
*/
