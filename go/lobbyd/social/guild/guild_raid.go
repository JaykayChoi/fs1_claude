package guild

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/co"
	"sync"
	"time"
)

type FGuildRaidUsers = map[cms.FUserId]*wdb.FDBGuildRaidUser

type FGuildRaidStatus struct {
	Progress  wdb.FDBGuildRaidProgress
	RaidUsers FGuildRaidUsers
}

type FGuildRaidDamageResult struct {
	SupportTokenCnt   int32
	IsKiller          bool
	CurGuildRaidRow   *cms.FGuildRaidRow // 실제로 전투한 레이드. enter 시점의 레이드와 다를 수 있다.
	NextGuildRaidRow  *cms.FGuildRaidRow // 다음 레이드
	NextStartDamage   float64
	WinAccDamage      float64
	LastWinTime       time.Time
	UserScore         float64
	UnrewardedBossCnt int32
}

var gGuildRaidStatusMap = make(map[cms.FGuildId]*FGuildRaidStatus)
var gGuildRaidPackRow *cms.FGuildRaidPackRow
var gGRWeeklyResetCounter int32
var gRaidMutex sync.Mutex

func InitGuildRaid() error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	wrc := int32(world.ResetCounter(cms.ResetContentGuildRaid))

	if err := loadOrCreateGuildRaidSetting(wrc); err != nil {
		return err
	}

	if err := loadOrCreateGuildRaidStatus(wrc); err != nil {
		return err
	}

	gGRWeeklyResetCounter = wrc

	zapper.Info("Loaded guild raids", "Count", len(gGuildRaidStatusMap))

	return nil
}

func TryResetGuildRaid() error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	wrc := int32(world.ResetCounter(cms.ResetContentGuildRaid))

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	if gGRWeeklyResetCounter == wrc {
		return nil
	}

	nextGuildRaidPackRow := cms.GetNextGuildRaidPack(gGuildRaidPackRow)
	if err := wdb.UpsertGuildRaidSetting(wrc, nextGuildRaidPackRow.No); err != nil {
		return err
	}

	nextGuildRaidStatusMap := make(map[cms.FGuildId]*FGuildRaidStatus)
	for guildId, prevStatus := range gGuildRaidStatusMap {
		rStatus := newGuildRaidStatus(guildId, nextGuildRaidPackRow, wrc)
		if err := wdb.InsertGuildRaidProgress(guildId, wrc, rStatus.Progress.GuildRaidRow.No); err != nil {
			return err
		}
		rStatus.RaidUsers = prevStatus.RaidUsers
		for _, u := range prevStatus.RaidUsers {
			// 메모리 상에서만 리셋하고 디비 저장은 유저가 레이드 end를 호출할 때 저장한다.
			u.TryWeeklyReset(wrc)
		}
		nextGuildRaidStatusMap[guildId] = rStatus
	}

	gGRWeeklyResetCounter = wrc
	gGuildRaidPackRow = nextGuildRaidPackRow
	gGuildRaidStatusMap = nextGuildRaidStatusMap

	return nil
}

// 기획자를 위한 치트키 용 함수
func RefreshGuildRaidForDev() error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	raidRow := cms.GetNextGuildRaid(gGuildRaidPackRow, nil)
	if err := wdb.RefreshGuildRaidForTest(raidRow.No); err != nil {
		return err
	}

	if err := loadOrCreateGuildRaidStatus(gGRWeeklyResetCounter); err != nil {
		return err
	}

	return nil
}

// 길드 생성시 호출한다.
func CreateGuildRaidStatus(guildId cms.FGuildId) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus != nil {
		return fmt.Errorf("guild raid status already exists: %d", guildId)
	}

	rStatus = newGuildRaidStatus(guildId, gGuildRaidPackRow, gGRWeeklyResetCounter)
	if err := wdb.InsertGuildRaidProgress(guildId, gGRWeeklyResetCounter, rStatus.Progress.GuildRaidRow.No); err != nil {
		return err
	}
	gGuildRaidStatusMap[guildId] = rStatus

	return nil
}

// 길드 삭제시 호출한다. 디비에서는 삭제하지 않는다.
func DeleteGuildRaidStatus(guildId cms.FGuildId) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return fmt.Errorf("no matching guild: %d", guildId)
	}

	delete(gGuildRaidStatusMap, guildId)

	return nil
}

// 유저가 필요한 길드레이드 관련 정보를 반환한다.
func GetDgGuildRaid(guildId cms.FGuildId, userId cms.FUserId) (*genv.FDgGuildRaid, error) {
	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		rStatus = newGuildRaidStatus(guildId, gGuildRaidPackRow, gGRWeeklyResetCounter)
		if err := wdb.InsertGuildRaidProgress(guildId, gGRWeeklyResetCounter, rStatus.Progress.GuildRaidRow.No); err != nil {
			return nil, err
		}
		gGuildRaidStatusMap[guildId] = rStatus
	}

	unrewardedBossCnt := int32(0)
	guildScores := make([]co.FGuildRaidScore, 0)
	for _, u := range rStatus.RaidUsers {
		guildScores = append(guildScores, co.FGuildRaidScore{
			UserId: u.UserId,
			Score:  u.AccDamage,
		})
		if u.UserId == userId {
			unrewardedBossCnt = u.ClearRewards.UnrewardedBossCnt
		}
	}

	ret := &genv.FDgGuildRaid{
		GuildId:             rStatus.Progress.GuildId,
		WeeklyResetCounter:  gGRWeeklyResetCounter,
		GuildRaidRow:        rStatus.Progress.GuildRaidRow,
		SupportTokenCnt:     rStatus.Progress.SupportTokenCnt,
		CurAccDamage:        rStatus.Progress.CurAccDamage,
		WinAccDamage:        rStatus.Progress.WinAccDamage,
		LastWinGuildRaidRow: rStatus.Progress.LastWinGuildRaidRow,
		LastWinTime:         rStatus.Progress.LastWinTime,
		UnrewardedBossCnt:   unrewardedBossCnt,
		InGuildRank:         guildScores,
	}

	ru := rStatus.RaidUsers[userId]
	if ru != nil {
		ret.RewardedRaidRow = ru.RewardedGuildRaidRow
	}

	return ret, nil
}

func GetGuildRaidClearRewardItems(guildId cms.FGuildId, userId cms.FUserId) (*cms.FGuildRaidRow, *cms.FGuildRaidRow, map[cms.FItemNo]genv.FItem) {
	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return nil, nil, make(map[cms.FItemNo]genv.FItem)
	}

	ru := rStatus.RaidUsers[userId]
	if ru == nil {
		return nil, nil, make(map[cms.FItemNo]genv.FItem)
	}

	return rStatus.Progress.LastWinGuildRaidRow, ru.RewardedGuildRaidRow, convertToGuildRaidClearRewardItems(ru.ClearRewards.Rewards)
}

// TODO: clearRewards를 바로 클리어 안하고 itemDiff에서 변경된 수량만큼 차감하면 더 정밀하므로 이리 개선해본다.
func FetchClearRewards(guildId cms.FGuildId, userId cms.FUserId, itemDiff *genv.FItemDiff) (*cms.FGuildRaidRow, error) {
	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return nil, fmt.Errorf("guild raid status does not exist: %d", guildId)
	}

	ru := rStatus.RaidUsers[userId]
	if ru == nil {
		return nil, fmt.Errorf("guild raid user does not exist: %d", userId)
	}

	rewardedRaidRow := rStatus.Progress.LastWinGuildRaidRow
	if rewardedRaidRow == nil {
		return nil, fmt.Errorf("invalid last win guild raid row")
	}

	clearRewards := wdb.NewRaidClearRewards() // delete clear rewards
	wdb.FetchClearRewards(guildId, userId, rewardedRaidRow.No, clearRewards, itemDiff)

	ru.RewardedGuildRaidRow = rewardedRaidRow
	ru.ClearRewards = clearRewards

	return ru.RewardedGuildRaidRow, nil
}

func GetGuildRaidProgress(guildId cms.FGuildId) (wdb.FDBGuildRaidProgress, error) {
	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return wdb.FDBGuildRaidProgress{}, fmt.Errorf("guild raid status does not exist: %d", guildId)
	}

	return rStatus.Progress, nil
}

// 길드 가입시 호출
func AddGuildRaidUser(guildId cms.FGuildId, userId cms.FUserId) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return fmt.Errorf("no matching raid status for guild: %d", guildId)
	}

	rUser := rStatus.RaidUsers[userId]
	if rUser != nil {
		return nil
	}

	rUser = newGuildRaidUser(guildId, userId, gGRWeeklyResetCounter)
	if err := wdb.UpsertGuildRaidUserWithEmptyClearRewards(&rUser.FDBGuildRaidUserBase); err != nil {
		return err
	}

	rStatus.RaidUsers[userId] = rUser

	return nil
}

// 길드 탙퇴시 호출
func RemoveGuildRaidUser(guildId cms.FGuildId, userId cms.FUserId) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildRaid) {
		return nil
	}

	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return fmt.Errorf("no matching raid status for guild: %d", guildId)
	}

	rUser := rStatus.RaidUsers[userId]
	if rUser == nil {
		return nil
	}

	if err := wdb.DeleteGuildRaidUserAndRewards(guildId, userId); err != nil {
		return err
	}

	delete(rStatus.RaidUsers, rUser.UserId)

	return nil
}

func AdvanceGuildRaidProgress(guildId cms.FGuildId, userId cms.FUserId, damage float64, killedByMe bool, wrc int32) (*FGuildRaidDamageResult, error) {
	gRaidMutex.Lock()
	defer gRaidMutex.Unlock()

	rStatus := gGuildRaidStatusMap[guildId]
	if rStatus == nil {
		return nil, fmt.Errorf("no matching raid status for guild: %d", guildId)
	}
	if rStatus.Progress.WeeklyResetCounter != wrc {
		return nil, fmt.Errorf("weekly reset counter mismatch: %d != %d", rStatus.Progress.WeeklyResetCounter, wrc)
	}
	curRaidRow := rStatus.Progress.GuildRaidRow
	if curRaidRow == nil {
		return nil, fmt.Errorf("cleared all guild raids")
	}

	rUser := rStatus.RaidUsers[userId]
	if rUser == nil {
		return nil, fmt.Errorf("no raid user: %d, %d", guildId, userId)
	}

	isKiller := false

	// 시전자 디비
	dbUserBase := rUser.FDBGuildRaidUserBase
	dbUserBase.AccDamage += damage

	clearedRaids := make([]cms.FGuildRaidNo, 0)

	// 레이드 진행 디비
	dbProgress := rStatus.Progress // cms row가 포인터인것 뺴고 다른 항목들은 deep copy 가능

	// 데미지가 소진될때가지 다음번 레이드를 진행함
	for damage > 0 {
		curRaidNo := dbProgress.GuildRaidRow.No

		killed, remainDamage := applyGuildRaidDamage(&dbProgress, damage, killedByMe)
		if killed {
			clearedRaids = append(clearedRaids, curRaidNo)
			isKiller = true
		}
		damage = remainDamage

		// 다음번 레이드가 존재하지 않으면 빠져나감
		if dbProgress.GuildRaidRow == nil {
			break
		}
	}

	dbRewards := make([]wdb.FDBGuildRaidClearRewards, 0)
	if len(clearedRaids) > 0 {
		for _, candUser := range rStatus.RaidUsers {
			temp := candUser.ToDBGuildRaidClearRewards()
			for _, raidNo := range clearedRaids {
				addGuildRaidClearRewards(raidNo, temp.ClearRewards)
			}
			dbRewards = append(dbRewards, *temp)
		}
	}

	// 디비에 저장
	if err := wdb.AdvanceGuildRaidProgress(&dbProgress, &dbUserBase, dbRewards); err != nil {
		return nil, err
	}

	// 메모리에 적용
	rStatus.Progress = dbProgress
	rUser.FDBGuildRaidUserBase = dbUserBase
	for _, dbReward := range dbRewards {
		cand, ok := rStatus.RaidUsers[dbReward.UserId]
		if !ok {
			return nil, fmt.Errorf("applying clear reward to memㅐroy failed at userId: %d, %d", dbReward.GuildId, dbReward.UserId)
		}
		cand.ClearRewards = dbReward.ClearRewards
	}

	ret := &FGuildRaidDamageResult{
		SupportTokenCnt:   rStatus.Progress.SupportTokenCnt,
		IsKiller:          isKiller,
		CurGuildRaidRow:   curRaidRow,
		NextGuildRaidRow:  rStatus.Progress.GuildRaidRow,
		NextStartDamage:   rStatus.Progress.CurAccDamage,
		WinAccDamage:      rStatus.Progress.WinAccDamage,
		LastWinTime:       rStatus.Progress.LastWinTime,
		UserScore:         rUser.AccDamage,
		UnrewardedBossCnt: rUser.ClearRewards.UnrewardedBossCnt,
	}

	return ret, nil
}

func convertToGuildRaidClearRewardItems(clearRewards map[cms.FItemNo]int32) map[cms.FItemNo]genv.FItem {
	ret := make(map[cms.FItemNo]genv.FItem)

	for itemNo, itemAmount := range clearRewards {
		row := cms.Item[itemNo]
		if row == nil {
			continue
		}
		item := ret[itemNo]
		item.Row = row
		item.Amount += int(itemAmount)
		ret[itemNo] = item
	}

	return ret
}

func addGuildRaidClearRewards(raidNo cms.FGuildRaidNo, raidRewards *wdb.FRaidClearRewards) {
	if raidNo == cms.GuildRaidNoInvalid {
		return
	}

	// 미수령 보스 갯수 증가
	raidRewards.UnrewardedBossCnt++
	// 아이템 추가
	if cands, ok := cms.GuildRaidClearRewards[raidNo]; ok {
		for _, cand := range cands {
			raidRewards.Rewards[cand.ItemRow.No] += int32(cand.Amount)
		}
	}
}

// 해당 주의 길드레이드 팩을 로딩한다. 없으면 첫번째 팩을 로딩한다.
func loadOrCreateGuildRaidSetting(weeklyResetCount int32) error {
	rPackRowNo, err := wdb.LoadGuildRaidSetting(weeklyResetCount)
	if err != nil {
		return fmt.Errorf("cannot load guild raid: %w", err)
	}

	var rPackRow *cms.FGuildRaidPackRow

	if rPackRowNo == cms.GuildRaidPackNoInvalid {
		rPackRow = cms.GetNextGuildRaidPack(nil)
		if err := wdb.UpsertGuildRaidSetting(weeklyResetCount, rPackRow.No); err != nil {
			return err
		}
	} else {
		rPackRow = cms.GuildRaidPack[rPackRowNo]
		if rPackRow == nil {
			return fmt.Errorf("no valid guild raid pack: %d", rPackRowNo)
		}
	}

	gGuildRaidPackRow = rPackRow

	return nil
}

func loadOrCreateGuildRaidStatus(wrc int32) error {
	statusCands := make(map[cms.FGuildId]*FGuildRaidStatus)

	for guildId := range gGuilds {
		// 길드레이드 진행상황 로딩
		dbGRProgress, err := wdb.LoadGuildRaidProgress(guildId, wrc)
		if err != nil {
			return err
		}

		var statusCand *FGuildRaidStatus
		// case 1: 길드레이드 진행 상황이 없는 경우 새로 생성하고 디비에 저장
		if dbGRProgress == nil {
			statusCand = newGuildRaidStatus(guildId, gGuildRaidPackRow, wrc)
			if err := wdb.InsertGuildRaidProgress(guildId, wrc, statusCand.Progress.GuildRaidRow.No); err != nil {
				return err
			}
		} else {
			// case 2: 길드레이드 진행 상황이 있는 경우
			statusCand = &FGuildRaidStatus{
				Progress:  *dbGRProgress,
				RaidUsers: make(FGuildRaidUsers),
			}
		}
		statusCands[guildId] = statusCand
	}

	// 레이드 참여 기록이 있는 길드원 정보 로딩
	for guildId, statusCand := range statusCands {
		dbUsers, err := wdb.LoadGuildRaidUsers(guildId)
		if err != nil {
			return err
		}
		for _, ru := range dbUsers {
			clearRewards, err := wdb.LoadGuildRaidUserClearRewards(ru.GuildId, ru.UserId)
			if err != nil {
				if !errors.Is(err, sql.ErrNoRows) {
					return err
				}
			}
			if clearRewards.UnrewardedBossCnt == -1 {
				clearRewards.UnrewardedBossCnt = calUnRewaredBossCntByOldData(statusCand, ru.RewardedGuildRaidRow)
			}
			ru.TryWeeklyReset(wrc)
			ru.ClearRewards = clearRewards
			statusCand.RaidUsers[ru.UserId] = ru
		}
	}

	// 레이드 참여 기록이 없는 길드원에 대해 기본값으로 생성
	for userId, pGuild := range gGuildsByUser {
		statusCand, ok := statusCands[pGuild.GuildId]
		if !ok {
			continue
		}
		if _, ok := statusCand.RaidUsers[userId]; !ok {
			dbUser := newGuildRaidUser(pGuild.GuildId, userId, wrc)
			if err := wdb.UpsertGuildRaidUserWithEmptyClearRewards(&dbUser.FDBGuildRaidUserBase); err != nil {
				return err
			}
			statusCand.RaidUsers[userId] = dbUser
		}
	}

	gGuildRaidStatusMap = statusCands
	return nil
}

func calUnRewaredBossCntByOldData(raidStatus *FGuildRaidStatus, rewaredRow *cms.FGuildRaidRow) int32 {
	if raidStatus.Progress.LastWinGuildRaidRow == nil {
		return 0
	}
	lastWinNo := int32(raidStatus.Progress.LastWinGuildRaidRow.No)
	rewardedNo := int32(raidStatus.Progress.LastWinGuildRaidRow.GuildRaidPackNoRow.GuildRaidNoRows[0].No)
	if rewaredRow != nil {
		rewardedNo = int32(rewaredRow.No)
	}
	if rewardedNo >= lastWinNo {
		return 0
	}

	return lastWinNo - rewardedNo + 1
}

func newGuildRaidStatus(guildId cms.FGuildId, guildRaidPackRow *cms.FGuildRaidPackRow, weeklyResetCounter int32) *FGuildRaidStatus {
	return &FGuildRaidStatus{
		Progress: wdb.FDBGuildRaidProgress{
			GuildId:            guildId,
			WeeklyResetCounter: weeklyResetCounter,
			GuildRaidRow:       cms.GetNextGuildRaid(guildRaidPackRow, nil),
			LastWinTime:        time.Time{},
		},
		RaidUsers: make(FGuildRaidUsers),
	}
}

func newGuildRaidUser(guildId cms.FGuildId, userId cms.FUserId, wrc int32) *wdb.FDBGuildRaidUser {
	ret := &wdb.FDBGuildRaidUser{
		FDBGuildRaidUserBase: wdb.FDBGuildRaidUserBase{
			GuildId:            guildId,
			UserId:             userId,
			WeeklyResetCounter: wrc,
		},
		ClearRewards: wdb.NewRaidClearRewards(),
	}

	return ret
}

func applyGuildRaidDamage(dbProgress *wdb.FDBGuildRaidProgress, damage float64, killedByMe bool) (bool, float64) {
	maxBossHP := dbProgress.GuildRaidRow.MaxHp
	remainedDamage := float64(0)

	killed := dbProgress.CurAccDamage+damage >= maxBossHP || (killedByMe && (dbProgress.CurAccDamage+damage >= maxBossHP-1))
	if killed {
		remainedDamage = dbProgress.CurAccDamage + damage - maxBossHP

		dbProgress.LastWinGuildRaidRow = dbProgress.GuildRaidRow
		dbProgress.GuildRaidRow = cms.GetNextGuildRaid(gGuildRaidPackRow, dbProgress.GuildRaidRow)
		dbProgress.SupportTokenCnt = 0
		dbProgress.CurAccDamage = 0
		dbProgress.WinAccDamage += maxBossHP
		dbProgress.LastWinTime = time.Now()
	} else {
		dbProgress.CurAccDamage += damage
	}

	return killed, remainedDamage
}
*/
