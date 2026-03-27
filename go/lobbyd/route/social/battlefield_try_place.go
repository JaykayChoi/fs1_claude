package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/battlefield"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type FRawBattlefieldTryPlaceResponse struct {
	ItemTicket         co.FContentTicket
	ItemDiff           []co.FItem
	MySpots            []co.FBattlefieldSpot
	Spots              []co.FBattlefieldSpot
	Zones              []co.FBattlefieldZone
	IsRvR              bool
	AttackerMagicHp    float64
	AttackerPhysicalHp float64
	DefenderMagicHp    float64
	DefenderPhysicalHp float64
	Basic              *co.FLookupBasic
	Preset             json.RawMessage
	Talent             json.RawMessage
	Mastery            json.RawMessage
	Equip              json.RawMessage
	Skill              json.RawMessage
	Job                json.RawMessage
	Mate               json.RawMessage
	Dg                 json.RawMessage
	Maseki             json.RawMessage
}

func handleBattlefieldTryPlace(c *gin.Context) {
	packet := &c2l.FSocialBattlefieldTryPlace{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildBulk) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	// 재화 확인
	checkInStore := s.Store().CheckIn
	ticket, ok := checkInStore.MapByItemTicket[cms.ContentTicketNoBattlefield]
	if !ok || ticket == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	itemDiff := genv.NewItemDiff()
	dbTicketConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, itemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 보유하고 있는 mate 인지 확인
	invenStore := s.Store().Inven
	myMate := invenStore.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return
	}

	// 배치 시도
	cId := s.Store().Hero.RegServer.ClusterId
	serverId := s.Store().Hero.RegServer.ServerId
	guildName := ""
	guild := guild.GetGuildByUser(s.UserId())
	if guild != nil {
		guildName = guild.Name
	}
	chatProfileImageNo := s.Store().UserProfile.ChatProfileImageRow.No
	combatPower := (s.Store().Hero.GirlCombatPower + s.Store().Hero.LordCombatPower) / 2
	if err := battlefield.TryPlace(cId, packet.BattlefieldZoneNo, int(packet.SpotIndex),
		s.UserId(), s.Nickname(), serverId, packet.MateNo, guildName, chatProfileImageNo,
		combatPower, packet.DefenderUserId); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 재화 차감
	rc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	if err := wdb.SaveBattlefieldTryPlace(s.UserId(), itemDiff, dbTicketConsume, rc, packet.MateNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 배치 현황 조회
	spots, err := battlefield.GetSpots(cId, packet.BattlefieldZoneNo)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wticket.ApplyConsumeItem(ticket, dbTicketConsume)

	// resp
	out := &FRawBattlefieldTryPlaceResponse{
		ItemTicket: genv.ToProtoContentTicket(ticket),
		ItemDiff:   witem.ItemDiffToProtoItems(s, itemDiff),
		MySpots:    battlefield.GetUserSpots(cId, s.UserId()),
		Spots:      spots,
		Zones:      battlefield.GetZonePlacedCount(cId),
		IsRvR:      false,
	}

	if packet.DefenderUserId != cms.UserIdInvalid {
		lp, err := lookup.GetPlayer(packet.DefenderUserId)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodePlayerNotFound, err)
			return
		}

		out.Basic = &lp.FLookupBasic
		out.Preset = lp.Preset
		out.Talent = lp.Talent
		out.Mastery = lp.Mastery
		out.Equip = lp.Equip
		out.Skill = lp.Skill
		out.Job = lp.Job
		out.Mate = lp.Mate
		out.Dg = lp.Dg
		out.Maseki = lp.Maseki
	}

	world.UpdateHeroStat(s, true)

	c.JSON(http.StatusOK, out)
}
*/
