package guild

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"fs1/serr"
	"maps"
	"strings"
	"sync"
)

type FGuild struct {
	GuildId               cms.FGuildId
	ServerId              cms.FServerId
	MasterUserId          cms.FUserId
	Name                  string
	Exp                   int
	Level                 int
	JoinPolicy            cms.EGuildJoinPolicy
	ViceUserIds           []cms.FUserId
	BulkNo                cms.FGuildBulkNo
	BulkPrice             int
	BulkDailyResetCounter int
	Members               map[cms.FUserId]struct{}
	Applicants            map[cms.FUserId]struct{}
	BulkNegoPrices        map[cms.FUserId]int
	BulkBuyPrices         map[cms.FUserId]int
	EmblemNo              cms.FGuildEmblemNo
}

var gGuilds = make(map[cms.FGuildId]*FGuild)
var gGuildsByServer = make(map[cms.FServerId]map[cms.FGuildId]*FGuild)
var gGuildsByUser = make(map[cms.FUserId]*FGuild)
var gUserJoinDailyResetCounter = make(map[cms.FUserId]int32)
var gGuildNameSet = make(map[string]bool)
var gMutex sync.RWMutex
var gGuildMaxExp int

func Init() error {
	zapper.Info("Loading guilds")

	genv.GGetGuildMemberUserIds = GetGuildMemberUserIds

	// load guilds from db
	dbGuilds, err := wdb.GetGuilds()
	if err != nil {
		return fmt.Errorf("cannot get guilds: %w", err)
	}

	for _, dbGuild := range dbGuilds {
		guild := &FGuild{
			GuildId:               dbGuild.GuildId,
			ServerId:              dbGuild.ServerId,
			MasterUserId:          dbGuild.MasterUserId,
			Name:                  dbGuild.Name,
			Exp:                   dbGuild.Exp,
			Level:                 calcLevel(dbGuild.Exp),
			JoinPolicy:            dbGuild.JoinPolicy,
			ViceUserIds:           dbGuild.ViceUserIds,
			BulkNo:                dbGuild.BulkNo,
			BulkPrice:             dbGuild.BulkPrice,
			BulkDailyResetCounter: dbGuild.BulkDailyResetCounter,
			EmblemNo:              dbGuild.EmblemNo,
		}
		members, err := wdb.GetGuildMembers(dbGuild.GuildId)
		if err != nil {
			return fmt.Errorf("cannot get guild members for guild %d: %w", dbGuild.GuildId, err)
		}
		guild.Members = members

		fixGuildViceUsersOnInit(guild)

		// 지원자는 레디스에서 가져온다
		applicants, err := wredis.GetGuildApplicants(dbGuild.GuildId)
		if err != nil {
			return fmt.Errorf("cannot get guild applicants for guild %d: %w", dbGuild.GuildId, err)
		}
		guild.Applicants = applicants

		// bulk
		negoPrices, buyPrices, err := wdb.GetUserGuildBulk(dbGuild.GuildId, dbGuild.BulkDailyResetCounter)
		if err != nil {
			return fmt.Errorf("cannot get guild user bulk for guild %d: %w", dbGuild.GuildId, err)
		}
		guild.BulkNegoPrices = negoPrices
		guild.BulkBuyPrices = buyPrices

		// join daily reset counter
		resetCounters, err := wdb.GetUserGuildJoinDailyResetCounter(dbGuild.GuildId)
		if err != nil {
			return fmt.Errorf("cannot get guild user join daily reset counter for guild %d: %w", dbGuild.GuildId, err)
		}
		for userId, resetCounter := range resetCounters {
			gUserJoinDailyResetCounter[userId] = resetCounter
		}

		lockedAddGuild(guild)
	}

	// gGuildMaxExp
	gGuildMaxExp = int(cms.GuildLevelArr[(len(cms.GuildLevelArr) - 1)].AccumulatedExp)

	zapper.Info("Loaded guilds", "Count", len(gGuilds))

	if err := InitGuildRaid(); err != nil {
		return err
	}

	return nil
}

func GetGuild(serverId cms.FServerId, guildId cms.FGuildId) *FGuild {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := lockedGetGuild(serverId, guildId)
	if guild == nil {
		return nil
	}

	return copyToExpose(guild)
}

func GetProtoGuild(serverId cms.FServerId, guildId cms.FGuildId) co.FGuild {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := lockedGetGuild(serverId, guildId)
	if guild == nil {
		return co.FGuild{}
	}

	protoGuild := copyToProto(guild)
	return protoGuild
}

func GetGuildLv(guildId cms.FGuildId) int {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuilds[guildId]
	if guild == nil {
		return 0
	}

	return guild.Level
}

func GetGuildIds() []cms.FGuildId {
	gMutex.RLock()
	defer gMutex.RUnlock()

	ids := make([]cms.FGuildId, 0, len(gGuilds))
	for id := range gGuilds {
		ids = append(ids, id)
	}
	return ids
}

func GetGuildMemberUserIds(guildId cms.FGuildId) []cms.FUserId {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return nil
	}

	return container.MapKeyToSlice(guild.Members)
}

func GetGuildIdByUser(userId cms.FUserId) cms.FGuildId {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuildsByUser[userId]
	if guild == nil {
		return cms.GuildIdInvalid
	}

	return guild.GuildId
}

func GetUserGuildJoinDailyResetCounter(userId cms.FUserId) int32 {
	gMutex.RLock()
	defer gMutex.RUnlock()

	return gUserJoinDailyResetCounter[userId]
}

func NewGuildRank(base *wdb.FBaseClusterRank) *wdb.FGuildRank {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guildId := cms.FGuildId(base.Uint32Id)
	guild := gGuilds[guildId]
	if guild == nil {
		return &wdb.FGuildRank{
			FBaseClusterRank: base,
			GuildId:          guildId,
		}
	}

	rank := &wdb.FGuildRank{
		FBaseClusterRank: base,
		GuildId:          guild.GuildId,
		ServerId:         guild.ServerId,
		Name:             guild.Name,
		EmblemNo:         guild.EmblemNo,
	}

	return rank
}

func NewGuildRankByUser(userId cms.FUserId) *wdb.FGuildRank {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuildsByUser[userId]
	if guild == nil {
		return nil
	}

	rank := &wdb.FGuildRank{
		FBaseClusterRank: &wdb.FBaseClusterRank{
			Uint32Id: uint32(guild.GuildId),
		},
		GuildId:  guild.GuildId,
		ServerId: guild.ServerId,
		Name:     guild.Name,
		EmblemNo: guild.EmblemNo,
	}

	return rank
}

func NewEmptyGuildRank() *wdb.FGuildRank {
	rank := &wdb.FGuildRank{
		FBaseClusterRank: &wdb.FBaseClusterRank{},
	}

	return rank
}

func NewGuildMemberScore(guildId cms.FGuildId) []co.FGuildMemberScore {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuilds[guildId]
	if guild == nil {
		return nil
	}

	scores := make([]co.FGuildMemberScore, 0, len(guild.Members))
	for memberId := range guild.Members {
		scores = append(scores, co.FGuildMemberScore{UserId: memberId})
	}

	return scores
}

func NewGuildMemberScoreByUser(userId cms.FUserId) (cms.FGuildId, []co.FGuildMemberScore) {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuildsByUser[userId]
	if guild == nil {
		return cms.GuildIdInvalid, nil
	}

	scores := make([]co.FGuildMemberScore, 0, len(guild.Members))
	for memberId := range guild.Members {
		scores = append(scores, co.FGuildMemberScore{UserId: memberId})
	}

	return guild.GuildId, scores
}

func GetRankGuildFields(guildId cms.FGuildId) *genv.FRankGuildFields {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild := gGuilds[guildId]
	if guild == nil {
		return nil
	}

	return &genv.FRankGuildFields{
		GuildName:     guild.Name,
		GuildEmblemNo: guild.EmblemNo,
	}
}

func NewRankUserEmptyGuild(userId cms.FUserId) *genv.FRankUserGuild {
	return &genv.FRankUserGuild{
		UserId:  userId,
		GuildId: cms.GuildIdInvalid,
	}
}

func NewRankUserGuild(userId cms.FUserId, guild *FGuild) *genv.FRankUserGuild {
	return &genv.FRankUserGuild{
		UserId:  userId,
		GuildId: guild.GuildId,
		FRankGuildFields: &genv.FRankGuildFields{
			GuildName:     guild.Name,
			GuildEmblemNo: guild.EmblemNo,
		},
	}
}

func NewRankUserGuildWithProto(userId cms.FUserId, proto *co.FGuild) *genv.FRankUserGuild {
	return &genv.FRankUserGuild{
		UserId:  userId,
		GuildId: proto.GuildId,
		FRankGuildFields: &genv.FRankGuildFields{
			GuildName:     proto.Name,
			GuildEmblemNo: proto.EmblemNo,
		},
	}
}

func Create(serverId cms.FServerId, masterUserId cms.FUserId, name string,
	joinPolicy cms.EGuildJoinPolicy, emblemNo cms.FGuildEmblemNo) (co.FGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	// 길드 이름 중복 검사
	if _, exists := gGuildNameSet[strings.ToLower(name)]; exists {
		return co.FGuild{}, serr.New(serr.CodeGuildNameAlreadyExists, nil)
	}

	// 그 사이에 다른 길드에 가입되었는지 확인
	if curGuild := gGuildsByUser[masterUserId]; curGuild != nil {
		return co.FGuild{}, serr.New(serr.CodeGuildAlreadyJoinedAnotherGuild, nil)
	}

	// 공동 구매 데이터 생성
	bulkNo := pickBulk(1)
	bulkRow := cms.GuildBulk[bulkNo]
	guildDailyRc := world.ResetCounter(cms.ResetContentGuildDaily)
	bulkPrice := calcBulkStartPrice(bulkRow, 1)

	// 길드 생성
	guildId, err := wdb.CreateGuild(serverId, masterUserId, name, joinPolicy,
		bulkNo, bulkPrice, guildDailyRc, emblemNo)
	if err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}
	if err := wdb.UpdateUserGuildId(masterUserId, guildId, guildDailyRc); err != nil {
		zapper.Error("Failed to update user guild id in rdb",
			"UserId", int(masterUserId), "GuildId", guildId, "error", err)
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}
	if err := lookup.SaveGuildId(masterUserId, guildId); err != nil {
		zapper.Error("Failed to set user guild id in redis",
			"UserId", int(masterUserId), "GuildId", guildId, "error", err)
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}

	guild := &FGuild{
		GuildId:               guildId,
		ServerId:              serverId,
		MasterUserId:          masterUserId,
		Name:                  name,
		Exp:                   0,
		Level:                 1, // Initial level is 1
		JoinPolicy:            joinPolicy,
		ViceUserIds:           []cms.FUserId{},
		BulkNo:                bulkNo,
		BulkPrice:             int(bulkPrice),
		BulkDailyResetCounter: guildDailyRc,
		Members:               make(map[cms.FUserId]struct{}),
		Applicants:            make(map[cms.FUserId]struct{}),
		BulkNegoPrices:        make(map[cms.FUserId]int),
		BulkBuyPrices:         make(map[cms.FUserId]int),
		EmblemNo:              emblemNo,
	}

	// Add the master user to the guild
	guild.Members[masterUserId] = struct{}{}

	lockedAddGuild(guild)

	gUserJoinDailyResetCounter[masterUserId] = int32(guildDailyRc)

	return copyToProto(guild), nil
}

func Rename(guildId cms.FGuildId,
	userId cms.FUserId, newName string) (co.FGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	// 길드 이름 중복 검사
	if _, exists := gGuildNameSet[strings.ToLower(newName)]; exists {
		return co.FGuild{}, serr.New(serr.CodeGuildNameAlreadyExists, nil)
	}

	guild, ok := gGuilds[guildId]
	if !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 마스터가 요청하는 것이 맞는지 확인
	if guild.MasterUserId != userId {
		return co.FGuild{}, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 길드 이름 변경
	if err := wdb.UpdateGuildName(guildId, newName); err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}
	gGuildNameSet[strings.ToLower(guild.Name)] = true
	guild.Name = newName

	return copyToProto(guild), nil
}

func ChangeEmblem(guildId cms.FGuildId,
	userId cms.FUserId, newEmblemNo cms.FGuildEmblemNo) (co.FGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 매니저가 요청하는 것이 맞는지 확인
	if !lockedIsManager(guild, userId) {
		return co.FGuild{}, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 했다 치자
	if guild.EmblemNo == newEmblemNo {
		return copyToProto(guild), nil
	}

	// DB
	if err := wdb.UpdateGuildEmblem(guildId, newEmblemNo); err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}

	guild.EmblemNo = newEmblemNo

	return copyToProto(guild), nil
}

func Join(serverId cms.FServerId, guildId cms.FGuildId,
	userId cms.FUserId) (co.FGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	// 다른 곳에 이미 가입한 유저인지 확인
	if curGuild := gGuildsByUser[userId]; curGuild != nil {
		return co.FGuild{}, serr.New(serr.CodeGuildAlreadyJoinedAnotherGuild, nil)
	}

	// 먼저 길드의 멤버 또는 지원자가 가득찼는지 확인
	guild := lockedGetGuild(serverId, guildId)
	if guild == nil {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}
	maxMembers := int(cms.GuildLevelArr[guild.Level-1].MaxMembers)
	if len(guild.Members) >= maxMembers && guild.JoinPolicy == cms.GuildJoinPolicyAuto {
		return co.FGuild{}, serr.New(serr.CodeGuildMemberLimitExceeded, nil)
	} else if len(guild.Applicants) >= int(cms.GuildMaxApplicants) &&
		guild.JoinPolicy == cms.GuildJoinPolicyApprove {
		return co.FGuild{}, serr.New(serr.CodeGuildApplicantLimitExceeded, nil)
	}

	if guild.JoinPolicy == cms.GuildJoinPolicyApprove {
		// 승인이 필요한 경우 지원자 목록에 추가
		if err := wredis.AddGuildApplicant(guildId, userId); err != nil {
			return co.FGuild{}, serr.New(serr.CodeGeneral, fmt.Errorf("failed to add applicant to guild redis"))
		}

		guild.Applicants[userId] = struct{}{}
	} else {
		// 자동 가입인 경우 자리가 있는지 락 잡고 다시 확인
		maxMembers := int(cms.GuildLevelArr[guild.Level-1].MaxMembers)
		if len(guild.Members) >= maxMembers && guild.JoinPolicy == cms.GuildJoinPolicyAuto {
			return co.FGuild{}, serr.New(serr.CodeGuildMemberLimitExceeded, nil)
		}

		// 바로 가입 처리
		if err := wdb.UpdateUserGuildId(userId, guildId, world.ResetCounter(cms.ResetContentGuildDaily)); err != nil {
			return co.FGuild{}, serr.New(serr.CodeGeneral, err)
		}
		if err := lookup.SaveGuildId(userId, guildId); err != nil {
			return co.FGuild{}, serr.New(serr.CodeGeneral, err)
		}

		guild.Members[userId] = struct{}{}
		gGuildsByUser[userId] = guild
		gUserJoinDailyResetCounter[userId] = int32(world.ResetCounter(cms.ResetContentGuildDaily))
	}

	return copyToProto(guild), nil
}

func Approve(guildId cms.FGuildId,
	masterUserId cms.FUserId, targetUserId cms.FUserId) (*genv.FRankUserGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	// 다른 곳에 이미 가입한 유저인지 확인
	if curGuild := gGuildsByUser[targetUserId]; curGuild != nil {
		return nil, serr.New(serr.CodeGuildAlreadyJoinedAnotherGuild, nil)
	}

	guild, ok := gGuilds[guildId]
	if !ok {
		return nil, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 매니저가 요청하는 것이 맞는지 확인
	if !lockedIsManager(guild, masterUserId) {
		return nil, serr.New(serr.CodeGuildNotMaster, nil)
	}
	if masterUserId == targetUserId {
		return nil, serr.New(serr.CodeGuildMasterCannotJoin, nil)
	}

	// 길드가 꽉 찼는지 확인
	maxMembers := int(cms.GuildLevelArr[guild.Level-1].MaxMembers)
	if len(guild.Members) >= maxMembers {
		return nil, serr.New(serr.CodeGuildMemberLimitExceeded, nil)
	}
	// 지원자가 맞는지 확인
	if _, ok := guild.Applicants[targetUserId]; !ok {
		return nil, serr.New(serr.CodeGuildApplicantNotFound, nil)
	}

	// update
	if err := wredis.RemoveGuildApplicant(guildId, targetUserId); err != nil {
		return nil, serr.New(serr.CodeGeneral, err)
	}
	if err := wdb.UpdateUserGuildId(targetUserId, guildId, world.ResetCounter(cms.ResetContentGuildDaily)); err != nil {
		return nil, serr.New(serr.CodeGeneral, err)
	}
	if err := lookup.SaveGuildId(targetUserId, guildId); err != nil {
		return nil, serr.New(serr.CodeGeneral, err)
	}

	guild.Members[targetUserId] = struct{}{}
	delete(guild.Applicants, targetUserId)
	gGuildsByUser[targetUserId] = guild
	gUserJoinDailyResetCounter[targetUserId] = int32(world.ResetCounter(cms.ResetContentGuildDaily))

	return NewRankUserGuild(targetUserId, guild), nil
}

func Reject(guildId cms.FGuildId,
	masterUserId cms.FUserId, targetUserId cms.FUserId) (cms.FGuildId, *serr.FError) {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 매니저가 요청하는 것이 맞는지 확인
	if !lockedIsManager(guild, masterUserId) {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 레디스에서 삭제는 호출부에서 처리

	delete(guild.Applicants, targetUserId)

	return guild.GuildId, nil
}

func Donate(guildId cms.FGuildId, userId cms.FUserId, resetCounter int) (co.FGuild, *serr.FError) {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}
	// 길드 멤버인지 확인
	if _, ok := guild.Members[userId]; !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotMember, nil)
	}

	// update memory
	// if guild.Exp < gGuildMaxExp {
	guild.Exp += int(cms.GuildContribPerDonation)
	guild.Level = calcLevel(guild.Exp)

	// update db
	if err := wdb.UpdateGuildExp(guildId, guild.Exp); err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}
	// }

	// 레디스 업데이트는 호출부에서 처리

	return copyToProto(guild), nil
}

func Disband(guildId cms.FGuildId, userId cms.FUserId) *serr.FError {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 마스터만 해체할 수 있음
	if guild.MasterUserId != userId {
		return serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 남아 있는 멤버가 있는지 확인
	if len(guild.Members) != 1 {
		return serr.New(serr.CodeGuildHasMembers, nil)
	}

	// update guildId from db
	if err := wdb.UpdateUserGuildId(userId, cms.GuildIdInvalid, 0); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}
	if err := lookup.SaveGuildId(userId, cms.GuildIdInvalid); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	// 레디스에서 삭제
	if err := wredis.DeleteGuild(guildId); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	// rdb에서 삭제
	if err := wdb.DeleteGuild(guildId); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	lockedRemoveGuild(guild)

	return nil
}

func Leave(guildId cms.FGuildId, userId cms.FUserId, resetCounter int) *serr.FError {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 마스터는 탈퇴할 수 없음
	if guild.MasterUserId == userId {
		return serr.New(serr.CodeGuildMasterCannotLeave, nil)
	}

	// 길드 멤버인지 확인
	if _, ok := guild.Members[userId]; !ok {
		return serr.New(serr.CodeGuildNotMember, nil)
	}

	// update guildId from db
	if err := wdb.UpdateUserGuildId(userId, cms.GuildIdInvalid, 0); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}
	if err := lookup.SaveGuildId(userId, cms.GuildIdInvalid); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	// 공헌도 삭제
	if err := wredis.DeleteGuildContrib(guildId, userId, resetCounter); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	// 멤버에서 삭제
	delete(guild.Members, userId)

	if lockedRemoveVice(guild, userId) {
		if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
			return serr.New(serr.CodeGeneral, err)
		}
	}

	delete(gGuildsByUser, userId)

	return nil
}

func ChangeVice(guildId cms.FGuildId, masterUserId cms.FUserId,
	addUserId cms.FUserId, removeUserId cms.FUserId) (*FGuild, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return nil, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 마스터가 요청하는 것이 맞는지 확인
	if guild.MasterUserId != masterUserId {
		return nil, serr.New(serr.CodeGuildNotMaster, nil)
	}

	bChanged := lockedRemoveVice(guild, removeUserId)

	if addUserId != cms.UserIdInvalid {
		// 길드 멤버인지 확인
		if _, ok := guild.Members[addUserId]; !ok {
			return nil, serr.New(serr.CodeGuildNotMember, nil)
		}

		// 더 추가할 수 있는지 확인
		guildLevelRow := cms.GuildLevelArr[guild.Level-1]
		if len(guild.ViceUserIds) >= int(guildLevelRow.MaxVices) {
			return nil, serr.New(serr.CodeGuildViceUserLimitExceeded, nil)
		}

		// 추가
		if lockedAddVice(guild, addUserId) {
			bChanged = true
		}
	}

	if !bChanged {
		return nil, serr.New(serr.CodeNoChange, nil)
	}

	if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
		return nil, serr.New(serr.CodeGeneral, err)
	}

	return copyToExpose(guild), nil
}

func Kick(guildId cms.FGuildId,
	masterUserId, userId cms.FUserId, resetCounter int) (cms.FGuildId, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 매니저가 요청하는 것이 맞는지 확인
	if !lockedIsManager(guild, masterUserId) {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 길드 마스터는 탈퇴할 수 없음
	if guild.MasterUserId == userId {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildMasterCannotLeave, nil)
	}

	// 길드 멤버인지 확인
	if _, ok := guild.Members[userId]; !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMember, nil)
	}

	// update guildId from db
	if err := wdb.UpdateUserGuildId(userId, cms.GuildIdInvalid, 0); err != nil {
		return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
	}
	if err := lookup.SaveGuildId(userId, cms.GuildIdInvalid); err != nil {
		return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
	}

	// 공헌도 삭제
	if err := wredis.DeleteGuildContrib(guildId, userId, resetCounter); err != nil {
		return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
	}

	// 멤버에서 삭제
	delete(guild.Members, userId)

	if lockedRemoveVice(guild, userId) {
		if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
			return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
		}
	}

	delete(gGuildsByUser, userId)

	return guild.GuildId, nil
}

func ChangeJoinPolicy(guildId cms.FGuildId,
	userId cms.FUserId, joinPolicy cms.EGuildJoinPolicy) (cms.FGuildId, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 매니저가 요청하는 것이 맞는지 확인
	if !lockedIsManager(guild, userId) {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 변경 사항이 있는지 확인
	if guild.JoinPolicy == joinPolicy {
		return cms.GuildIdInvalid, serr.New(serr.CodeNoChange, nil)
	}

	// 길드 가입 정책 변경
	if err := wdb.UpdateGuildJoinPolicy(guildId, joinPolicy); err != nil {
		return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
	}
	guild.JoinPolicy = joinPolicy

	return guild.GuildId, nil
}

func ChangeMaster(guildId cms.FGuildId,
	userId cms.FUserId, newMasterUserId cms.FUserId) (cms.FGuildId, *serr.FError) {

	gMutex.Lock()
	defer gMutex.Unlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 마스터가 요청하는 것이 맞는지 확인
	if guild.MasterUserId != userId {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMaster, nil)
	}

	// 새로운 마스터가 길드 멤버인지 확인
	if _, ok := guild.Members[newMasterUserId]; !ok {
		return cms.GuildIdInvalid, serr.New(serr.CodeGuildNotMember, nil)
	}

	// 길드 마스터 변경
	if err := wdb.UpdateGuildMaster(guildId, newMasterUserId); err != nil {
		return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
	}
	guild.MasterUserId = newMasterUserId

	if lockedRemoveVice(guild, newMasterUserId) {
		if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
			return cms.GuildIdInvalid, serr.New(serr.CodeGeneral, err)
		}
	}

	return guild.GuildId, nil
}

func AssumeMaster(newMasterUserId cms.FUserId, protoGuild *co.FGuild) bool {
	gMutex.Lock()
	defer gMutex.Unlock()

	guildId := protoGuild.GuildId

	guild, ok := gGuilds[guildId]
	if !ok {
		return false
	}

	// if someone already assumed master, fail
	if guild.MasterUserId != protoGuild.MasterUserId {
		return false
	}

	// 새로운 마스터가 길드 멤버인지 확인
	if _, ok := guild.Members[newMasterUserId]; !ok {
		return false
	}

	// 길드 마스터 변경
	if err := wdb.UpdateGuildMaster(guildId, newMasterUserId); err != nil {
		return false
	}
	guild.MasterUserId = newMasterUserId

	assignToProto(guild, protoGuild)

	if lockedRemoveVice(guild, newMasterUserId) {
		if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
			zapper.Error("Failed to update guild vice users to assume master",
				"GuildId", guild.GuildId, "NewMasterUserId", int(newMasterUserId), "Error", err)
			return true
		}
	}

	return true
}

func Recommend(serverId cms.FServerId) ([]co.FGuild, *serr.FError) {
	gMutex.RLock()
	defer gMutex.RUnlock()

	serverGuilds, ok := gGuildsByServer[serverId]
	if !ok {
		return []co.FGuild{}, nil
	}

	var result []co.FGuild
	for _, guild := range serverGuilds {
		result = append(result, copyToProto(guild))
		if len(result) >= int(cms.GuildMaxRecommend) {
			break
		}
	}

	return result, nil
}

func Search(serverId cms.FServerId, text string) ([]co.FGuild, *serr.FError) {
	gMutex.RLock()
	defer gMutex.RUnlock()

	serverGuilds, ok := gGuildsByServer[serverId]
	if !ok {
		return []co.FGuild{}, nil
	}

	var result []co.FGuild
	for _, guild := range serverGuilds {
		if strings.Contains(strings.ToLower(guild.Name), strings.ToLower(text)) {
			result = append(result, copyToProto(guild))
		}
		if len(result) >= int(cms.GuildMaxRecommend) {
			break
		}
	}

	return result, nil
}

func IsGuildMaster(guildId cms.FGuildId, userId cms.FUserId) bool {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return false
	}
	return guild.MasterUserId == userId
}

func IsGuildManager(guildId cms.FGuildId, userId cms.FUserId) bool {
	gMutex.RLock()
	defer gMutex.RUnlock()

	guild, ok := gGuilds[guildId]
	if !ok {
		return false
	}
	return lockedIsManager(guild, userId)
}

func GetGuildByUser(userId cms.FUserId) *FGuild {
	gMutex.RLock()
	defer gMutex.RUnlock()

	return lockedGetGuildByUser(userId)
}

func BulkNego(userId cms.FUserId) (co.FGuild, *serr.FError) {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild := lockedGetGuildByUser(userId)
	if guild == nil {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 멤버인지 확인
	if _, ok := guild.Members[userId]; !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotMember, nil)
	}

	// 정산 확인
	if err := lockedCheckBulkResetCounter(guild); err != nil {
		return co.FGuild{}, err
	}

	// 이미 흥정을 했는지 확인
	if _, ok := guild.BulkNegoPrices[userId]; ok {
		return co.FGuild{}, serr.New(serr.CodeGuildBulkAlreadyNego, nil)
	}

	// 흥정
	bulkRow := cms.GuildBulk[guild.BulkNo]
	rng := random.NewUnlocked()
	negoResult := rng.RangeInc(int(bulkRow.NegoMin), int(bulkRow.NegoMax))
	newPrice := guild.BulkPrice - negoResult
	// price 는 0이 될 수 없다
	if newPrice == 0 {
		newPrice = -1
		negoResult += 1
	}
	if newPrice < int(bulkRow.PriceMinCap) {
		newPrice = int(bulkRow.PriceMinCap)
		negoResult = guild.BulkPrice - newPrice
	}

	// update db
	if err := wdb.UpdateUserGuildBulkNego(userId, guild.BulkDailyResetCounter, negoResult); err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}

	if guild.BulkPrice != newPrice {
		if err := wdb.UpdateGuildBulkPrice(guild.GuildId, newPrice); err != nil {
			return co.FGuild{}, serr.New(serr.CodeGeneral, err)
		}
	}

	// update memory
	guild.BulkNegoPrices[userId] = negoResult
	guild.BulkPrice = newPrice

	protoGuild := copyToProto(guild)
	return protoGuild, nil
}

func BulkBuy(userId cms.FUserId) (co.FGuild, *serr.FError) {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild := lockedGetGuildByUser(userId)
	if guild == nil {
		return co.FGuild{}, serr.New(serr.CodeGuildNotFound, nil)
	}

	// 길드 멤버인지 확인
	if _, ok := guild.Members[userId]; !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildNotMember, nil)
	}

	// 정산 확인
	if err := lockedCheckBulkResetCounter(guild); err != nil {
		return co.FGuild{}, err
	}

	// 흥정 했는지 확인
	if _, ok := guild.BulkNegoPrices[userId]; !ok {
		return co.FGuild{}, serr.New(serr.CodeGuildBulkNegoNotYet, nil)
	}

	// 이미 구매를 했는지 확인 (공동 구매 가격이 0이 될 수 없다)
	if p, ok := guild.BulkBuyPrices[userId]; ok && p != 0 {
		return co.FGuild{}, serr.New(serr.CodeGuildBulkAlreadyBought, nil)
	}

	// update db
	if err := wdb.UpdateUserGuildBulkBoughtPrice(userId, guild.BulkPrice); err != nil {
		return co.FGuild{}, serr.New(serr.CodeGeneral, err)
	}

	// update memory
	guild.BulkBuyPrices[userId] = guild.BulkPrice

	protoGuild := copyToProto(guild)
	return protoGuild, nil
}

func CheckBulkResetCounter(userId cms.FUserId) *serr.FError {
	gMutex.Lock()
	defer gMutex.Unlock()

	guild := lockedGetGuildByUser(userId)
	if guild == nil {
		return serr.New(serr.CodeGuildNotFound, nil)
	}

	return lockedCheckBulkResetCounter(guild)
}

func calcLevel(exp int) int {
	e := int32(exp)
	for i := len(cms.GuildLevelArr) - 1; i > 0; i-- {
		if e >= cms.GuildLevelArr[i].AccumulatedExp {
			return i + 1
		}
	}

	return 1
}

func lockedAddGuild(guild *FGuild) {
	gGuilds[guild.GuildId] = guild

	serverGuilds := gGuildsByServer[guild.ServerId]
	if serverGuilds == nil {
		serverGuilds = make(map[cms.FGuildId]*FGuild)
		gGuildsByServer[guild.ServerId] = serverGuilds
	}
	serverGuilds[guild.GuildId] = guild

	for userId := range guild.Members {
		gGuildsByUser[userId] = guild
	}

	gGuildNameSet[strings.ToLower(guild.Name)] = true
}

func lockedRemoveGuild(guild *FGuild) {
	delete(gGuilds, guild.GuildId)
	delete(gGuildsByServer[guild.ServerId], guild.GuildId)
	for userId := range guild.Members {
		delete(gGuildsByUser, userId)
	}
}

func lockedGetGuild(serverId cms.FServerId, guildId cms.FGuildId) *FGuild {
	guild := gGuilds[guildId]
	if guild == nil {
		return nil
	}

	if !serverId.IsInvalid() && guild.ServerId != serverId {
		return nil
	}

	return guild
}

func lockedGetGuildByUser(userId cms.FUserId) *FGuild {
	guild := gGuildsByUser[userId]
	if guild == nil {
		return nil
	}

	return guild
}

func lockedIsManager(guild *FGuild, userId cms.FUserId) bool {
	if guild.MasterUserId == userId {
		return true
	}
	for _, viceId := range guild.ViceUserIds {
		if viceId == userId {
			return true
		}
	}
	return false
}

func lockedAddVice(guild *FGuild, userId cms.FUserId) bool {
	if userId == cms.UserIdInvalid {
		return false
	}

	for _, viceId := range guild.ViceUserIds {
		if viceId == userId {
			return false
		}
	}
	guild.ViceUserIds = append(guild.ViceUserIds, userId)
	return true
}

func lockedRemoveVice(guild *FGuild, userId cms.FUserId) bool {
	if userId == cms.UserIdInvalid {
		return false
	}

	for i, viceId := range guild.ViceUserIds {
		if viceId == userId {
			guild.ViceUserIds = append(guild.ViceUserIds[:i], guild.ViceUserIds[i+1:]...)
			return true
		}
	}
	return false
}

func copyToExpose(src *FGuild) *FGuild {
	dst := &FGuild{
		GuildId:               src.GuildId,
		ServerId:              src.ServerId,
		MasterUserId:          src.MasterUserId,
		Name:                  src.Name,
		Exp:                   src.Exp,
		Level:                 src.Level,
		JoinPolicy:            src.JoinPolicy,
		ViceUserIds:           make([]cms.FUserId, len(src.ViceUserIds)),
		BulkNo:                src.BulkNo,
		BulkPrice:             src.BulkPrice,
		BulkDailyResetCounter: src.BulkDailyResetCounter,
		Members:               maps.Clone(src.Members),
		Applicants:            maps.Clone(src.Applicants),
		BulkNegoPrices:        maps.Clone(src.BulkNegoPrices),
		BulkBuyPrices:         maps.Clone(src.BulkBuyPrices),
		EmblemNo:              src.EmblemNo,
	}

	copy(dst.ViceUserIds, src.ViceUserIds)

	return dst
}

func assignToProto(src *FGuild, dst *co.FGuild) {
	copied := copyToProto(src)
	*dst = copied
}

func copyToProto(src *FGuild) co.FGuild {
	if src == nil {
		return co.FGuild{}
	}

	dst := co.FGuild{
		GuildId:               src.GuildId,
		ServerId:              src.ServerId,
		MasterUserId:          src.MasterUserId,
		Name:                  src.Name,
		Exp:                   int32(src.Exp),
		Level:                 int32(src.Level),
		JoinPolicy:            src.JoinPolicy,
		ViceUserIds:           make([]cms.FUserId, len(src.ViceUserIds)),
		GuildBulkNo:           src.BulkNo,
		BulkPrice:             int32(src.BulkPrice),
		BulkDailyResetCounter: int32(src.BulkDailyResetCounter),
		EmblemNo:              src.EmblemNo,
		Members:               make([]co.FGuildMember, len(src.Members)),
		Applicants:            make([]co.FGuildMember, len(src.Applicants)),
	}

	copy(dst.ViceUserIds, src.ViceUserIds)

	i := 0
	for memberId := range src.Members {
		lookup.GetGuildMember(memberId, &dst.Members[i])
		if negoPrice, ok := src.BulkNegoPrices[memberId]; ok {
			dst.Members[i].BulkNegoPrice = int32(negoPrice)
		} else {
			dst.Members[i].BulkNegoPrice = -1
		}

		if buyPrice, ok := src.BulkBuyPrices[memberId]; ok {
			dst.Members[i].BulkBuyPrice = int32(buyPrice)
		}
		i++
	}
	i = 0
	for applicantId := range src.Applicants {
		lookup.GetGuildMember(applicantId, &dst.Applicants[i])
		i++
	}

	return dst
}

func pickBulk(guildLevel int) cms.FGuildBulkNo {
	noes := []cms.FGuildBulkNo{}
	weights := []int32{}

	for _, bulk := range cms.GuildBulkArr {
		if int(bulk.GuildLevelMin) <= guildLevel && int(bulk.GuildLevelMax) >= guildLevel {
			noes = append(noes, bulk.No)
			weights = append(weights, bulk.Weight)
		}
	}

	rng := random.NewUnlocked()
	index := rng.Index(weights)
	no := noes[index]
	return no
}

func calcBulkStartPrice(bulkRow *cms.FGuildBulkRow, memberCount int32) int32 {
	startPrice := bulkRow.DefaultPrice
	if memberCount > bulkRow.DefaultPriceMember {
		startPrice += bulkRow.PricePerMember * (memberCount - bulkRow.DefaultPriceMember)
	}

	return startPrice
}

func lockedCheckBulkResetCounter(guild *FGuild) *serr.FError {
	if guild == nil {
		return serr.New(serr.CodeGuildNotFound, nil)
	}

	curGuildDailyRc := world.ResetCounter(cms.ResetContentGuildDaily)
	if guild.BulkDailyResetCounter == curGuildDailyRc {
		return nil
	}

	// cashback, reset
	prevPrice := guild.BulkPrice
	for userId, price := range guild.BulkBuyPrices {
		cashback := 0
		if price > prevPrice {
			cashback = price - prevPrice
		}
		if err := wdb.UpdateUserGuildBulkReset(userId, cashback); err != nil {
			return serr.New(serr.CodeGeneral, err)
		}
	}

	guild.BulkDailyResetCounter = curGuildDailyRc
	guild.BulkNegoPrices = make(map[cms.FUserId]int)
	guild.BulkBuyPrices = map[cms.FUserId]int{}

	guild.BulkNo = pickBulk(guild.Level)
	bulkRow := cms.GuildBulk[guild.BulkNo]

	// 액티브 멤버 수를 계산하여 공동 구매 시작 가격을 설정
	activeMemberCount, err := wdb.GetGuildActiveMemberCount(guild.GuildId)
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}
	guild.BulkPrice = int(calcBulkStartPrice(bulkRow, activeMemberCount))

	// update reset counter, price
	if err := wdb.UpdateGuildBulk(guild.GuildId, guild.BulkNo, guild.BulkPrice, curGuildDailyRc); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	zapper.Info("Guild bulk daily reset completed",
		"GuildId", guild.GuildId,
		"BulkNo", guild.BulkNo,
		"PrevPrice", prevPrice,
		"NewPrice", guild.BulkPrice,
		"GuildLevel", guild.Level,
		"Rc", curGuildDailyRc,
		"ActiveMemberCount", activeMemberCount)

	return nil
}

func fixGuildViceUsersOnInit(guild *FGuild) {
	shouldUpdate := false
	cleanedViceUserIds := []cms.FUserId{}

	for _, viceUserId := range guild.ViceUserIds {
		if _, ok := guild.Members[viceUserId]; !ok {
			shouldUpdate = true
			zapper.Warn("Guild vice user is not a member",
				"GuildId", guild.GuildId, "UserId", int(viceUserId))
			continue
		}

		cleanedViceUserIds = append(cleanedViceUserIds, viceUserId)
	}

	if !shouldUpdate {
		return
	}

	guild.ViceUserIds = cleanedViceUserIds

	if err := wdb.UpdateGuildViceUsers(guild.GuildId, guild.ViceUserIds); err != nil {
		zapper.Error("Failed to update guild vice users on init",
			"GuildId", guild.GuildId, "Error", err)
	}
}
*/
