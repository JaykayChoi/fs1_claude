package wdb

import (
	"fs1/cms"
	"fs1/common/dbe"
	"time"
)

// const (
// 	AdvScoreTimestampBits          = 26 // 1 minute precision, 127.6 years
// 	AdvScoreStageBits              = 13
// 	AdvScoreDifficultyBits         = 14
// 	AdvScoreStageShift             = AdvScoreTimestampBits
// 	AdvScoreDifficultyShift        = AdvScoreTimestampBits + AdvScoreStageBits
// 	AdvScoreMaxTimestamp    uint64 = (1 << AdvScoreTimestampBits) - 1
// 	AdvScoreMaxStage        uint64 = (1 << AdvScoreStageBits) - 1
// 	AdvScoreMaxDifficulty   uint64 = (1 << AdvScoreDifficultyBits) - 1
// )

// type IPlayerRank interface {
// 	PlayerRank() *FBasePlayerRank
// 	Init(*FBasePlayerRank)
// 	LogKeysAndValues() []any
// }

// type IClusterRank interface {
// 	ClusterRank() *FBaseClusterRank
// 	LogKeysAndValues() []any
// 	RedisKey() string
// 	ParseRedisFields(fieldVals []string) error
// 	GetUserIdsToReward() []cms.FUserId
// }

type FServer struct {
	ServerId   cms.FServerId
	ClusterId  cms.FClusterId
	Population int
	CreatedDt  time.Time
}

// type FBasePlayerRank struct {
// 	UserId   cms.FUserId
// 	Nickname string
// 	Lv       int
// 	Rank     int
// 	Score    float64
// 	WinTime  time.Time
// }

// type FPlayerStageRank struct {
// 	*FBasePlayerRank
// 	Uint64Score uint64
// 	Difficulty  int
// 	Stage       cms.FAdvStageNo
// }

// type FPlayerRank struct {
// 	*FBasePlayerRank
// }

// type FBaseClusterRank struct {
// 	Uint32Id uint32
// 	Rank     int
// 	Score    float64
// }

// type FClusterRank struct {
// 	*FBaseClusterRank

// 	UserId             cms.FUserId
// 	ServerId           cms.FServerId
// 	GuildId            cms.FGuildId
// 	Nickname           string
// 	ChatProfileImageNo cms.FChatProfileImageNo
// 	CombatPower        float64
// 	WinTime            time.Time

// 	// not in redis, filled by ParseRedisFields()
// 	GuildName     string
// 	GuildEmblemNo cms.FGuildEmblemNo
// }

// type FGuildRank struct {
// 	*FBaseClusterRank

// 	GuildId  cms.FGuildId
// 	ServerId cms.FServerId
// 	Name     string
// 	EmblemNo cms.FGuildEmblemNo
// 	WinTime  time.Time
// }

// type FRegisterRanking struct {
// 	UserId          cms.FUserId
// 	ServerId        cms.FServerId
// 	ServerFlag      int8
// 	AdvResetCounter int
// }

// type FRankCandi struct {
// 	ServerId cms.FServerId
// 	RecentRc int
// }

// type FRegisterArena struct {
// 	UserId          cms.FUserId
// 	ServerFlag      int8
// 	GirlCombatPower float64
// 	LordCombatPower float64
// }

// type FRewardTopRanker struct {
// 	UserId       cms.FUserId
// 	PackNo       cms.FRankingPackNo
// 	ResetCounter int
// 	RewardNo     cms.FRankingRewardNo
// }

// type FRewardBottomRankers struct {
// 	ServerId     cms.FServerId
// 	PackNo       cms.FRankingPackNo
// 	ResetCounter int
// 	RewardNo     cms.FRankingRewardNo
// }

// type fAdvScoreConverter struct {
// 	epoch int64
// }

// type FLookupCtx struct {
// 	UserId   cms.FUserId
// 	Items    FItemArr
// 	ItemRows []*cms.FItemRow
// }

// type FBattlefieldSpot struct {
// 	ClusterId          cms.FClusterId
// 	BattlefieldZoneNo  cms.FBattlefieldZoneNo
// 	SpotIndex          int
// 	UserId             cms.FUserId
// 	MateNo             cms.FMateNo
// 	PlaceDt            time.Time
// 	ChatProfileImageNo cms.FChatProfileImageNo
// 	GirlCombatPower    float64
// 	LordCombatPower    float64
// 	UserName           string
// 	GuildName          string
// }

// type FBattlefieldResult struct {
// 	ClusterId           cms.FClusterId
// 	UserId              cms.FUserId
// 	MateNo              cms.FMateNo
// 	BattlefieldZoneNo   cms.FBattlefieldZoneNo
// 	ResetCounter        int
// 	DurationMin         int
// 	RewardedDurationMin int
// }

// var GLookupBasicFields = [...]string{
// 	"nickname",
// 	"server_id",
// 	"server_flag",
// 	"lv",
// 	"girl_combat_power",
// 	"lord_combat_power",
// 	"chat_profile_image_no",
// 	"guild_id",
// 	"last_logout_dt",
// }

// var gAdvScoreConverter *fAdvScoreConverter
// var gQueryGetAdvRankings string
// var gQueryLookupBasic string

func GetServers() ([]*FServer, error) {
	const query = `
	SELECT server_id, cluster_id, population, created_dt FROM servers ORDER BY server_id ASC
	`
	rows, err := gDbe.Query(query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	servers := make([]*FServer, 0)
	for rows.Next() {
		server := &FServer{}
		err = rows.Scan(&server.ServerId, &server.ClusterId, &server.Population, &server.CreatedDt)
		if err != nil {
			return nil, err
		}
		servers = append(servers, server)
	}

	return servers, rows.Err()
}

func CreateServer(server *FServer) error {
	batch := gDbe.NewImmedate()

	createServerBatch(server, batch)

	return batch.End()
}

func UpdateServerPopulation(server *FServer) error {
	const query = `
	UPDATE servers SET population = ?, updated_dt = CURRENT_TIMESTAMP() WHERE server_id = ?
	`
	return gDbe.ModifySingle(query, server.Population, server.ServerId)
}

// func GetServerCreatedDt(serverId cms.FServerId) (time.Time, error) {
// 	const query = `
// 	SELECT created_dt FROM servers WHERE server_id = ?
// 	`
// 	var createdDt time.Time
// 	err := gDbe.QueryRow(query, serverId).Scan(&createdDt)
// 	if err != nil {
// 		if errors.Is(err, sql.ErrNoRows) {
// 			return time.Time{}, fmt.Errorf("server %d not found", serverId)
// 		}
// 		return time.Time{}, fmt.Errorf("error getting server created date: %w", err)
// 	}
// 	return createdDt, nil
// }

// func InsertIgnoreDgAntRankingReward(userId cms.FUserId, packNo cms.FDgAntPackNo) {
// 	switch packNo {
// 	case cms.FreyjaMAntPackNo:
// 		InsertIgnoreRankingReward(userId, cms.RankingPackRowsByType[cms.RankingTypeAntMagic].No)
// 	case cms.FreyjaPAntPackNo:
// 		InsertIgnoreRankingReward(userId, cms.RankingPackRowsByType[cms.RankingTypeAntPhysical].No)
// 	case cms.ReyjaAntPackNo:
// 		InsertIgnoreRankingReward(userId, cms.RankingPackRowsByType[cms.RankingTypeGuildReyja].No)
// 		InsertIgnoreRankingReward(userId, cms.RankingPackRowsByType[cms.RankingTypeGuildMemberReyja].No)
// 	}
// }

// func InsertIgnoreRankingReward(userId cms.FUserId, packNo cms.FRankingPackNo) {
// 	// 점수가 갱신될 때 마다 호출되기 때문에
// 	const query = `
// 	INSERT IGNORE INTO ranking_rewards (user_id, pack_no)
// 	VALUES (?, ?)
// 	`
// 	gDbe.Modify(query, userId, packNo)
// }

// func RegisterRankCandi(userId cms.FUserId, rankingPackNo cms.FRankingPackNo,
// 	dbCandi *FRankCandi) error {

// 	batch := gDbe.NewImmedate()

// 	registerRankCandiBatch(userId, dbCandi.ServerId, rankingPackNo, dbCandi.RecentRc, batch)

// 	return batch.End()
// }

// func MailRankingReward(userId cms.FUserId, reward *genv.FRankingReward,
// 	mail *FMailToSave) error {

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	sendMailBatch(userId, mail, batch)

// 	const query = `
// 	UPDATE ranking_rewards SET is_mailed = 1, mailed_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ? AND pack_no = ?
// 	`

// 	batch.ModifySingle(query, userId, reward.PackRow.No)

// 	return batch.End()
// }

// func GetAdvTopRanking(serverId cms.FServerId) ([]*FPlayerStageRank, error) {
// 	rows, err := gDbe.Query(gQueryGetAdvRankings, serverId)
// 	if err != nil {
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	advRankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeStage]
// 	ranking := make([]*FPlayerStageRank, 0, advRankingPackRow.MaxTopRankersCount)

// 	for rows.Next() {
// 		var id int
// 		rank := &FPlayerStageRank{}
// 		err = rows.Scan(&id, &rank.Nickname, &rank.Lv, &rank.WinTime, &rank.Uint64Score, &rank.Rank)
// 		if err != nil {
// 			return nil, err
// 		}
// 		rank.UserId = cms.FUserId(id)
// 		rank.Difficulty, rank.Stage = ConvertFromAdvScore(rank.Uint64Score)
// 		ranking = append(ranking, rank)
// 	}

// 	return ranking, rows.Err()
// }

// // only for benchmark
// func GetAdvRank(userId cms.FUserId) (*FPlayerStageRank, error) {
// 	const query string = `
// 	SELECT n.nickname, h.lv, a.highest_stage_dt, a.highest_score,
// 		(SELECT COUNT(*)+1 FROM adventures a2
// 		 WHERE (a2.highest_score > a.highest_score) OR
// 		 			 (a2.highest_score = a.highest_score AND a2.highest_stage_dt < a.highest_stage_dt)
// 		) AS ranking
// 	FROM adventures a, nicknames n, heroes h
// 	WHERE a.user_id = ? AND a.user_id = n.user_id AND a.user_id = h.user_id
// 	`

// 	rank := &FPlayerStageRank{
// 		FBasePlayerRank: &FBasePlayerRank{UserId: userId},
// 	}
// 	err := gDbe.QueryRow(query, userId).Scan(&rank.Nickname, &rank.Lv, &rank.WinTime,
// 		&rank.Uint64Score, &rank.Rank)
// 	if err != nil {
// 		return nil, err
// 	}

// 	rank.Difficulty, rank.Stage = ConvertFromAdvScore(rank.Uint64Score)
// 	return rank, nil
// }

// func RewardTopRanker(rank *FRewardTopRanker) error {
// 	// comment on WHERE clause:
// 	// if the player's previous reward isn't mailed, he misses the reward
// 	// this call can be duplicated, so reward_rc is checked to avoid double rewarding
// 	const query = `
// 	UPDATE ranking_rewards
// 	SET reward_rc = ?, reward_no = ?, rewarded_dt = CURRENT_TIMESTAMP(), is_mailed = 0
// 	WHERE user_id = ? AND pack_no = ? AND
// 		(reward_no = 0 OR is_mailed = 1) AND
// 		reward_rc < ?
// 	`

// 	_, err := gDbe.Modify(query, rank.ResetCounter, rank.RewardNo,
// 		rank.UserId, rank.PackNo, rank.ResetCounter)
// 	return err
// }

// func RewardBottomRankers(rank *FRewardBottomRankers) (int64, error) {
// 	const query = `
// 	UPDATE ranking_rewards r
// 	JOIN rank_candidates a
// 		ON r.user_id      = a.user_id
// 	 AND r.pack_no         = a.ranking_pack_no
// 	SET
// 		r.reward_rc     = ?,
// 		r.reward_no     = ?,
// 		r.rewarded_dt   = CURRENT_TIMESTAMP(),
// 		r.is_mailed     = 0
// 	WHERE
// 		a.server_id         = ?               AND
// 		a.ranking_pack_no   = ?               AND
// 		(a.recent_rc <= ? OR a.prev_rc <= ?)  AND
// 		(r.reward_no = 0 OR r.is_mailed = 1)  AND
// 		r.reward_rc < ?
// 	`
// 	return gDbe.Modify(
// 		query,
// 		rank.ResetCounter,
// 		rank.RewardNo,
// 		rank.ServerId,
// 		rank.PackNo,
// 		rank.ResetCounter,
// 		rank.ResetCounter,
// 		rank.ResetCounter,
// 	)
// }

// func RemoveRankCandidates(serverId cms.FServerId, rankingPackNo cms.FRankingPackNo,
// 	resetCounter int) error {

// 	const query = `
// 	DELETE FROM rank_candidates
// 	WHERE server_id = ? AND ranking_pack_no = ? AND recent_rc <= ?
// 	`

// 	_, err := gDbe.Modify(query, serverId, rankingPackNo, resetCounter)
// 	return err
// }

// // redis recovery functions

// func LookupBasic(userId cms.FUserId) (*co.FLookupBasic, error) {
// 	player := &co.FLookupBasic{}

// 	var logoutTime sql.NullTime

// 	err := gDbe.QueryRow(gQueryLookupBasic, userId).Scan(&player.Nickname,
// 		&player.ServerId, &player.ServerFlag, &player.Lv,
// 		&player.GirlCombatPower, &player.LordCombatPower,
// 		&player.ChatProfileImageNo, &player.GuildId, &logoutTime)
// 	if err != nil {
// 		return nil, err
// 	}

// 	if logoutTime.Valid {
// 		player.LastLogoutUs = cms.FI64Id(logoutTime.Time.Unix())
// 	} else {
// 		player.LastLogoutUs = cms.FI64Id(cms.DateTimeZeroUs)
// 	}

// 	return player, nil
// }

// func LookupPreset(ctx *FLookupCtx, preset *co.FLookupPreset) error {
// 	myCp, err := GetCombatPreset(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	cpContents, err := getHeroCpContents(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	preset.CombatPresets = genv.ToProtoCombatPresets(myCp)
// 	preset.CpContents = cpContents

// 	return nil
// }

// func LookupTalent(ctx *FLookupCtx, talent *co.FLookupTalent) error {
// 	tp, err := getTalentPresetsToLookup(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}
// 	talent.TalentPresets = genv.ToProtoTalentPresets(tp)

// 	const query string = `
// 	SELECT dark_lv FROM heroes WHERE user_id = ?
// 	`
// 	err = gDbe.QueryRow(query, ctx.UserId).Scan(&talent.DarkLv)
// 	if err != nil {
// 		return err
// 	}

// 	return nil
// }

// func LookupMastery(ctx *FLookupCtx, mastery *co.FLookupMastery) error {
// 	weaponMastery, err := GetWeaponMastery(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	mastery.WmSlots = genv.ToProtoWeaponMastery(weaponMastery)

// 	lumi, err := GetLumi(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	mastery.LumiPresets = lumi.Presets[:]

// 	trainings, err := LoadHuntTrainings(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	mastery.HuntTraining = trainings.ToProto()

// 	itemNos, err := LoadDpTransformedItems(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	mastery.DpTransformedItems = itemNos

// 	collection, err := GetCollection(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	mastery.Collection = container.MapToSlice(collection.Entries)

// 	return nil
// }

// func LookupEquip(ctx *FLookupCtx, equip *co.FLookupEquip) error {
// 	equipNos := [cms.EquipSlotTypeMax]cms.FEquipNo{}
// 	err := GetEquip(ctx.UserId, &equipNos)
// 	if err != nil {
// 		return err
// 	}

// 	equipItems, err := filterLookupItems(ctx, func(row *cms.FItemRow) bool {
// 		return row.EquipNoRow != nil
// 	})
// 	if err != nil {
// 		return err
// 	}

// 	equip.Slots = genv.ToProtoEquip(genv.ToEquip(&equipNos))
// 	equip.Items = equipItems

// 	return nil
// }

// func LookupSkill(ctx *FLookupCtx, skill *co.FLookupSkill) error {
// 	skillPresets, err := GetSkills(ctx.UserId)
// 	if err != nil {
// 		if errors.Is(err, sql.ErrNoRows) {
// 			skillPresets = genv.NewSkillPresets()
// 		} else {
// 			return err
// 		}
// 	}

// 	skillItems, err := filterLookupItems(ctx, func(row *cms.FItemRow) bool {
// 		return row.SkillItemNoRow != nil
// 	})
// 	if err != nil {
// 		return err
// 	}

// 	skill.Presets = genv.ToProtoSkillPresets(*skillPresets)
// 	skill.Items = skillItems

// 	return nil
// }

// func LookupJob(ctx *FLookupCtx, job *co.FLookupJob) error {
// 	const query string = `
// 	SELECT girl_job_no, lord_job_no FROM jobs WHERE user_id = ?
// 	`

// 	err := gDbe.QueryRow(query, ctx.UserId).Scan(&job.GirlJobNo, &job.LordJobNo)

// 	if err != nil {
// 		return err
// 	}

// 	awak, err := GetJobAwak(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}
// 	if err := genv.InitJobAwakFromDb(awak); err != nil {
// 		return err
// 	}

// 	job.AwakEntries = genv.ToProtoAwakEntries(awak)
// 	job.AwakAttrGroups = genv.ToProtoAwakGroups(awak.Groups)

// 	return nil
// }

// func LookupMate(ctx *FLookupCtx, mate *co.FLookupMate) error {
// 	mateReg, err := GetMateReg(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	viewMates := make([]co.FViewMate, 0)
// 	skillItems := make([]co.FLvItem, 0)

// 	if err := visitLookupItems(ctx, func(item *FItem, row *cms.FItemRow) {
// 		if row.MateSkillNoRow != nil {
// 			skillItems = append(skillItems, newLvItem(item))
// 			return
// 		}
// 		if row.MateNoRow != nil {
// 			viewMate := genv.NewViewMate(item.No, item.Lv, row)
// 			viewMates = append(viewMates, *viewMate)
// 		}
// 	}); err != nil {
// 		return err
// 	}

// 	if err := loadMatesToLookup(ctx.UserId, viewMates); err != nil {
// 		return err
// 	}

// 	mate.Lv = mateReg.LvRow.Lv
// 	mate.DuelLv = int32(mateReg.DuelLv)
// 	mate.Presets = genv.ToProtoMatePresets(mateReg.Presets[:])
// 	mate.Mates = viewMates
// 	mate.Skills = skillItems

// 	return nil
// }

// func LookupDg(ctx *FLookupCtx, dg *co.FLookupDg) error {
// 	trainings, err := LoadDgTrainings(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	facilities, err := LoadDgFacilities(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	shelter, err := GetDgShelter(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	dg.Trainings = genv.ToProtoTrainings(trainings)
// 	dg.Facilities = genv.ToProtoFacilities(facilities)
// 	dg.Shelter = shelter.ToProto()

// 	return nil
// }

// func LookupMaseki(ctx *FLookupCtx, maseki *co.FLookupMaseki) error {
// 	myMa, err := GetMasekiAlchemy(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	presets, err := GetMasekiPresets(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	itemMap := make(map[cms.FItemId]*co.FOptItem)

// 	if err := visitLookupItems(ctx, func(item *FItem, row *cms.FItemRow) {
// 		if row.MasekiNoRow == nil {
// 			return
// 		}
// 		itemMap[item.Id] = &co.FOptItem{No: row.No, Opt: item.Opt}
// 	}); err != nil {
// 		return err
// 	}

// 	maseki.AlchemyGrade = int32(myMa.Grade)
// 	maseki.AlchemyLv = int32(myMa.Lv)
// 	maseki.AlchemyStep = int32(myMa.Step)

// 	maseki.Presets = make([]co.FViewMasekiPreset, len(presets.Presets))
// 	for i := range presets.Presets {
// 		src := &presets.Presets[i]
// 		dst := &maseki.Presets[i]
// 		dst.Preset = src.Preset
// 		dst.Name = src.Name
// 		dst.Slots = make([]co.FOptItem, len(src.Slots))
// 		for j := range src.Slots {
// 			if src.Slots[j].IsInvalid() {
// 				continue
// 			}
// 			item := itemMap[src.Slots[j]]
// 			if item == nil {
// 				continue
// 			}
// 			dst.Slots[j] = *item
// 		}
// 	}

// 	return nil
// }

// func ClusterToStageRank(v1 *FClusterRank) *FPlayerStageRank {
// 	uint64Score := uint64(v1.Score)
// 	difficulty, stage := ConvertFromAdvScore(uint64Score)

// 	return &FPlayerStageRank{
// 		FBasePlayerRank: &FBasePlayerRank{
// 			UserId:   v1.UserId,
// 			Nickname: v1.Nickname,
// 			Rank:     v1.Rank,
// 			Score:    v1.Score,
// 			WinTime:  v1.WinTime,
// 		},

// 		Uint64Score: uint64Score,
// 		Difficulty:  difficulty,
// 		Stage:       stage,
// 	}
// }

// func (this *FPlayerStageRank) PlayerRank() *FBasePlayerRank {
// 	return this.FBasePlayerRank
// }

// func (this *FPlayerStageRank) Init(rank *FBasePlayerRank) {
// 	this.FBasePlayerRank = rank
// 	this.Uint64Score = uint64(rank.Score)
// 	this.Difficulty, this.Stage = ConvertFromAdvScore(this.Uint64Score)
// }

// func (this *FPlayerStageRank) LogKeysAndValues() []any {
// 	return []any{
// 		"Difficuly", this.Difficulty,
// 		"Stage", this.Stage,
// 	}
// }

// func (this *FPlayerRank) PlayerRank() *FBasePlayerRank {
// 	return this.FBasePlayerRank
// }

// func (this *FPlayerRank) Init(rank *FBasePlayerRank) {
// 	this.FBasePlayerRank = rank
// }

// func (this *FPlayerRank) LogKeysAndValues() []any {
// 	return []any{
// 		"Score", num.FormatLargeFloat64(this.Score),
// 	}
// }

// func (this *FGuildRank) ClusterRank() *FBaseClusterRank {
// 	return this.FBaseClusterRank
// }

// func (this *FGuildRank) LogKeysAndValues() []any {
// 	return []any{
// 		"Score", num.FormatLargeFloat64(this.Score),
// 	}
// }

// func (this *FGuildRank) RedisKey() string {
// 	return fmt.Sprintf("guild:%d", this.GuildId)
// }

// func (this *FGuildRank) ParseRedisFields(fieldVals []string) error {
// 	if len(fieldVals) < 1 {
// 		return fmt.Errorf("not enough fields to parse guild: %d", len(fieldVals))
// 	}

// 	if umVal, err := strconv.ParseInt(fieldVals[0], 10, 64); err != nil {
// 		return fmt.Errorf("um val to int64: %v", err)
// 	} else {
// 		this.WinTime = time.UnixMilli(umVal)
// 	}

// 	return nil
// }

// func (this *FGuildRank) GetUserIdsToReward() []cms.FUserId {
// 	return genv.GGetGuildMemberUserIds(this.GuildId)
// }

// func (this *FClusterRank) ClusterRank() *FBaseClusterRank {
// 	return this.FBaseClusterRank
// }

// func (this *FClusterRank) LogKeysAndValues() []any {
// 	return []any{
// 		"Score", num.FormatLargeFloat64(this.Score),
// 	}
// }

// func (this *FClusterRank) RedisKey() string {
// 	return fmt.Sprintf("hero:%d", this.UserId)
// }

// func (this *FClusterRank) ParseRedisFields(fieldVals []string) error {
// 	fieldIndex := 0
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no server id field")
// 	}
// 	if val, err := strconv.ParseInt(fieldVals[0], 10, 64); err != nil {
// 		return fmt.Errorf("um val to int64: %v", err)
// 	} else {
// 		this.ServerId = cms.FServerId(val)
// 	}

// 	fieldIndex++
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no guild id field")
// 	}
// 	if val, err := strconv.ParseInt(fieldVals[fieldIndex], 10, 64); err != nil {
// 		return fmt.Errorf("guild id to int64: %v", err)
// 	} else {
// 		this.GuildId = cms.FGuildId(val)
// 	}

// 	if !this.GuildId.IsInvalid() {
// 		guildFields := genv.GGetRankGuildFields(this.GuildId)
// 		if guildFields == nil {
// 			this.GuildId = cms.GuildIdInvalid
// 		} else {
// 			this.GuildName = guildFields.GuildName
// 			this.GuildEmblemNo = guildFields.GuildEmblemNo
// 		}
// 	}

// 	fieldIndex++
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no nickname field")
// 	}
// 	if len(fieldVals[fieldIndex]) == 0 {
// 		return fmt.Errorf("nickname is empty")
// 	} else {
// 		this.Nickname = fieldVals[fieldIndex]
// 	}

// 	fieldIndex++
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no chat profile image no field")
// 	}
// 	if len(fieldVals[fieldIndex]) != 0 {
// 		if val, err := strconv.ParseInt(fieldVals[fieldIndex], 10, 64); err != nil {
// 			return fmt.Errorf("chat profile image no to int64: %v", err)
// 		} else {
// 			this.ChatProfileImageNo = cms.FChatProfileImageNo(val)
// 		}
// 	}

// 	fieldIndex++
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no combat power field")
// 	}
// 	if val, err := strconv.ParseFloat(fieldVals[fieldIndex], 64); err != nil {
// 		return fmt.Errorf("combat power to float64: %v", err)
// 	} else {
// 		this.CombatPower = val
// 	}

// 	fieldIndex++
// 	if len(fieldVals) <= fieldIndex {
// 		return fmt.Errorf("no win time field")
// 	}
// 	if val, err := strconv.ParseInt(fieldVals[fieldIndex], 10, 64); err != nil {
// 		return fmt.Errorf("um val to int64: %v", err)
// 	} else {
// 		this.WinTime = time.UnixMilli(val)
// 	}

// 	return nil
// }

// func (this *FClusterRank) GetUserIdsToReward() []cms.FUserId {
// 	return []cms.FUserId{this.UserId}
// }

// // for testing to access
// func ConvertToAdvScore(difficulty int, stage cms.FAdvStageNo) uint64 {
// 	return gAdvScoreConverter.ToScore(difficulty, stage)
// }

// func ConvertFromAdvScore(score uint64) (int, cms.FAdvStageNo) {
// 	return gAdvScoreConverter.FromScore(score)
// }

// func (this *fAdvScoreConverter) ToScore(difficulty int, stage cms.FAdvStageNo) uint64 {
// 	timestamp := uint64(time.Now().Unix()-this.epoch) / 60 // 1 minute precision
// 	timestamp = AdvScoreMaxTimestamp - (timestamp & AdvScoreMaxTimestamp)
// 	score := uint64(difficulty)<<AdvScoreDifficultyShift | uint64(stage)<<AdvScoreStageShift
// 	score = score | timestamp
// 	return score
// }

// func (this *fAdvScoreConverter) FromScore(score uint64) (int, cms.FAdvStageNo) {
// 	difficulty := int(score >> AdvScoreDifficultyShift)
// 	stage := cms.FAdvStageNo((score >> AdvScoreStageShift) & AdvScoreMaxStage)
// 	return difficulty, stage
// }

// func newAdvScoreConverter() *fAdvScoreConverter {
// 	gen := &fAdvScoreConverter{}
// 	epochTime := time.Date(sqflake.SqEpochYear, sqflake.SqEpochMonth, sqflake.SqEpochDay,
// 		int(sqflake.SqEpochHour), 0, 0, 0, time.UTC)
// 	gen.epoch = epochTime.Unix()
// 	return gen
// }

// func initSocialQueries() {
// 	const fmtGetAdvRankings string = `
// 	SELECT
// 		a.user_id,
// 		n.nickname,
// 		h.lv,
// 		a.highest_stage_dt,
// 		a.highest_score,
// 		RANK() OVER (ORDER BY a.highest_score DESC, a.highest_stage_dt ASC) AS ranking
// 	FROM
// 		adventures a
// 	JOIN nicknames n ON a.user_id = n.user_id
// 	JOIN heroes h ON a.user_id = h.user_id
// 	JOIN users u ON a.user_id = u.user_id
// 	WHERE
// 		u.server_id = ?
// 		AND u.server_flag & 1 = 1
// 		AND a.highest_score != 0
// 	ORDER BY
// 		ranking ASC
// 	LIMIT %d
// 	`
// 	advRankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeStage]
// 	gQueryGetAdvRankings = fmt.Sprintf(fmtGetAdvRankings, advRankingPackRow.MaxTopRankersCount)
// 	gAdvScoreConverter = newAdvScoreConverter()

// 	const queryLookupHeroFmt string = `
// 	SELECT %s
// 	FROM heroes h, nicknames n, users u
// 	WHERE h.user_id = ? and h.user_id = n.user_id and u.user_id = h.user_id
// 	`

// 	lookupFields := strings.Join(GLookupBasicFields[:], ", ")
// 	gQueryLookupBasic = fmt.Sprintf(queryLookupHeroFmt, lookupFields)
// }

func createServerBatch(server *FServer, batch dbe.IBatch) {
	const query = `
	INSERT INTO servers(server_id, cluster_id, population) VALUES(?, ?, ?)
	`

	batch.ModifySingle(query, server.ServerId, server.ClusterId, server.Population)
}

// func getRankCandiToCheckIn(serverId cms.FServerId, userId cms.FUserId,
// 	myCheckIn *genv.FCheckIn) error {

// 	const query = `
// 	SELECT ranking_pack_no, recent_rc, prev_rc FROM rank_candidates
// 	WHERE server_id = ? AND ranking_pack_no IN (?, ?) AND user_id = ?
// 	`

// 	heroAdvRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeStage].No
// 	mateAdvRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeMateStage].No

// 	rows, err := gDbe.Query(query, serverId, heroAdvRankingPackNo, mateAdvRankingPackNo, userId)
// 	if err != nil {
// 		return err
// 	}
// 	defer rows.Close()

// 	for rows.Next() {
// 		var rpn, rrc, prc int
// 		err = rows.Scan(&rpn, &rrc, &prc)
// 		if err != nil {
// 			return err
// 		}

// 		no := cms.FRankingPackNo(rpn)
// 		var dst *genv.FRankCandi
// 		switch no {
// 		case heroAdvRankingPackNo:
// 			dst = &myCheckIn.Ranking.AdvRankCandi
// 		case mateAdvRankingPackNo:
// 			dst = &myCheckIn.Ranking.MateAdvRankCandi
// 		default:
// 			continue
// 		}

// 		dst.RecentRc = rrc
// 		dst.PrevRc = prc
// 	}

// 	// zero value ok when no row
// 	return nil
// }

// func getRankingRewardsToCheckIn(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
// 	const query = `
// 	SELECT pack_no, reward_rc, reward_no, rewarded_dt, is_mailed
// 	FROM ranking_rewards
// 	WHERE user_id = ?
// 	`

// 	rows, err := gDbe.Query(query, userId)
// 	if err != nil {
// 		return err
// 	}
// 	defer rows.Close()

// 	for rows.Next() {
// 		var pn, rc, rn int
// 		var rt time.Time
// 		var im bool
// 		err = rows.Scan(&pn, &rc, &rn, &rt, &im)
// 		if err != nil {
// 			return err
// 		}

// 		no := cms.FRankingPackNo(pn)
// 		packRow := cms.RankingPack[no]
// 		if packRow == nil {
// 			return fmt.Errorf("ranking_rewards table has invalid RankingPackNo: %d", no)
// 		}

// 		var rewardRow *cms.FRankingRewardRow
// 		rno := cms.FRankingRewardNo(rn)
// 		if !rno.IsInvalid() {
// 			rewardRow = cms.RankingReward[rno]
// 			if rewardRow == nil {
// 				return fmt.Errorf("ranking_rewards table has invalid RankingRewardNo: %d", rno)
// 			}
// 		}

// 		reward := &genv.FRankingReward{
// 			PackRow:      packRow,
// 			RewardRc:     rc,
// 			RewardRow:    rewardRow,
// 			RewardedTime: rt,
// 			IsMailed:     im,
// 		}

// 		myCheckIn.Ranking.RewardMap[no] = reward
// 	}

// 	return rows.Err()
// }

// func registerRankCandiBatch(userId cms.FUserId, serverId cms.FServerId,
// 	rankingPackNo cms.FRankingPackNo, recentRc int, batch dbe.IBatch) {

// 	const query = `
// 	INSERT INTO rank_candidates(server_id, user_id, ranking_pack_no, recent_rc) VALUES(?, ?, ?, ?)
// 	ON DUPLICATE KEY UPDATE
// 	  prev_rc = recent_rc, recent_rc = VALUES(recent_rc),
// 		prev_dt = recent_dt, recent_dt = CURRENT_TIMESTAMP()
// 	`

// 	batch.ModifyN(1, query, serverId, userId, rankingPackNo, recentRc)
// }

// func ensureItemsToLookup(ctx *FLookupCtx) error {
// 	if ctx.Items != nil {
// 		return nil
// 	}

// 	items, err := loadItems(ctx.UserId)
// 	if err != nil {
// 		return err
// 	}

// 	ctx.Items = items
// 	ctx.ItemRows = make([]*cms.FItemRow, len(items))
// 	for i := range items {
// 		ctx.ItemRows[i] = cms.Item[items[i].No]
// 	}

// 	return nil
// }

// func filterLookupItems(ctx *FLookupCtx, filter func(*cms.FItemRow) bool) ([]co.FLvItem, error) {
// 	if err := ensureItemsToLookup(ctx); err != nil {
// 		return nil, err
// 	}

// 	items := ctx.Items
// 	filteredItems := make([]co.FLvItem, 0)

// 	for i := range items {
// 		item := items[i]
// 		row := ctx.ItemRows[i]
// 		if row == nil {
// 			continue
// 		}
// 		if filter(row) == false {
// 			continue
// 		}

// 		filteredItems = append(filteredItems, newLvItem(item))
// 	}

// 	return filteredItems, nil
// }

// func visitLookupItems(ctx *FLookupCtx, visitor func(*FItem, *cms.FItemRow)) error {
// 	if err := ensureItemsToLookup(ctx); err != nil {
// 		return err
// 	}

// 	items := ctx.Items

// 	for i := range items {
// 		item := items[i]
// 		row := ctx.ItemRows[i]
// 		if row == nil {
// 			continue
// 		}

// 		visitor(item, row)
// 	}

// 	return nil
// }

// func newLvItem(item *FItem) co.FLvItem {
// 	return co.FLvItem{
// 		No: item.No,
// 		Lv: int32(item.Lv),
// 	}
// }

// func GetAllBattlefields() ([]*FBattlefieldSpot, error) {
// 	ret := make([]*FBattlefieldSpot, 0)

// 	const query = `
// 		SELECT
// 			b.cluster_id,
// 			b.zone_no,
// 			b.spot_index,
// 			b.user_id,
// 			b.mate_no,
// 			b.placed_dt,
// 			IFNULL(n.chat_profile_image_no, 0) AS chat_profile_image_no,
// 			h.girl_combat_power,
// 			h.lord_combat_power,
// 			IFNULL(n.nickname, '') AS user_name,
// 			CASE
// 				WHEN IFNULL(u.guild_id, 0) = 0 THEN ''
// 				ELSE IFNULL(g.name, '')
// 			END AS guild_name
// 		FROM battlefields AS b
// 		LEFT JOIN users     AS u ON u.user_id   = b.user_id
// 		LEFT JOIN guilds    AS g ON g.guild_id  = u.guild_id
// 		LEFT JOIN nicknames AS n ON n.user_id   = b.user_id
// 		LEFT JOIN heroes    AS h ON h.user_id   = b.user_id
// 		WHERE b.user_id != 0
// 		`

// 	rows, err := gDbe.Query(query)
// 	if err != nil {
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	for rows.Next() {
// 		var (
// 			clusterId          cms.FClusterId
// 			zoneNo             cms.FBattlefieldZoneNo
// 			spotIndex          int
// 			userId             cms.FUserId
// 			mateNo             cms.FMateNo
// 			placedDt           time.Time
// 			chatProfileImageNo cms.FChatProfileImageNo
// 			girlCombatPower    float64
// 			lordCombatPower    float64
// 			userName           string
// 			guildName          string
// 		)

// 		if err := rows.Scan(
// 			&clusterId,
// 			&zoneNo,
// 			&spotIndex,
// 			&userId,
// 			&mateNo,
// 			&placedDt,
// 			&chatProfileImageNo,
// 			&girlCombatPower,
// 			&lordCombatPower,
// 			&userName,
// 			&guildName,
// 		); err != nil {
// 			return nil, err
// 		}

// 		ret = append(ret, &FBattlefieldSpot{
// 			ClusterId:          clusterId,
// 			BattlefieldZoneNo:  zoneNo,
// 			SpotIndex:          spotIndex,
// 			UserId:             userId,
// 			MateNo:             mateNo,
// 			PlaceDt:            placedDt,
// 			ChatProfileImageNo: chatProfileImageNo,
// 			GirlCombatPower:    girlCombatPower,
// 			LordCombatPower:    lordCombatPower,
// 			UserName:           userName,
// 			GuildName:          guildName,
// 		})
// 	}

// 	if err := rows.Err(); err != nil {
// 		return nil, err
// 	}
// 	return ret, nil
// }

// func GetAllBattlefieldResults() ([]FBattlefieldResult, error) {
// 	const query = `
// 		SELECT
// 			s.cluster_id,
// 			br.user_id,
// 			br.mate_no,
// 			br.zone_no,
// 			br.reset_counter,
// 			br.duration_min,
// 			br.rewarded_duration_min
// 		FROM battlefield_results AS br
// 		INNER JOIN users   AS u ON u.user_id   = br.user_id
// 		INNER JOIN servers AS s ON s.server_id = u.server_id
// 	`

// 	rows, err := gDbe.Query(query)
// 	if err != nil {
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	results := make([]FBattlefieldResult, 0)
// 	for rows.Next() {
// 		var (
// 			clusterId           cms.FClusterId
// 			userId              cms.FUserId
// 			mateNo              cms.FMateNo
// 			zoneNo              cms.FBattlefieldZoneNo
// 			resetCounter        int
// 			durationMin         int
// 			rewardedDurationMin int
// 		)

// 		if err := rows.Scan(
// 			&clusterId,
// 			&userId,
// 			&mateNo,
// 			&zoneNo,
// 			&resetCounter,
// 			&durationMin,
// 			&rewardedDurationMin,
// 		); err != nil {
// 			return nil, err
// 		}

// 		results = append(results, FBattlefieldResult{
// 			ClusterId:           clusterId,
// 			UserId:              userId,
// 			MateNo:              mateNo,
// 			BattlefieldZoneNo:   zoneNo,
// 			ResetCounter:        resetCounter,
// 			DurationMin:         durationMin,
// 			RewardedDurationMin: rewardedDurationMin,
// 		})
// 	}

// 	if err := rows.Err(); err != nil {
// 		return nil, err
// 	}

// 	return results, nil
// }

// func SaveBattlefield(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo, spotIndex int,
// 	userId cms.FUserId, mateNo cms.FMateNo, now time.Time) error {

// 	const query = `
// 	INSERT INTO battlefields (cluster_id, zone_no, spot_index, user_id, mate_no, placed_dt)
// 	VALUES (?, ?, ?, ?, ?, ?)
// 	ON DUPLICATE KEY UPDATE
// 		user_id = VALUES(user_id),
// 		mate_no = VALUES(mate_no),
// 		placed_dt = VALUES(placed_dt),
// 		updated_dt = CURRENT_TIMESTAMP()
// 	`

// 	return gDbe.ModifyN(1, query, clusterId, zoneNo, spotIndex, userId, mateNo, now)
// }

// func SaveBattlefieldResult(clusterId cms.FClusterId, slotIndex int, userId cms.FUserId,
// 	zoneNo cms.FBattlefieldZoneNo, mateNo cms.FMateNo, rc int, duration int) error {

// 	const query1 = `
// 	UPDATE battlefields
// 	SET user_id = 0, mate_no = 0, updated_dt = CURRENT_TIMESTAMP()
// 	WHERE cluster_id = ? AND zone_no = ? AND spot_index = ?
// 	`

// 	const query2 = `
// 	INSERT INTO battlefield_results (user_id, mate_no, zone_no, reset_counter, duration_min, updated_dt)
// 	VALUES (?, ?, ?, ?, ?, CURRENT_TIMESTAMP())
// 	ON DUPLICATE KEY UPDATE
// 		zone_no = VALUES(zone_no),
// 		reset_counter = VALUES(reset_counter),
// 		duration_min = VALUES(duration_min),
// 		updated_dt = CURRENT_TIMESTAMP()
// 	`

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifyN(1, query1, clusterId, zoneNo, slotIndex)
// 	batch.ModifyN(1, query2, userId, mateNo, zoneNo, rc, duration)

// 	return batch.End()
// }

// func GetBattlefieldResults(userId cms.FUserId, curRc int) ([]co.FBattlefieldResult, error) {
// 	const query = `
// 	SELECT mate_no, zone_no, reset_counter, duration_min, rewarded_duration_min
// 	FROM battlefield_results
// 	WHERE user_id = ?
// 	`
// 	rows, err := gDbe.Query(query, userId)
// 	if err != nil {
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	results := make([]co.FBattlefieldResult, 0)
// 	for rows.Next() {
// 		var zoneNo cms.FBattlefieldZoneNo
// 		var mateNo cms.FMateNo
// 		var rc int
// 		var duration int
// 		var rewardedDuration int
// 		if err := rows.Scan(&mateNo, &zoneNo, &rc, &duration, &rewardedDuration); err != nil {
// 			return nil, err
// 		}
// 		if rc != curRc {
// 			rewardedDuration = 0
// 		}
// 		results = append(results, co.FBattlefieldResult{
// 			MateNo:              mateNo,
// 			BattlefieldZoneNo:   zoneNo,
// 			ResetCounter:        int32(rc),
// 			DurationMin:         int32(duration),
// 			RewardedDurationMin: int32(rewardedDuration),
// 		})
// 	}

// 	return results, nil
// }

// func SaveBattlefieldWithdraw(userId cms.FUserId, mateNo cms.FMateNo, duration int, rc int,
// 	itemDiff *genv.FItemDiff) error {
// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	saveInventoryBatch(userId, itemDiff, batch)

// 	const query = `
// 	UPDATE battlefield_results
// 	SET reset_counter = ?, duration_min = 0, rewarded_duration_min = ?, updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ? AND mate_no = ?
// 	`

// 	batch.ModifySingle(query, rc, duration, userId, mateNo)

// 	return batch.End()
// }

// func SaveBattlefieldTryPlace(userId cms.FUserId, itemDiff *genv.FItemDiff,
// 	consume *FConsumeItemTicket, rc int, mateNo cms.FMateNo) error {

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	saveInventoryBatch(userId, itemDiff, batch)
// 	consumeItemTicketBatch(userId, consume, batch)

// 	const query = `
// 	UPDATE battlefield_results
// 	SET reset_counter = ?, rewarded_duration_min = 0, updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ? AND mate_no = ? AND reset_counter <> ?
// 	`

// 	batch.Modify(query, rc, userId, mateNo, rc)

// 	return batch.End()
// }
