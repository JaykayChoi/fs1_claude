package provider

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"slices"
	"sync"
	"time"
)

type fSaveArenaCombatFn = func(userId, oppId cms.FUserId, clusterId cms.FClusterId,
	resetCounter, myScore, oppScore int, myRecord, oppRecord []byte) error

type IClusterProvider[T wdb.IClusterRank] interface {
	SetInitialized()
	IsInitialized() bool
	InitCluster(clusterId cms.FClusterId, resetCounter int, ranking []T) []T
	RefreshCluster(clusterId cms.FClusterId, resetCounter int) []T
}

type IArenaCombatYard interface {
	RankingType() cms.ERankingType
	ClusterId() cms.FClusterId
	UserId() cms.FUserId
	OppId() cms.FUserId
	ResetCounter() int
	CalcNewScores(user, opponent *wdb.FClusterRank,
		isOppProtected bool) (*co.FArenaRecord, *co.FArenaRecord)
}

type FCluster struct {
	ClusterId            cms.FClusterId
	ResetCounter         int
	Ranking              []*wdb.FClusterRank
	PendingRegistrations map[cms.FUserId]*wdb.FClusterRank
}

type FClusterProvider struct {
	isInitialized     bool
	rtype             cms.ERankingType
	mutex             sync.RWMutex
	clusters          map[cms.FClusterId]*FCluster
	users             map[cms.FUserId]*wdb.FClusterRank
	userRecords       map[cms.FUserId][]co.FArenaRecord
	saveCombatArenaFn fSaveArenaCombatFn
}

func NewClusterProvider(rtype cms.ERankingType) *FClusterProvider {
	var saveCombatArenaFn fSaveArenaCombatFn
	switch rtype {
	case cms.RankingTypeArenaGirlWeekly:
		saveCombatArenaFn = wredis.SaveGirlArenaCombat
	case cms.RankingTypeArenaLordWeekly:
		saveCombatArenaFn = wredis.SaveLordArenaCombat
	default:
		zapper.Error("Unknown ranking type for cluster provider", "RankingType", rtype)
		return nil
	}

	return &FClusterProvider{
		rtype:             rtype,
		clusters:          make(map[cms.FClusterId]*FCluster),
		users:             make(map[cms.FUserId]*wdb.FClusterRank),
		userRecords:       make(map[cms.FUserId][]co.FArenaRecord),
		saveCombatArenaFn: saveCombatArenaFn,
	}
}

func CmpClusterRank(a, b *wdb.FClusterRank) int {
	if a.Score > b.Score {
		return -1
	}
	if a.Score < b.Score {
		return 1
	}
	if a.WinTime.Before(b.WinTime) {
		return -1
	}
	return 1
}

func NewClusterRank(base *wdb.FBaseClusterRank) *wdb.FClusterRank {
	userId := cms.FUserId(base.Uint32Id)

	rank := &wdb.FClusterRank{
		FBaseClusterRank: base,
		UserId:           userId,
	}

	return rank
}

// fill except the rank
func NewClusterRankWith(userId cms.FUserId, store *genv.FStore,
	score int, combatPower float64) *wdb.FClusterRank {
	base := &wdb.FBaseClusterRank{
		Uint32Id: uint32(userId),
		Score:    float64(score),
	}

	myHero := store.Hero
	guildId := myHero.UserGuild.GuildId

	guildFields := genv.GGetRankGuildFields(guildId)

	if guildFields == nil {
		// no guild, default zero values for guild fields
		return &wdb.FClusterRank{
			FBaseClusterRank: base,
			UserId:           userId,
			ServerId:         myHero.RegServer.ServerId,
			Nickname:         store.UserProfile.Name,
			CombatPower:      combatPower,
			WinTime:          time.Now(),
		}
	}

	rank := &wdb.FClusterRank{
		FBaseClusterRank: base,
		UserId:           userId,
		ServerId:         myHero.RegServer.ServerId,
		GuildId:          guildId,
		GuildName:        guildFields.GuildName,
		GuildEmblemNo:    guildFields.GuildEmblemNo,
		Nickname:         store.UserProfile.Name,
		CombatPower:      combatPower,
		WinTime:          time.Now(),
	}

	return rank
}

func CloneClusterRank(src *wdb.FClusterRank) *wdb.FClusterRank {
	dstVal := *src
	baseVal := *src.FBaseClusterRank
	dstVal.FBaseClusterRank = &baseVal
	return &dstVal
}

func (this *FClusterProvider) SetInitialized() {
	this.isInitialized = true
}

func (this *FClusterProvider) IsInitialized() bool {
	return this.isInitialized
}

func (this *FClusterProvider) InitCluster(clusterId cms.FClusterId, resetCounter int,
	ranking []*wdb.FClusterRank) []*wdb.FClusterRank {
	clone := sortRankCloneClusterRanking(ranking)

	cluster := &FCluster{
		ClusterId:            clusterId,
		ResetCounter:         resetCounter,
		Ranking:              ranking,
		PendingRegistrations: make(map[cms.FUserId]*wdb.FClusterRank),
	}

	this.mutex.Lock()
	defer this.mutex.Unlock()

	this.clusters[clusterId] = cluster

	for _, v := range cluster.Ranking {
		this.users[v.UserId] = v
		this.userRecords[v.UserId] = getArenaRecords(v.UserId, this.rtype, resetCounter)
	}

	return clone
}

func (this *FClusterProvider) RefreshCluster(clusterId cms.FClusterId,
	resetCounter int) []*wdb.FClusterRank {

	this.mutex.Lock()

	cluster, ok := this.clusters[clusterId]
	if !ok {
		this.mutex.Unlock()
		return []*wdb.FClusterRank{}
	}

	if cluster.ResetCounter != resetCounter {
		this.resetCluster(cluster, resetCounter)
		this.mutex.Unlock()
		return []*wdb.FClusterRank{}
	}

	src := cluster.Ranking
	dst := cloneClusterRanking(src)

	this.mutex.Unlock()

	sortRankClusterRanking(dst)

	return dst
}

func (this *FClusterProvider) Register(clusterId cms.FClusterId, resetCounter int,
	rank *wdb.FClusterRank) {

	this.mutex.Lock()
	defer this.mutex.Unlock()

	cluster, ok := this.clusters[clusterId]
	if !ok {
		zapper.Error("Arena has no cluster to register",
			"ClusterId", clusterId, "UserId", int(rank.UserId))
		return
	}

	if resetCounter <= cluster.ResetCounter {
		if _, exists := this.users[rank.UserId]; exists {
			zapper.Warn("Arena user already registered",
				"ClusterId", clusterId, "UserId", int(rank.UserId))
			return
		}

		this.users[rank.UserId] = rank
		this.userRecords[rank.UserId] = []co.FArenaRecord{}
		cluster.Ranking = append(cluster.Ranking, rank)

		zapper.Info("Arena user registered", "RankingType", this.rtype,
			"ClusterId", clusterId, "ServerId", int(rank.ServerId),
			"UserId", int(rank.UserId), "Nickname", rank.Nickname)

		return
	}

	cluster.PendingRegistrations[rank.UserId] = rank
	zapper.Warn("Arena user registered to pending",
		"ClusterId", clusterId, "UserId", int(rank.UserId))
}

func (this *FClusterProvider) SaveArenaCombat(yard IArenaCombatYard) error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	cluster, ok := this.clusters[yard.ClusterId()]
	if !ok {
		return fmt.Errorf("no cluster to save for %v", yard.ClusterId())
	}

	if yard.ResetCounter() != cluster.ResetCounter {
		return fmt.Errorf("reset counter mismatch for %v", yard.ClusterId())
	}

	user, ok := this.users[yard.UserId()]
	if !ok {
		return fmt.Errorf("no user to save for %v", yard.UserId())
	}

	userRecords, ok := this.userRecords[yard.UserId()]
	if !ok {
		return fmt.Errorf("no user records to save for %v", yard.UserId())
	}

	opponent, ok := this.users[yard.OppId()]
	if !ok {
		return fmt.Errorf("no opponent to save for %v", yard.OppId())
	}

	oppRecords, ok := this.userRecords[yard.OppId()]
	if !ok {
		return fmt.Errorf("no opponent records to save for %v", yard.OppId())
	}

	isOppProtected := (len(oppRecords) == 0)

	myRecord, oppRecord := yard.CalcNewScores(user, opponent, isOppProtected)

	userRecords = append(userRecords, *myRecord)

	myJson, err := json.Marshal(userRecords)
	if err != nil {
		return fmt.Errorf("cannot marshal my arena record: %w", err)
	}

	myScore := int(myRecord.MyScoreDiff.NewScore)

	var oppJson []byte
	var oppScore int
	if !isOppProtected {
		var err error
		oppRecords = append(oppRecords, *oppRecord)

		oppJson, err = json.Marshal(oppRecords)
		if err != nil {
			return fmt.Errorf("cannot marshal opponent arena record: %w", err)
		}

		oppScore = int(oppRecord.MyScoreDiff.NewScore)
	}

	if err := this.saveCombatArenaFn(
		yard.UserId(),
		yard.OppId(),
		yard.ClusterId(),
		yard.ResetCounter(),
		myScore,
		oppScore,
		myJson,
		oppJson,
	); err != nil {
		return fmt.Errorf("cannot save arena combat to redis: %w", err)
	}

	user.Score = float64(myScore)
	user.WinTime = time.Now()
	this.userRecords[yard.UserId()] = userRecords

	if !isOppProtected {
		opponent.Score = float64(oppScore)
		this.userRecords[yard.OppId()] = oppRecords
	}

	return nil
}

func (this *FClusterProvider) GetArenaRecords(userId cms.FUserId) []co.FArenaRecord {
	this.mutex.RLock()
	defer this.mutex.RUnlock()

	records, ok := this.userRecords[userId]
	if !ok {
		return []co.FArenaRecord{}
	}

	clone := make([]co.FArenaRecord, len(records))
	copy(clone, records)
	return clone
}

func (this *FClusterProvider) UpdateUserNickname(s *session.FSession) error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	user, ok := this.users[s.UserId()]
	if !ok {
		return fmt.Errorf("no user found for %v", s.UserId())
	}

	user.Nickname = s.Store().UserProfile.Name

	return nil
}

func (this *FClusterProvider) UpdateUserCombatPower(s *session.FSession) error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	user, ok := this.users[s.UserId()]
	if !ok {
		return fmt.Errorf("no user found for %v", s.UserId())
	}

	myHero := s.Store().Hero
	switch this.rtype {
	case cms.RankingTypeArenaGirlWeekly:
		user.CombatPower = myHero.GirlCombatPower
	case cms.RankingTypeArenaLordWeekly:
		user.CombatPower = myHero.LordCombatPower
	}

	return nil
}

func (this *FClusterProvider) UpdateUserChatProfile(s *session.FSession) error {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	user, ok := this.users[s.UserId()]
	if !ok {
		return fmt.Errorf("no user found for %v", s.UserId())
	}

	user.ChatProfileImageNo = s.ChatProfileImageNo()

	return nil
}

func (this *FClusterProvider) UpdateUserGuild(guild *genv.FRankUserGuild) error {

	this.mutex.Lock()
	defer this.mutex.Unlock()

	user, ok := this.users[guild.UserId]
	if !ok {
		return nil
	}

	if guild.FRankGuildFields == nil || guild.GuildId.IsInvalid() {
		user.GuildId = cms.GuildIdInvalid
		user.GuildName = ""
		user.GuildEmblemNo = cms.GuildEmblemNoInvalid
		return nil
	}

	user.GuildId = guild.GuildId
	user.GuildName = guild.GuildName
	user.GuildEmblemNo = guild.GuildEmblemNo

	return nil
}

func (this *FClusterProvider) resetCluster(cluster *FCluster, resetCounter int) {
	for _, v := range cluster.Ranking {
		delete(this.users, v.UserId)
		delete(this.userRecords, v.UserId)
	}

	cluster.Ranking = make([]*wdb.FClusterRank, 0, len(cluster.Ranking))
	cluster.ResetCounter = resetCounter

	for _, v := range cluster.PendingRegistrations {
		this.users[v.UserId] = v
		this.userRecords[v.UserId] = []co.FArenaRecord{}
		cluster.Ranking = append(cluster.Ranking, v)

		zapper.Info("Arena user registered after waiting", "RankingType", this.rtype,
			"ClusterId", cluster.ClusterId, "ServerId", int(v.ServerId),
			"UserId", int(v.UserId), "Nickname", v.Nickname)

	}

	cluster.PendingRegistrations = make(map[cms.FUserId]*wdb.FClusterRank)
}

func cloneClusterRanking(src []*wdb.FClusterRank) []*wdb.FClusterRank {
	dst := make([]*wdb.FClusterRank, len(src))
	for i, v := range src {
		dst[i] = CloneClusterRank(v)
	}
	return dst
}

func sortRankCloneClusterRanking(src []*wdb.FClusterRank) []*wdb.FClusterRank {
	sortRankClusterRanking(src)

	dst := make([]*wdb.FClusterRank, len(src))
	for i, v := range src {
		dst[i] = CloneClusterRank(v)
	}

	return dst
}

func sortRankClusterRanking(src []*wdb.FClusterRank) {
	slices.SortFunc(src, CmpClusterRank)

	for i, v := range src {
		v.Rank = i + 1
	}
}

func getArenaRecords(userId cms.FUserId,
	rtype cms.ERankingType, resetCounter int) []co.FArenaRecord {

	records := []co.FArenaRecord{}

	val, err := wredis.GetArenaRecords(userId, rtype, resetCounter)
	if err != nil {
		zapper.Warn("Failed to get arena records", "UserId", int(userId),
			"RankingType", rtype.String(), "Error", err)
		return records
	}

	if len(val) == 0 {
		return records
	}

	raw := json.RawMessage(val)
	if err := json.Unmarshal(raw, &records); err != nil {
		zapper.Warn("Failed to unmarshal arena records", "UserId", int(userId),
			"RankingType", rtype.String(), "Error", err)
	}

	return records
}
*/
