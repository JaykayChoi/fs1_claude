package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildCreate(c *gin.Context) {
	packet := &c2l.FSocialGuildCreate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !wunlock.IsGuildUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	if !world.IsValidName(packet.GuildName) {
		rtutil.JsonSerr(c, serr.CodeInvalidName)
		return
	}

	// 길드 이름이 금지된 이름인지 확인
	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(packet.GuildName)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeNicknameForbidden)
			return
		}
	}

	consumeItem := witem.GetStackable(s.Store().Inven, cms.ItemNoGuildCreateCost)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeGeneral)
		return
	}

	// 소모 아이템이 충분한지 확인만 하고 차감은 뒤에서 한다
	if consumeItem.Amount < int(cms.GuildCreateCost) {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	// 길드 생성

	emblemNo := packet.EmblemNo
	if emblemNo.IsInvalid() {
		dice := random.Intn(len(cms.GuildEmblemArr))
		emblemNo = cms.GuildEmblemArr[dice].No
	}

	newGuild, err := guild.Create(s.Store().User.RegServer.ServerId, s.UserId(),
		packet.GuildName, packet.JoinPolicy, emblemNo)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := guild.CreateGuildRaidStatus(newGuild.GuildId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 원래는 아이템 소모부터하고 길드를 만들어야되나 편의상 길드명 예약 시스템을 만들지 않고 후차감한다
	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(consumeItem, int(cms.GuildCreateCost), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		zapper.Error("handleGuildCreate: item diff validation failed",
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"GuildId", newGuild.GuildId,
			"Error", err.Error())
		rtutil.JsonSerrFull(c, err)
		return
	}
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, int(cms.GuildCreateCost),
		int(cms.ItemNoGuildCreateCost), 0, trackDiff)

	if err := wdb.SaveInventoryWithTrackDiff(s.UserId(), itemDiff, trackDiff); err != nil {
		zapper.Error("handleGuildCreate: save inventory failed",
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"GuildId", newGuild.GuildId,
			"Error", err.Error())
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	s.Store().User.UserGuild.GuildId = newGuild.GuildId

	joinGuildChannel(s.UserId(), newGuild.GuildId)
	guild.AddGuildRaidUser(newGuild.GuildId, s.UserId())

	ranking.UpdateArenaUserGuild(guild.NewRankUserGuildWithProto(s.UserId(), &newGuild))

	// resp
	out := &l2c.FSocialGuildCreate{
		Guild:     newGuild,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
