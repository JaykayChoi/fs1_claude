package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

type FRawLookupPlayer struct {
	UserId        cms.FUserId
	RegServer     co.FRegServer
	IsOnline      bool
	GuildName     string
	GuildEmblemNo cms.FGuildEmblemNo
	Basic         *co.FLookupBasic
	Preset        json.RawMessage
	Talent        json.RawMessage
	Mastery       json.RawMessage
	Equip         json.RawMessage
	Skill         json.RawMessage
	Job           json.RawMessage
	Mate          json.RawMessage
	Dg            json.RawMessage
	Maseki        json.RawMessage
}

type fGetRankingYard struct {
	s          *session.FSession
	entry      *genv.FRankingEntry
	scoreShift int
}

var gErrBeforeRefreshTime = errors.New("requested before refresh time")
var gErrNoLookup = errors.New("no lookup")
var gErrInvalidRankingType = errors.New("invalid ranking type")

func Route(w *websvc.FWebSvc) {
	w.Engine().POST("/social/lookupPlayer", handleLookupPlayer)
	w.Engine().POST("/social/lookupPlayerByNickname", handleLookupPlayerByNickname)
	w.Engine().POST("/social/lookupGuild", handleLookupGuild)
	w.Engine().POST("/social/translateChat", handleTranslateChat)
}

func SecureRoute(secure *gin.RouterGroup) {
	secure.POST("/social/registerRanking", handleRegisterRanking)
	secure.POST("/social/getAdvRanking", handleGetAdvRanking)
	secure.POST("/social/getAntRanking", handleGetAntRanking)
	secure.POST("/social/getDgMainRanking", handleGetDgMainRanking)
	secure.POST("/social/getFestivalRanking", handleGetFestivalRanking)
	secure.POST("/social/getFestivalStageRanking", handleGetFestivalStageRanking)
	secure.POST("/social/getEventRanking", handleGetEventRanking)
	secure.POST("/social/getArenaRanking", handleGetArenaRanking)
	secure.POST("/social/getGuildRaidUserRanking", handleGetGuildRaidUserRanking)

	secure.POST("/social/guild/status", handleGuildStatus)
	secure.POST("/social/guild/getRanking", handleGuildGetRanking)
	secure.POST("/social/guild/getMemberRanking", handleGuildGetMemberRanking)
	secure.POST("/social/guild/create", handleGuildCreate)
	secure.POST("/social/guild/join", handleGuildJoin)
	secure.POST("/social/guild/approve", handleGuildApprove)
	secure.POST("/social/guild/reject", handleGuildReject)
	secure.POST("/social/guild/leave", handleGuildLeave)
	secure.POST("/social/guild/disband", handleGuildDisband)
	secure.POST("/social/guild/donate", handleGuildDonate)
	secure.POST("/social/guild/getContribs", handleGuildGetContribs)
	secure.POST("/social/guild/rename", handleGuildRename)
	secure.POST("/social/guild/changeEmblem", handleGuildChangeEmblem)
	secure.POST("/social/guild/recommend", handleGuildRecommend)
	secure.POST("/social/guild/search", handleGuildSearch)
	secure.POST("/social/guild/changeNotice", handleGuildChangeNotice)
	secure.POST("/social/guild/getNotice", handleGuildGetNotice)
	secure.POST("/social/guild/kick", handleGuildKick)
	secure.POST("/social/guild/changeJoinPolicy", handleGuildChangeJoinPolicy)
	secure.POST("/social/guild/changeMaster", handleGuildChangeMaster)
	secure.POST("/social/guild/changeVice", handleGuildChangeVice)
	secure.POST("/social/guild/bulkNego", handleGuildBulkNego)
	secure.POST("/social/guild/bulkBuy", handleGuildBulkBuy)
	secure.POST("/social/guild/bulkGetCashback", handleGuildBulkGetCashback)

	secure.POST("/social/friend/accept", handleFriendAccept)

	secure.POST("/social/battlefield/status", handleBattlefieldStatus)
	secure.POST("/social/battlefield/zoneStatus", handleBattlefieldZoneStatus)
	secure.POST("/social/battlefield/tryPlace", handleBattlefieldTryPlace)
	secure.POST("/social/battlefield/applyResult", handleBattlefieldApplyResult)
	secure.POST("/social/battlefield/withdrawMate", handleBattlefieldWithdrawMate)
	secure.POST("/social/battlefield/getHistory", handleBattlefieldGetHistory)
}

func handleRegisterRanking(c *gin.Context) {
	packet := &c2l.FSocialRegisterRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myHero := s.Store().Hero
	if myHero.RegServer.ServerId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodeRegisterServerFirst)
		return
	}
	if myHero.IsRegisteredRanking() {
		rtutil.JsonSerr(c, serr.CodeAlreadyRegisteredRanking)
		return
	}
	myAdv := s.Store().Adv
	if myAdv == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if !wunlock.IsRankingUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	if !myHero.IsLookupSavedAll() {
		if err := lookup.SaveAll(s); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	if err := ranking.Register(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	wtrack.RegisterFestivalStageRankingIfNeeded(s)

	out := &l2c.FSocialRegisterRanking{
		RegServer: myHero.RegServer,
	}

	c.JSON(http.StatusOK, out)
}

func handleGetAdvRanking(c *gin.Context) {
	packet := &c2l.FSocialGetAdvRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	advType := packet.AdvType
	rtype, err := getRankingTypeByAdvType(advType)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetRanking(c, rtype)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	myRank, err := ranking.GetAdvRankByType(advType, yard.s.UserId(), &myHero.RegServer)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = newPlayerStageRank(yard.s)
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetAdvRanking{
		AdvType: advType,
		MyRank:  toProtoAdvRank(myRank),
	}

	if advType == cms.AdvTypeMate && gconf.GameRule.MateAdvRankingInCluster {
		myClusterId := myHero.RegServer.ClusterId
		topRanking := ranking.GetClusterRanking(myClusterId, rtype)
		if topRanking.RefreshTime != yard.entry.TopRefreshTime {
			out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
			out.TopRanking = container.TransformSlice(topRanking.Top, clusterToProtoAdvRank)
		} else {
			out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
		}

	} else {
		myServerId := myHero.RegServer.ServerId
		topRanking := ranking.GetStageServerRanking(myServerId, rtype)
		if topRanking.RefreshTime != yard.entry.TopRefreshTime {
			out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
			out.TopRanking = container.TransformSlice(topRanking.Top, toProtoAdvRank)
		} else {
			out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
		}
	}

	c.JSON(http.StatusOK, out)
}

func handleGetAntRanking(c *gin.Context) {
	packet := &c2l.FSocialGetAntRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	packRow := cms.RankingPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	var antPackNo cms.FDgAntPackNo
	rankingType := packRow.RankingType
	switch rankingType {
	case cms.RankingTypeAntMagic:
		antPackNo = cms.FreyjaMAntPackNo
	case cms.RankingTypeAntPhysical:
		antPackNo = cms.FreyjaPAntPackNo
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	yard := validateGetRanking(c, rankingType)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	myServerId := myHero.RegServer.ServerId
	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	myRank, err := ranking.GetAntRank(yard.s.UserId(), myServerId, antPackNo, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FPlayerRank{
			FBasePlayerRank: &wdb.FBasePlayerRank{
				UserId:   yard.s.UserId(),
				Nickname: yard.s.Store().UserProfile.Name,
				Lv:       int(myHero.LvRow.Lv),
			},
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetAntRanking{
		PackNo: packet.PackNo,
		MyRank: toProtoPlayerRank(myRank, yard.scoreShift),
	}

	topRanking := ranking.GetServerRanking(myServerId, rankingType)
	if topRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(topRanking.Top,
			func(v1 *wdb.FPlayerRank) co.FPlayerRank {
				return toProtoPlayerRank(v1, yard.scoreShift)
			})
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func handleGetDgMainRanking(c *gin.Context) {
	packet := &c2l.FSocialGetDgMainRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	packRow := cms.RankingPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	rankingType := packRow.RankingType
	yard := validateGetRanking(c, rankingType)
	if yard == nil {
		return
	}

	mainCatRow := packRow.DgMainCatNoRow
	if mainCatRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	myHero := yard.s.Store().Hero
	myServerId := myHero.RegServer.ServerId
	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	myRank, err := ranking.GetDgMainRank(yard.s.UserId(), myServerId, mainCatRow.RankingPackNoRow, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FPlayerRank{
			FBasePlayerRank: &wdb.FBasePlayerRank{
				UserId:   yard.s.UserId(),
				Nickname: yard.s.Store().UserProfile.Name,
				Lv:       int(myHero.LvRow.Lv),
			},
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetDgMainRanking{
		PackNo: packet.PackNo,
		MyRank: toProtoPlayerRank(myRank, yard.scoreShift),
	}

	topRanking := ranking.GetServerRanking(myServerId, rankingType)
	if topRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(topRanking.Top,
			func(v1 *wdb.FPlayerRank) co.FPlayerRank {
				return toProtoPlayerRank(v1, yard.scoreShift)
			})
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func handleGetFestivalRanking(c *gin.Context) {
	packet := &c2l.FSocialGetFestivalRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	rankingType := packet.RankingType
	festivalType, ok := cms.MapRankingTypeToFestivalType(rankingType)
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	scheduleRow, ok := cms.FestivalScheduleByType[festivalType]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	yard := validateGetRanking(c, rankingType)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	serverId := myHero.RegServer.ServerId
	resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
	resetCounter := world.ServerResetCounter(serverId, resetContent)
	myRank, err := ranking.GetFestivalRank(yard.s.UserId(), serverId, festivalType, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FPlayerRank{
			FBasePlayerRank: &wdb.FBasePlayerRank{
				UserId:   yard.s.UserId(),
				Nickname: yard.s.Store().UserProfile.Name,
				Lv:       int(myHero.LvRow.Lv),
			},
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetFestivalRanking{
		PackNo: scheduleRow.FestivalPackNoRow.RankingPackNo,
		MyRank: toProtoPlayerRank(myRank, yard.scoreShift),
	}

	topRanking := ranking.GetServerRanking(serverId, rankingType)
	if topRanking != nil {
		if topRanking.RefreshTime != yard.entry.TopRefreshTime {
			out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
			out.TopRanking = container.TransformSlice(topRanking.Top,
				func(v1 *wdb.FPlayerRank) co.FPlayerRank {
					return toProtoPlayerRank(v1, yard.scoreShift)
				})
		} else {
			out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
		}
	}

	c.JSON(http.StatusOK, out)
}

func handleGetFestivalStageRanking(c *gin.Context) {
	packet := &c2l.FSocialGetFestivalStageRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGetRanking(c, cms.RankingTypeFestivalStage)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	serverId := myHero.RegServer.ServerId
	resetCounter := world.ServerResetCounter(serverId, cms.ResetContentFestivalStage)
	myRank, err := ranking.GetFestivalStageRank(yard.s.UserId(), serverId, resetCounter)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetFestivalStageRanking{
		MyRank: toProtoAdvRank(myRank),
	}

	topRanking := ranking.GetStageServerRanking(serverId, cms.RankingTypeFestivalStage)
	if topRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(topRanking.Top, toProtoAdvRank)
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func handleGetEventRanking(c *gin.Context) {
	packet := &c2l.FSocialGetEventRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	eventTemplatePackRow, ok := cms.EventTemplatePack[packet.PackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	validEvent, ok := cms.ValidEventTemplatePackByResetContent[eventTemplatePackRow.ResetContent]
	if !ok || eventTemplatePackRow.No != validEvent.No {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	rankingPackRow := cms.RankingPack[packet.RankingPackNo]
	if rankingPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if eventTemplatePackRow.PassRankingPackNoRow != rankingPackRow &&
		eventTemplatePackRow.DgRankingPackNoRow != rankingPackRow {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
	}

	rankingType := rankingPackRow.RankingType
	yard := validateGetRanking(c, rankingType)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	myServerId := myHero.RegServer.ServerId
	resetContent := eventTemplatePackRow.ResetContent
	resetCounter := world.ResetCounter(resetContent)
	myRank, err := ranking.GetEventRank(yard.s.UserId(), myServerId, rankingPackRow, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FPlayerRank{
			FBasePlayerRank: &wdb.FBasePlayerRank{
				UserId:   yard.s.UserId(),
				Nickname: yard.s.Store().UserProfile.Name,
				Lv:       int(myHero.LvRow.Lv),
			},
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetEventRanking{
		PackNo: packet.RankingPackNo,
		MyRank: toProtoPlayerRank(myRank, yard.scoreShift),
	}

	topRanking := ranking.GetServerRanking(myServerId, rankingType)
	if topRanking != nil {
		if topRanking.RefreshTime != yard.entry.TopRefreshTime {
			out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
			out.TopRanking = container.TransformSlice(topRanking.Top,
				func(v1 *wdb.FPlayerRank) co.FPlayerRank {
					return toProtoPlayerRank(v1, yard.scoreShift)
				})
		} else {
			out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
		}
	}

	c.JSON(http.StatusOK, out)
}

func handleGetArenaRanking(c *gin.Context) {
	packet := &c2l.FSocialGetArenaRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	rtype := packet.RankingType

	if rtype != cms.RankingTypeArenaGirlWeekly && rtype != cms.RankingTypeArenaLordWeekly {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidRankingType)
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	yard := validateGetRanking(c, packet.RankingType)
	if yard == nil {
		return
	}

	if !yard.s.Store().Hero.IsRegisteredArena() {
		rtutil.JsonSerr(c, serr.CodeDisqualifiedForRanking)
		return
	}

	packRow := cms.RankingPackRowsByType[rtype]
	cfgTopCount := int(packRow.MaxTopRankersCount)

	myHero := yard.s.Store().Hero
	myClusterId := myHero.RegServer.ClusterId
	resetCounter := world.ResetCounter(cms.ResetContentArenaWeekly)

	myRank, err := ranking.GetClusterRank(yard.s.UserId(), myClusterId, rtype, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FClusterRank{
			FBaseClusterRank: &wdb.FBaseClusterRank{
				Uint32Id: uint32(yard.s.UserId()),
			},
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetArenaRanking{
		RankingType: rtype,
		MyRank:      wpvp.ToProtoArenaRank(myRank),
	}

	clusterRanking := ranking.GetClusterRanking(myClusterId, rtype)
	top := clusterRanking.Top
	if len(top) > cfgTopCount {
		top = top[:cfgTopCount]
	}

	if clusterRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(clusterRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(top, wpvp.ToProtoArenaRank)
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func handleLookupPlayer(c *gin.Context) {
	s := session.Default(c)
	if !s.IsAuthorized() {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	packet := &c2l.FSocialLookupPlayer{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	commonLookupPlayer(c, s, packet.UserId)
}

func handleLookupPlayerByNickname(c *gin.Context) {
	s := session.Default(c)
	if !s.IsAuthorized() {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	packet := &c2l.FSocialLookupPlayerByNickname{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	userId := wdb.GetUserIdByNickname(packet.Nickname)
	if userId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodePlayerNotFound)
		return
	}

	commonLookupPlayer(c, s, userId)
}

func commonLookupPlayer(c *gin.Context, s *session.FSession, userId cms.FUserId) {
	lp, err := lookup.GetPlayer(userId)
	if err != nil {
		if errors.Is(err, wredis.GErrNil) || errors.Is(err, sql.ErrNoRows) {
			rtutil.JsonSerrWithError(c, serr.CodePlayerNotFound, gErrNoLookup)
			return
		}
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	regServer := co.FRegServer{ServerFlag: lp.ServerFlag}
	if err := genv.GGetProtoRegServerFn(lp.ServerId, &regServer); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	var guildName string
	var guildEmblemNo cms.FGuildEmblemNo
	if lp.GuildId != cms.GuildIdInvalid {
		guildFields := genv.GGetRankGuildFields(lp.GuildId)
		if guildFields != nil {
			guildName = guildFields.GuildName
			guildEmblemNo = guildFields.GuildEmblemNo
		} else {
			zapper.Error("guild not found in lookup player", "GuildId", lp.GuildId, "UserId", userId)
		}
	}

	out := &FRawLookupPlayer{
		UserId:        userId,
		RegServer:     regServer,
		IsOnline:      session.IsOnlineByUserId(userId),
		GuildName:     guildName,
		GuildEmblemNo: guildEmblemNo,
		Basic:         &lp.FLookupBasic,
		Preset:        lp.Preset,
		Talent:        lp.Talent,
		Mastery:       lp.Mastery,
		Equip:         lp.Equip,
		Skill:         lp.Skill,
		Job:           lp.Job,
		Mate:          lp.Mate,
		Dg:            lp.Dg,
		Maseki:        lp.Maseki,
	}

	if !s.IsAuthorized() {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.JSON(http.StatusOK, out)
}

func validateGetRanking(c *gin.Context, rankingType cms.ERankingType) *fGetRankingYard {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	myHero := s.Store().Hero

	if !myHero.IsRegisteredRanking() {
		rtutil.JsonSerr(c, serr.CodeDisqualifiedForRanking)
		return nil
	}

	if s.Store().Ranking == nil {
		s.Store().Ranking = genv.NewRanking()
	}

	entry := &s.Store().Ranking.Entries[rankingType]
	if isBeforeRefreshTime(entry.MyRefreshTime) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrBeforeRefreshTime)
		return nil
	}

	scoreShift, _ := ranking.RankingTypeToScoreShift(rankingType)

	return &fGetRankingYard{
		s:          s,
		entry:      entry,
		scoreShift: scoreShift,
	}
}

func getRankingTypeByAdvType(advType cms.EAdvType) (cms.ERankingType, error) {
	switch advType {
	case cms.AdvTypeHero:
		return cms.RankingTypeStage, nil
	case cms.AdvTypeMate:
		return cms.RankingTypeMateStage, nil
	default:
		return cms.RankingTypeMax, gErrInvalidRankingType
	}
}

func isBeforeRefreshTime(prev time.Time) bool {
	// 시간 제한에 1초 여유를 둔다
	return prev.Add(gconf.ClientMinRankingRefreshInterval -
		gconf.ClientMinRankingRefreshIntervalMargin).After(time.Now())
}

func newPlayerStageRank(s *session.FSession) *wdb.FPlayerStageRank {
	return &wdb.FPlayerStageRank{
		FBasePlayerRank: &wdb.FBasePlayerRank{
			UserId:   s.UserId(),
			Nickname: s.Store().UserProfile.Name,
			Lv:       int(s.Store().Hero.LvRow.Lv),
		},
	}
}

func toProtoAdvRank(v1 *wdb.FPlayerStageRank) co.FPlayerStageRank {
	return co.FPlayerStageRank{
		UserId:     v1.UserId,
		Nickname:   v1.Nickname,
		Lv:         int32(v1.Lv),
		Rank:       int32(v1.Rank),
		Difficulty: int32(v1.Difficulty),
		StageNo:    v1.Stage,
		WinTimeUs:  cms.FI64Id(v1.WinTime.Unix()),
	}
}

func clusterToProtoAdvRank(v1 *wdb.FClusterRank) co.FPlayerStageRank {
	uint64Score := uint64(v1.Score)
	difficulty, stage := wdb.ConvertFromAdvScore(uint64Score)

	return co.FPlayerStageRank{
		UserId:     v1.UserId,
		Nickname:   v1.Nickname,
		Rank:       int32(v1.Rank),
		Difficulty: int32(difficulty),
		StageNo:    stage,
		WinTimeUs:  cms.FI64Id(v1.WinTime.Unix()),
	}
}

func toProtoPlayerRank(v1 *wdb.FPlayerRank, scoreDivisor int) co.FPlayerRank {
	score := v1.Score
	if scoreDivisor > 1 {
		score = float64(int64(score) / int64(scoreDivisor))
	}

	return co.FPlayerRank{
		UserId:    v1.UserId,
		Nickname:  v1.Nickname,
		Lv:        int32(v1.Lv),
		Rank:      int32(v1.Rank),
		Score:     score,
		WinTimeUs: cms.FI64Id(v1.WinTime.Unix()),
	}
}
*/
