package dg_guild

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package dg_guild

import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleEndRaid(c *gin.Context) {
	packet := &c2l.FDgEndGuildRaid{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myDungeon := s.Store().Dungeon

	g := guild.GetGuildByUser(s.UserId())
	if g == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	// 길드 가입한 날에는 레이드 참여 불가
	if errCode := checkJoinConstraints(s.UserId()); errCode != serr.CodeNoError {
		rtutil.JsonSerr(c, errCode)
		return
	}

	// enter 시점의 레이드 진행 상태 가져오기
	dgGuildRaid := myDungeon.GuildRaid
	if dgGuildRaid == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("enter guild raid first before finish"))
		return
	}

	if dgGuildRaid.WeeklyResetCounter != packet.WeeklyResetCounter {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("weekly reset counter mismatch: %d != %d", dgGuildRaid.WeeklyResetCounter, packet.WeeklyResetCounter))
		return
	}
	curRaidRow := dgGuildRaid.GuildRaidRow
	if curRaidRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("no available guild raid exists"))
		return
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	var isBossKilled bool
	var ticket *genv.FItemTicket
	var dbConsume *wdb.FConsumeItemTicket

	var err error
	ticket, err = getGuildRaidItemTicket(s, curRaidRow.GuildRaidPackNoRow)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientTicket, err)
		return
	}

	var code serr.ECodeType
	dbConsume, code = wticket.PrepareConsumeItem(ticket, c, s, &s.Store().User.ContentStat, itemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	rDamageResult, err := guild.AdvanceGuildRaidProgress(g.GuildId, s.UserId(), packet.Damage, packet.KilledByMe, packet.WeeklyResetCounter)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 유저 해킹 시도 체크
	if packet.KilledByMe && curRaidRow == rDamageResult.NextGuildRaidRow {
		nextRaidNo := int(cms.DgRaidNoInvalid)
		if rDamageResult.NextGuildRaidRow != nil {
			nextRaidNo = int(rDamageResult.NextGuildRaidRow.No)
		}
		rtutil.Log(c, zapper.Bool("killedByMe", packet.KilledByMe),
			zapper.Int("curRaidNo", int(curRaidRow.No)), zapper.Int("nextRaidNo", nextRaidNo),
			zapper.Int("userScore", int(rDamageResult.UserScore)),
			zapper.Int("winAccDamage", int(rDamageResult.WinAccDamage)))
	}

	// 랭킹 저장
	if packet.Damage > 0 {
		isBossKilled = packet.KilledByMe && curRaidRow != rDamageResult.NextGuildRaidRow
		clusterId := s.Store().User.RegServer.ClusterId
		serverId := s.Store().User.RegServer.ServerId
		guildScore := rDamageResult.WinAccDamage + rDamageResult.NextStartDamage
		wredis.SaveGuildRaid(g.GuildId, clusterId, int(dgGuildRaid.WeeklyResetCounter), guildScore, rDamageResult.LastWinTime)
		wredis.SaveGuildRaidUser(s.UserId(), int(serverId), int(g.GuildId), clusterId, int(dgGuildRaid.WeeklyResetCounter), s.Nickname(), 0, rDamageResult.UserScore)
		// 실제로 전투한 레이드는 enter 시점과 다를 수 있으나 랭킹팩번호는 동일 (curRaidRow를 사용해도 됨)
		wdb.InsertIgnoreRankingReward(s.UserId(), rDamageResult.CurGuildRaidRow.GuildRaidPackNoRow.GuildRankingPackNoRow.No)
		wdb.InsertIgnoreRankingReward(s.UserId(), rDamageResult.CurGuildRaidRow.GuildRaidPackNoRow.UserRankingPackNoRow.No)
	}

	// 참여 보상 (enter 시점의 보스를 지나가면 lastHit 보상으로 교체)
	if curRaidRow.PRewardItemNoRow != nil {
		participationReward := genv.FItem{
			Row:    curRaidRow.PRewardItemNoRow,
			Amount: int(curRaidRow.PRewardAmount),
		}
		if isBossKilled {
			participationReward.Amount = int(curRaidRow.PLastHitRewardAmount)
		}
		witem.IncItemGroupToDiff(s, &participationReward, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 티켓과 참여보상을 디비에 저장
	// ValidateDiff 때문에 AdvanceGuildRaidProgress 함수 밖에서 수행
	if err := wdb.SaveTicketAndReward(s.UserId(), itemDiff, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wticket.ApplyConsumeItem(ticket, dbConsume)

	// track 처리는 별도로 함
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, 1, int(ticket.Item.Row.No), 0, trackDiff)

	if isBossKilled {
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGuildRaidKill, 1, 0, 0, trackDiff)
	}

	if err := wdb.SaveTrackDiff(s.UserId(), trackDiff); err != nil {
		// 실패하면 경고만 찍고 마무리
		zapper.Warn("Failed to save track diff for guild raid", "UserId", int(s.UserId()), "Error", err)
		// trackDiff 초기화
		trackDiff = genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	} else {
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	// 길드 레이드 입장시 설정한 정보 초기화
	myDungeon.GuildRaid = nil

	// 다음 스테이지 스폰 정보 미리 계산
	var stageRow *cms.FDgStageRow
	spawnWaves := make([]co.FSpawnWave, 0)
	if rDamageResult.NextGuildRaidRow != nil {
		var err error
		stageRow, spawnWaves, err = getStageSpawnInfos(rDamageResult.NextGuildRaidRow, s.Store().User, s.Store().Inven)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	rtutil.Log(c, zapper.Bool("IsBossKilled", isBossKilled))

	// 응답 패킷 전송
	out := &l2c.FDgEndGuildRaid{
		ItemDiff:          witem.ItemDiffToProtoItems(s, itemDiff),
		ItemTicket:        genv.ToProtoContentTicket(ticket),
		SupportTokenCnt:   rDamageResult.SupportTokenCnt,
		IsKiller:          rDamageResult.IsKiller,
		NextRaidNo:        cms.GuildRaidNoInvalid,
		SpawnWaves:        spawnWaves,
		NextStartDamage:   rDamageResult.NextStartDamage,
		WinAccDamage:      rDamageResult.WinAccDamage,
		UnrewardedBossCnt: rDamageResult.UnrewardedBossCnt,
		TrackDiff:         genv.ToProtoTrackDiff(trackDiff),
	}
	if rDamageResult.NextGuildRaidRow != nil {
		out.NextRaidNo = rDamageResult.NextGuildRaidRow.No
	}
	if stageRow != nil {
		out.StageNo = stageRow.No
	}

	c.JSON(http.StatusOK, out)
}
*/
