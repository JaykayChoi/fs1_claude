package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/num"
	"fs1/lobbyd/genv"
	"maps"
	"strings"
	"time"
)

type FDBGuildRaidProgress struct {
	GuildId             cms.FGuildId
	WeeklyResetCounter  int32
	GuildRaidRow        *cms.FGuildRaidRow
	SupportTokenCnt     int32
	CurAccDamage        float64
	WinAccDamage        float64
	LastWinGuildRaidRow *cms.FGuildRaidRow
	LastWinTime         time.Time
}

type FDBGuildRaidUserBase struct {
	GuildId              cms.FGuildId
	UserId               cms.FUserId
	WeeklyResetCounter   int32
	AccDamage            float64
	RewardedGuildRaidRow *cms.FGuildRaidRow
}

type FRaidClearRewards struct {
	UnrewardedBossCnt int32
	Rewards           map[cms.FItemNo]int32
}

type FDBGuildRaidUser struct {
	FDBGuildRaidUserBase
	ClearRewards *FRaidClearRewards
}

type FDBGuildRaidClearRewards struct {
	GuildId      cms.FGuildId
	UserId       cms.FUserId
	ClearRewards *FRaidClearRewards
}

func (this *FDBGuildRaidProgress) Refresh() {
	this.SupportTokenCnt = 0
	this.CurAccDamage = 0
	this.WinAccDamage = 0
	this.LastWinGuildRaidRow = nil
	this.LastWinTime = time.Time{}
}

func (this *FDBGuildRaidUser) DeepCopy(src *FDBGuildRaidUser) {
	this.FDBGuildRaidUserBase = src.FDBGuildRaidUserBase // Base는 통째로 복사
	this.ClearRewards = src.ClearRewards.Duplicate()
}

func (this *FDBGuildRaidUser) TryWeeklyReset(wrc int32) {
	if this.WeeklyResetCounter == wrc {
		return
	}
	this.WeeklyResetCounter = wrc
	this.Refresh()
}

func (this *FDBGuildRaidUser) Refresh() {
	this.AccDamage = 0
	this.RewardedGuildRaidRow = nil
}

func (this *FDBGuildRaidUser) ToDBGuildRaidClearRewards() *FDBGuildRaidClearRewards {
	ret := FDBGuildRaidClearRewards{
		GuildId:      this.GuildId,
		UserId:       this.UserId,
		ClearRewards: this.ClearRewards.Duplicate(),
	}

	return &ret
}

func (this *FRaidClearRewards) Duplicate() *FRaidClearRewards {
	ret := &FRaidClearRewards{
		UnrewardedBossCnt: this.UnrewardedBossCnt,
		Rewards:           make(map[cms.FItemNo]int32),
	}
	maps.Copy(ret.Rewards, this.Rewards)

	return ret
}

func NewRaidClearRewards() *FRaidClearRewards {
	return &FRaidClearRewards{
		UnrewardedBossCnt: 0,
		Rewards:           make(map[cms.FItemNo]int32),
	}
}

func LoadGuildRaidSetting(curWeeklyResetCounter int32) (cms.FGuildRaidPackNo, error) {
	const query = `
	SELECT guild_raid_pack_no FROM guild_raid_settings WHERE weekly_reset_counter = ?
	`

	var grpn int

	err := gDbe.QueryRow(query, curWeeklyResetCounter).Scan(&grpn)
	if err != nil {
		if !errors.Is(err, sql.ErrNoRows) {
			return cms.GuildRaidPackNoInvalid, err
		}
		return cms.GuildRaidPackNoInvalid, nil
	}

	return cms.FGuildRaidPackNo(grpn), nil
}

// 이전 주차의 guild_raid 데이터는 보존하지 않기 때문에 모두 삭제하고 새 데이터만 유지
func UpsertGuildRaidSetting(wrc int32, guildRaidPackNo cms.FGuildRaidPackNo) error {
	queryDel := `
		DELETE FROM guild_raid_settings WHERE weekly_reset_counter <= ?;
	`
	queryInsert := `
		INSERT INTO guild_raid_settings (weekly_reset_counter, guild_raid_pack_no) VALUES (?, ?)
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(queryDel, wrc)
	batch.ModifySingle(queryInsert, wrc, guildRaidPackNo)

	return batch.End()
}

func LoadGuildRaidProgress(guildId cms.FGuildId, wrc int32) (*FDBGuildRaidProgress, error) {
	query := `
		SELECT guild_raid_no, support_token_cnt, cur_acc_damage, win_acc_damage, last_win_guild_raid_no, last_win_dt
		FROM guild_raid_progresses
		WHERE guild_id = ? AND weekly_reset_counter = ?
	`

	ret := &FDBGuildRaidProgress{
		GuildId:            guildId,
		WeeklyResetCounter: wrc,
	}

	var grNo, lwRaidNo int
	var dt sql.NullTime

	err := gDbe.QueryRow(query, guildId, wrc).Scan(&grNo, &ret.SupportTokenCnt, &ret.CurAccDamage, &ret.WinAccDamage, &lwRaidNo, &dt)
	if err != nil {
		if !errors.Is(err, sql.ErrNoRows) {
			return nil, err
		}
		return nil, nil
	}

	raidNo := cms.FGuildRaidNo(grNo)
	// invalid 값은 마지막까지 클리어하였음을 나타냄
	if raidNo == cms.GuildRaidNoInvalid {
		ret.GuildRaidRow = nil
	} else {
		guildRaidRow := cms.GuildRaid[raidNo]
		if guildRaidRow == nil {
			return nil, fmt.Errorf("no matching guild raid row: %d", grNo)
		}
		ret.GuildRaidRow = guildRaidRow
	}

	ret.LastWinGuildRaidRow = cms.GuildRaid[cms.FGuildRaidNo(lwRaidNo)]

	if dt.Valid {
		ret.LastWinTime = dbe.ToTime(&dt)
	}

	return ret, nil
}

func InsertGuildRaidProgress(guildId cms.FGuildId, wrc int32, grNo cms.FGuildRaidNo) error {
	// 현재주 포함 4주치만 기록으로 남겨둠
	keepLimit := num.Max(wrc-4, 0)

	const queryDelete = `
		DELETE FROM guild_raid_progresses WHERE guild_id = ? AND weekly_reset_counter < ?;
	`
	const queryInsert = `
		INSERT INTO guild_raid_progresses(guild_id, weekly_reset_counter, guild_raid_no)
		VALUES (?, ?, ?)
	`
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(queryDelete, guildId, keepLimit)
	batch.ModifySingle(queryInsert, guildId, wrc, grNo)

	return batch.End()
}

func LoadGuildRaidUsers(guildId cms.FGuildId) ([]*FDBGuildRaidUser, error) {
	ret := make([]*FDBGuildRaidUser, 0)

	const query = `
	SELECT user_id, weekly_reset_counter, acc_damage, rewarded_guild_raid_no FROM guild_raid_users WHERE guild_id = ?
	`

	rows, err := gDbe.Query(query, guildId)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		dbUser := &FDBGuildRaidUser{
			FDBGuildRaidUserBase: FDBGuildRaidUserBase{
				GuildId: guildId,
			},
			ClearRewards: NewRaidClearRewards(),
		}

		var rewardedNo int32
		err = rows.Scan(&dbUser.UserId, &dbUser.WeeklyResetCounter, &dbUser.AccDamage, &rewardedNo)
		if err != nil {
			return nil, err
		}

		dbUser.RewardedGuildRaidRow = cms.GuildRaid[cms.FGuildRaidNo(rewardedNo)]

		ret = append(ret, dbUser)
	}

	return ret, nil
}

func LoadGuildRaidUserClearRewards(guildId cms.FGuildId, userId cms.FUserId) (*FRaidClearRewards, error) {
	emptyRet := &FRaidClearRewards{
		Rewards: make(map[cms.FItemNo]int32),
	}

	const query = `
	SELECT rewards FROM guild_raid_clear_rewards WHERE guild_id = ? AND user_id = ?
	`

	var jsonStr sql.NullString

	if err := gDbe.QueryRow(query, guildId, userId).Scan(&jsonStr); err != nil {
		return emptyRet, err
	}

	if !jsonStr.Valid {
		return emptyRet, nil
	}

	ret, err := parseClearRewards(jsonStr.String)
	if err != nil {
		return emptyRet, err
	}

	return ret, nil
}

func AdvanceGuildRaidProgress(dbProg *FDBGuildRaidProgress, dbUser *FDBGuildRaidUserBase,
	dbRewards []FDBGuildRaidClearRewards) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	updateGuildRaidProgressBatch(dbProg, batch)
	if err := upsertGuildRaidUserBatch(dbUser, batch); err != nil {
		return err
	}
	for _, rw := range dbRewards {
		if err := upsertGuildRaidUserClearRewardsBatch(rw.GuildId, rw.UserId, rw.ClearRewards, batch); err != nil {
			return err
		}
	}

	return batch.End()
}

func SaveTicketAndReward(userId cms.FUserId, itemDiff *genv.FItemDiff, dbConsume *FConsumeItemTicket) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	if dbConsume != nil {
		consumeItemTicketBatch(userId, dbConsume, batch)
	}

	return batch.End()
}

func FetchClearRewards(guildId cms.FGuildId, userId cms.FUserId, rewardedRaidNo cms.FGuildRaidNo,
	dbRewards *FRaidClearRewards, itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updateRewardedGuildRaidNoBatch(guildId, userId, rewardedRaidNo, batch)
	upsertGuildRaidUserClearRewardsBatch(guildId, userId, dbRewards, batch)

	return batch.End()
}

func UpsertGuildRaidUserWithEmptyClearRewards(dbUserBase *FDBGuildRaidUserBase) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if err := upsertGuildRaidUserBatch(dbUserBase, batch); err != nil {
		return err
	}
	dbRewards := NewRaidClearRewards()
	upsertGuildRaidUserClearRewardsBatch(dbUserBase.GuildId, dbUserBase.UserId, dbRewards, batch)

	return batch.End()
}

func DeleteGuildRaidUserAndRewards(guildId cms.FGuildId, userId cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	deleteGuildRaidUserBatch(guildId, userId, batch)
	deleteGuildRaidClearRewardsBatch(guildId, userId, batch)

	return batch.End()
}

// 기획자용 치트키를 위한 길드 레이드 디비 테이블 리셋 함수
func RefreshGuildRaidForTest(raidNo cms.FGuildRaidNo) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	const queryRefreshRaidProgress = `
	UPDATE guild_raid_progresses
		SET guild_raid_no = ?,
			support_token_cnt = 0,
			cur_acc_damage = 0,
			win_acc_damage = 0,
			last_win_guild_raid_no = 0,
			last_win_dt = NULL,
			updated_dt = CURRENT_TIMESTAMP();
	`
	const queryDelUsers = `
	UPDATE guild_raid_users
		SET acc_damage = 0,
			rewarded_guild_raid_no = 0,
			updated_dt = CURRENT_TIMESTAMP();
	`
	const queryRefreshClearRewards = `
	UPDATE guild_raid_clear_rewards
		SET rewards = JSON_OBJECT(),
			updated_dt = CURRENT_TIMESTAMP();
	`

	batch.Modify(queryRefreshRaidProgress, raidNo)
	batch.Modify(queryDelUsers)
	batch.Modify(queryRefreshClearRewards)

	return batch.End()
}

func updateGuildRaidProgressBatch(record *FDBGuildRaidProgress, batch dbe.IBatch) {
	const queryDamage = `
	UPDATE guild_raid_progresses
		SET cur_acc_damage = ?
	WHERE
		guild_id = ? AND weekly_reset_counter = ?
	`

	const queryWin = `
	UPDATE guild_raid_progresses
		SET guild_raid_no = ?, support_token_cnt = ?, cur_acc_damage = ?, win_acc_damage = ?, last_win_guild_raid_no = ?, last_win_dt = ?
	WHERE guild_id = ? AND weekly_reset_counter = ?
	`

	// 맨 마지막 레이드를 클리언 한 경우 레이드번호로 invalid값을 넣어둔다.
	raidNo := cms.GuildRaidNoInvalid
	if record.GuildRaidRow != nil {
		raidNo = record.GuildRaidRow.No
	}
	lastWinRaidNo := cms.GuildRaidNoInvalid
	if record.LastWinGuildRaidRow != nil {
		lastWinRaidNo = record.LastWinGuildRaidRow.No
	}

	if record.LastWinTime.IsZero() {
		batch.ModifyN(1,
			queryDamage,
			record.CurAccDamage,
			record.GuildId,
			record.WeeklyResetCounter,
		)
	} else {
		batch.ModifyN(1,
			queryWin,
			raidNo,
			record.SupportTokenCnt,
			record.CurAccDamage,
			record.WinAccDamage,
			lastWinRaidNo,
			record.LastWinTime,
			record.GuildId,
			record.WeeklyResetCounter,
		)
	}
}

func deleteGuildRaidUserBatch(guildId cms.FGuildId, userId cms.FUserId, batch dbe.IBatch) {
	const query = `
	DELETE FROM guild_raid_users WHERE guild_id = ? AND user_id = ?
	`
	batch.ModifySingle(query, guildId, userId)
}

func upsertGuildRaidUserBatch(ru *FDBGuildRaidUserBase, batch dbe.IBatch) error {
	if ru.GuildId == cms.GuildIdInvalid {
		return fmt.Errorf("invalid guild id")
	}
	if ru.UserId == cms.UserIdInvalid {
		return fmt.Errorf("invalid userId")
	}
	if ru.WeeklyResetCounter == 0 {
		return fmt.Errorf("invalid weekly reset counter")
	}

	const query = `
	INSERT INTO guild_raid_users
		(guild_id, user_id, weekly_reset_counter, acc_damage, rewarded_guild_raid_no, updated_dt)
	VALUES
		(?, ?, ?, ?, ?, CURRENT_TIMESTAMP())
	ON DUPLICATE KEY UPDATE
		weekly_reset_counter = VALUES(weekly_reset_counter),
		acc_damage = VALUES(acc_damage),
		rewarded_guild_raid_no = VALUES(rewarded_guild_raid_no),
		updated_dt = CURRENT_TIMESTAMP()
	`

	rwRaidNo := cms.GuildRaidNoInvalid
	if ru.RewardedGuildRaidRow != nil {
		rwRaidNo = ru.RewardedGuildRaidRow.No
	}

	batch.ModifyN(1, query,
		ru.GuildId,
		ru.UserId,
		ru.WeeklyResetCounter,
		ru.AccDamage,
		rwRaidNo,
	)

	return nil
}

func updateRewardedGuildRaidNoBatch(guildId cms.FGuildId, userId cms.FUserId, rewardedGuildRaidNo cms.FGuildRaidNo, batch dbe.IBatch) error {
	const query = `
	UPDATE guild_raid_users
	SET rewarded_guild_raid_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE guild_id = ? AND user_id = ?
	`

	batch.ModifySingle(query,
		rewardedGuildRaidNo,
		guildId,
		userId,
	)

	return nil
}

func deleteGuildRaidClearRewardsBatch(guildId cms.FGuildId, userId cms.FUserId, batch dbe.IBatch) {
	const query = `
	DELETE FROM guild_raid_clear_rewards WHERE guild_id = ? AND user_id = ?
	`
	batch.ModifySingle(query, guildId, userId)
}

func upsertGuildRaidUserClearRewardsBatch(guidId cms.FGuildId, userId cms.FUserId, clearRewards *FRaidClearRewards, batch dbe.IBatch) error {
	const query = `
	INSERT INTO guild_raid_clear_rewards
		(guild_id, user_id, rewards, updated_dt)
	VALUES
		(?, ?, ?, CURRENT_TIMESTAMP())
	ON DUPLICATE KEY UPDATE
		rewards = VALUES(rewards),
		updated_dt = CURRENT_TIMESTAMP()
	`

	clearRwJson, err := encodeClearRewards(clearRewards)
	if err != nil {
		return err
	}

	batch.ModifyN(1, query,
		guidId,
		userId,
		clearRwJson,
	)

	return nil
}

func encodeClearRewards(clearRewards *FRaidClearRewards) ([]byte, error) {
	if clearRewards == nil {
		return nil, fmt.Errorf("clearRewards is nil")
	}

	return json.Marshal(clearRewards)
}

func parseClearRewards(jsonStr string) (*FRaidClearRewards, error) {
	ret := NewRaidClearRewards()

	// 0단계: 빈 JSON 처리
	trimmed := strings.TrimSpace(jsonStr)
	if trimmed == "" || trimmed == "{}" {
		return ret, nil
	}

	// 1차 시도: 정상적인 구조체 언마샬
	var rawMap map[string]json.RawMessage
	if err := json.Unmarshal([]byte(jsonStr), &rawMap); err != nil {
		return nil, fmt.Errorf("invalid JSON format: %w", err)
	}
	_, hasCnt := rawMap["UnrewardedBossCnt"]
	_, hasRewards := rawMap["Rewards"]
	if hasCnt && hasRewards {
		// 1차 시도: 정상 구조체 포맷
		if err := json.Unmarshal([]byte(jsonStr), ret); err != nil {
			return nil, fmt.Errorf("failed to parse structured format: %w", err)
		}
		return ret, nil
	}

	// 2차 시도: map[cms.FItemNo]int32 으로 언마샬한 후 수동 변환
	var fallbackMap map[cms.FItemNo]int32
	if err := json.Unmarshal([]byte(jsonStr), &fallbackMap); err != nil {
		return nil, err // 완전히 실패한 경우
	}

	// 이전 포멧 데이터의 경우 보스카운트를 -1로 하고 이후 단계에서 차선의 값을 계산하여 채워넣는다.
	ret.UnrewardedBossCnt = -1
	ret.Rewards = fallbackMap
	return ret, nil
}
*/
