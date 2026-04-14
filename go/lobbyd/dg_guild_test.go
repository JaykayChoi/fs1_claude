package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wdb"
	"testing"
)

func TestDgGuildRaid(t *testing.T) {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		t.Log("guild raid is off")
		return
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	// case 1: 길드 미가입시 실패 테스트
	k.ReqDgGuildRaidStatus()
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("must be failed without guild"))
	}

	// case 2: 길드 가입 후 동일 날짜에 레이드 참여 실페 테스트
	k2, _ := prepareDevCloneToPlay(k)
	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	kaiju.CheatToUnlock(k2, cms.GuildUnlockRow)
	k2.CheatItem(cms.ItemNoGuildCreateCost, int(cms.GuildCreateCost))
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("create guild: %v"), k2.GetLastErr())
	}
	k2.SocialGuildCreate("BOTGR1", cms.GuildJoinPolicyAuto)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("create guild: %v"), k2.GetLastErr())
	}
	defer func() {
		wdb.GetDbe().Modify("DELETE FROM guilds WHERE guild_id = ?", k2.Store().User.UserGuild.GuildId)
		removeRedisHashGuildRaidRanking(k2.Store().User.UserGuild.GuildId)
	}()

	k2.ReqDgGuildRaidStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	rStatusInfo := k2.DgGuildRaidInfo
	k2.ReqDgEnterGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("must be failed since player cannot join raid on the same day he joined guild"))
	}

	// case 3: 하루 지난 후 티켓이 없을 때 실패 테스트
	k3, _ := prepareDevCloneToPlay(k)
	k3.ReqStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}
	// 하루 지남
	k3.CheatResetContent(cms.ResetContentGuildDaily)
	k3.ReqDgGuildRaidStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}
	defer func() {
		wdb.GetDbe().Modify("DELETE FROM guild_raid_progresses WHERE guild_id = ?", k3.DgGuildRaidInfo.GuildId)
	}()

	rStatusInfo = k3.DgGuildRaidInfo
	costItem := rStatusInfo.GuildRaidRow.GuildRaidPackNoRow.ContentTicketNoRow.TicketItemNo

	beforeCount := k.CountItem(costItem)
	// 기본으로 지급된 아이템이 있을 경우 테스트 건너뜀
	if beforeCount <= 0 {
		k3.ReqDgEnterGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo)
		if k3.GetLastErr() == nil {
			t.Fatal(color.Red("must be failed without cost item"))
		}
	}

	// case 4: 길드 레이드 enter 성공 테스트
	k4, _ := prepareDevCloneToPlay(k)
	k4.ReqStatus()
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	k4.ReqDgGuildRaidStatus()
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}
	defer func() {
		wdb.GetDbe().Modify("DELETE FROM guild_raid_progresses WHERE guild_id = ?", k4.DgGuildRaidInfo.GuildId)
	}()

	rStatusInfo = k4.DgGuildRaidInfo
	k4.CheatItem(costItem, 1)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k4.GetLastErr())
	}
	curGuildRaidNo := rStatusInfo.GuildRaidRow.No

	k4.ReqDgEnterGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	// case 5: 길드 레이드 end 성공 테스트
	// 데미지가 0인 경우 테스트
	k4.ReqDgEndGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo, 0)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	k4.ReqDgEnterGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	// 누적데미지가 보스 체력보다 작은 경우 테스트
	damage := rStatusInfo.GuildRaidRow.MaxHp / 2
	prevBossHP := rStatusInfo.GuildRaidRow.MaxHp
	remainedBossHP := rStatusInfo.GuildRaidRow.MaxHp - damage
	k4.ReqDgEndGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo, damage)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}
	rStatusInfo = k4.DgGuildRaidInfo
	if curGuildRaidNo != rStatusInfo.GuildRaidRow.No || rStatusInfo.CurAccDamage != damage {
		t.Fatalf(color.Red("dmage mismatch: %f != %f"), rStatusInfo.CurAccDamage, damage)
	}

	k4.ReqDgEnterGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	// 누적 데미지가 보스 체력보다 큰 경우 테스트
	damage2 := remainedBossHP + 100
	k4.ReqDgEndGuildRaid(rStatusInfo.GuildId, rStatusInfo.WeeklyResetCounter, rStatusInfo.GuildRaidNo, damage2)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}
	rStatusInfo = k4.DgGuildRaidInfo
	if curGuildRaidNo == rStatusInfo.GuildRaidRow.No {
		t.Fatalf(color.Red("guild raid no must be different: %d != %d"), curGuildRaidNo, rStatusInfo.GuildRaidRow.No)
	}
	if rStatusInfo.SupportTokenCnt != 0 {
		t.Fatalf(color.Red("support token cnt must be cleared: %d"), rStatusInfo.SupportTokenCnt)
	}
	if rStatusInfo.CurAccDamage != 100 {
		t.Fatalf(color.Red("current acc dmage mismatch: %f != 0"), rStatusInfo.CurAccDamage)
	}
	if rStatusInfo.WinAccDamage != prevBossHP {
		t.Fatalf(color.Red("win acc dmage mismatch: %f != %f"), rStatusInfo.WinAccDamage, prevBossHP)
	}
	if rStatusInfo.LastWinUs == 0 {
		t.Fatal(color.Red("last win time must not be zero"))
	}

	k4.FetchDgGuildRaidClearRewards()
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}

	if k4.DgGuildRaidInfo.RewardedRaidNo != curGuildRaidNo {
		t.Fatalf(color.Red("rewarded raid no mismatch: %d != %d"), k4.DgGuildRaidInfo.RewardedRaidNo, curGuildRaidNo)
	}
}
*/
