package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildDonate(c *gin.Context) {
	packet := &c2l.FSocialGuildDonate{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// 기부 가능한지 확인
	userGuild := s.Store().Hero.UserGuild
	newDonationCount := userGuild.GuildDonationCount + 1
	worldResetCounter := int32(world.ResetCounter(cms.ResetContentGuildDaily))
	if userGuild.GuildDonationResetCounter != worldResetCounter {
		newDonationCount = 1
	}

	guildDonationRow := cms.GuildDonation[cms.FGuildDonationNo(newDonationCount)]
	if guildDonationRow == nil {
		rtutil.JsonSerr(c, serr.CodeGuildCannotDonateMore)
		return
	}

	// 아이템 차감
	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	if guildDonationRow.CostItemNoRow != nil {
		consumeItem := witem.GetStackable(s.Store().Inven, guildDonationRow.CostItemNo)
		if consumeItem == nil {
			rtutil.JsonSerr(c, serr.CodeGeneral)
			return
		}
		witem.ConsumeStackItemToDiff(consumeItem, int(guildDonationRow.CostAmount), itemDiff)

		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, int(guildDonationRow.CostAmount),
			int(guildDonationRow.CostItemNo), 0, trackDiff)
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeGuildDonate, 1, 0, 0, trackDiff)

	// 길드 포인트 지급
	if guildDonationRow.ItemNoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    guildDonationRow.ItemNoRow,
			Amount: int(guildDonationRow.Amount),
		}, itemDiff)
	}
	if guildDonationRow.Item2NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    guildDonationRow.Item2NoRow,
			Amount: int(guildDonationRow.Amount2),
		}, itemDiff)
	}
	if guildDonationRow.Item3NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    guildDonationRow.Item3NoRow,
			Amount: int(guildDonationRow.Amount3),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SaveDonation(s.UserId(), itemDiff, newDonationCount, worldResetCounter, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 길드에 적용
	myGuild, err := guild.Donate(packet.GuildId, s.UserId(), world.ResetCounter(cms.ResetContentGuildContribWeekly))
	if err != nil {
		// 기획상 해당 에러가 발생해도 큰 문제가 없음
		zapper.Error("handleGuildDonate: guild donation failed",
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"GuildId", packet.GuildId,
			"Error", err.Error())
	}

	// update memory
	s.Store().Hero.UserGuild.GuildDonationCount = newDonationCount
	s.Store().Hero.UserGuild.GuildDonationResetCounter = worldResetCounter
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	// 레디스에 기여도 적용 (기여도 업데이트는 실패해도 큰 상관이 없음)
	if err := wredis.AddGuildContrib(packet.GuildId, s.UserId(), int(cms.GuildContribPerDonation),
		world.ResetCounter(cms.ResetContentGuildContribWeekly)); err != nil {

		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if myGuild.GuildId.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, errors.New("guild is not valid"))
		return
	}

	s.Store().Hero.UserGuild.GuildId = myGuild.GuildId

	// resp
	out := &l2c.FSocialGuildDonate{
		Guild:         myGuild,
		ItemDiff:      witem.ItemDiffToProtoItems(s, itemDiff),
		DonationCount: newDonationCount,
		TrackDiff:     genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
