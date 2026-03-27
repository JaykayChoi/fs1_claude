package lookup

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"os"
	"runtime"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/go-playground/validator/v10"
)

type FPlayer struct {
	co.FLookupBasic
	Preset  json.RawMessage
	Talent  json.RawMessage
	Mastery json.RawMessage // weapon mastery
	Equip   json.RawMessage
	Skill   json.RawMessage
	Job     json.RawMessage
	Mate    json.RawMessage
	Dg      json.RawMessage
	Maseki  json.RawMessage
}

type fDecodeParam struct {
	field        string
	val          string
	isIdentified bool // identified that stored redis value follows the current schema
	dbCtx        *wdb.FLookupCtx
}

type fDecodePlayerFieldFn func(*fDecodeParam, *FPlayer) error
type fGetDbPlayerFieldFn[T any] func(*wdb.FLookupCtx, T) error

type fPlayerBasicField struct {
	field           string
	valEncoder      func(*genv.FStore) interface{}
	valDecoder      fDecodePlayerFieldFn
	valBasicEncoder func(*co.FLookupBasic) interface{}
}

type fPlayerComplexField struct {
	field      string
	flag       int
	valEncoder func(*genv.FStore) ([]byte, error)
	valDecoder fDecodePlayerFieldFn
}

type fRestoreFieldJob struct {
	field    string
	userId   cms.FUserId
	serverId cms.FServerId
	nickname string
}

var gAllPlayerFields []string // gDbSyncPlayerFields + gMarshaledPlayerFields
var gAllPlayerDecoders []fDecodePlayerFieldFn

var gPlayerBasicFields = [...]fPlayerBasicField{
	{wredis.GNicknameField, encPlayerNickname, decPlayerNickname, encBasicPlayerNickname},
	{wredis.GServerIdField, encPlayerServerId, decPlayerServerId, encBasicPlayerServerId},
	{wredis.GServerFlagField, encPlayerServerFlag, decPlayerServerFlag, encBasicPlayerServerFlag},
	{wredis.GLvField, encPlayerLv, decPlayerLv, encBasicPlayerLv},
	{wredis.GGirlCombatPowerField, encPlayerGirlCombatPower, decPlayerGirlCombatPower, encBasicPlayerGirlCombatPower},
	{wredis.GLordCombatPowerField, encPlayerLordCombatPower, decPlayerLordCombatPower, encBasicPlayerLordCombatPower},
	{wredis.GChatProfileImageNoField, encPlayerCpin, decPlayerCpin, encBasicPlayerCpin},
	{wredis.GGuildIdField, encPlayerGuildId, decPlayerGuildId, encBasicPlayerGuildId},
	{wredis.GLastLogoutUsField, encPlayerLastLogoutUs, decPlayerLastLogoutUs, encBasicPlayerLastLogoutUs},
}

var gPlayerComplexFields = [...]fPlayerComplexField{
	{"preset", genv.HeroStatFlagCp, encPlayerPreset, decPlayerPreset},
	{"talent", genv.HeroStatFlagTalent, encPlayerTalent, decPlayerTalent},
	{"mastery", genv.HeroStatFlagMastery, encPlayerMastery, decPlayerMastery},
	{"equip", genv.HeroStatFlagEquip, encPlayerEquip, decPlayerEquip},
	{"skill", genv.HeroStatFlagSkill, encPlayerSkill, decPlayerSkill},
	{"job", genv.HeroStatFlagJob, encPlayerJob, decPlayerJob},
	{"mate", genv.HeroStatFlagMate, encPlayerMate, decPlayerMate},
	{"dg", genv.HeroStatFlagDg, encPlayerDg, decPlayerDg},
	{"maseki", genv.HeroStatFlagMaseki, encPlayerMaseki, decPlayerMaseki},
}

var gPlayerBasicFieldNames []string
var gPlayerComplexFieldNames []string

var gIdentifiedPlayers sync.Map
var gValidate *validator.Validate

func Init() error {
	gValidate = validator.New(validator.WithRequiredStructEnabled())

	if len(wdb.GLookupBasicFields) != len(gPlayerBasicFields) {
		return fmt.Errorf("unexpected count of db lookup fields: %d expected %d",
			len(wdb.GLookupBasicFields), len(gPlayerBasicFields))
	}

	for i, v := range gPlayerBasicFields {
		if wdb.GLookupBasicFields[i] != v.field {
			dbField := wdb.GLookupBasicFields[i]
			redisField := v.field
			if strings.HasSuffix(dbField, "_dt") && strings.HasSuffix(redisField, "_us") {
				// e.g. last_logout_dt -> last_logout_us
				if dbField[:len(dbField)-3] != redisField[:len(redisField)-3] {
					return fmt.Errorf("invalid player lookup field: %s", v.field)
				}
			} else {
				return fmt.Errorf("invalid player lookup field: %s", v.field)
			}
		}
		gPlayerBasicFieldNames = append(gPlayerBasicFieldNames, v.field)
		gAllPlayerFields = append(gAllPlayerFields, v.field)
		gAllPlayerDecoders = append(gAllPlayerDecoders, v.valDecoder)
	}

	for _, v := range gPlayerComplexFields {
		gPlayerComplexFieldNames = append(gPlayerComplexFieldNames, v.field)
		gAllPlayerFields = append(gAllPlayerFields, v.field)
		gAllPlayerDecoders = append(gAllPlayerDecoders, v.valDecoder)
	}

	return nil
}

// except for stat
func SaveAll(s genv.ISession) error {
	return saveAll(s.UserId(), s.Store())
}

func SaveDirtyComplexFields(s genv.ISession) error {
	store := s.Store()
	flags := store.Hero.DirtyStatFlags

	if flags == 0 || flags == genv.HeroStatFlagBase {
		return nil
	}

	args := make([]interface{}, 0, len(gPlayerComplexFields)*2)

	for _, v := range gPlayerComplexFields {
		if v.flag&flags == 0 {
			continue
		}
		if msg, err := v.valEncoder(store); err != nil {
			return err
		} else {
			args = append(args, v.field, msg)
		}
	}

	return wredis.HSet(wredis.MakeHeroKey(s.UserId()), args...)
}

func SaveStat(userId cms.FUserId, myHero *genv.FHero) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GLvField, myHero.LvRow.Lv)
}

func SaveNickname(userId cms.FUserId, nickname string) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GNicknameField, nickname)
}

func SaveChatProfileImageNo(userId cms.FUserId, cpin cms.FChatProfileImageNo) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GChatProfileImageNoField, int(cpin))
}

func SaveGuildId(userId cms.FUserId, guildId cms.FGuildId) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GGuildIdField, int(guildId))
}

func SaveLastLogoutUs(userId cms.FUserId, logoutTime time.Time) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GLastLogoutUsField, int(logoutTime.Unix()))
}

func SaveServerId(userId cms.FUserId, serverId cms.FServerId) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GServerIdField, int(serverId))
}

func SaveIntServerId(userId cms.FUserId, serverId int) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GServerIdField, serverId)
}

func SaveServerFlag(userId cms.FUserId, flag int8) error {
	return wredis.HSet(wredis.MakeHeroKey(userId), wredis.GServerFlagField, flag)
}

func SaveCombatPower(userId cms.FUserId, girlCombatPower, lordCombatPower float64) error {
	redisGirlCombatPower := fmt.Sprintf("%.0f", girlCombatPower)
	redisLordCombatPower := fmt.Sprintf("%.0f", lordCombatPower)

	return wredis.HSet(wredis.MakeHeroKey(userId),
		wredis.GGirlCombatPowerField, redisGirlCombatPower,
		wredis.GLordCombatPowerField, redisLordCombatPower,
	)
}

func SaveBasicPlayer(userId cms.FUserId, store *genv.FStore) error {
	args := make([]interface{}, 0, len(gPlayerBasicFields)*2)

	for _, v := range gPlayerBasicFields {
		args = append(args, v.field, v.valEncoder(store))
	}

	return wredis.HSet(wredis.MakeHeroKey(userId), args...)
}

func GetBasicPlayer(userId cms.FUserId) (*co.FLookupBasic, error) {
	vals, err := wredis.HMGet(wredis.MakeHeroKey(userId), gPlayerBasicFieldNames...)
	if err != nil {
		return nil, fmt.Errorf("get basic player from redis failed: %w", err)
	}

	if len(vals) != len(gPlayerBasicFieldNames) {
		return nil, fmt.Errorf("invalid values length: %d", len(vals))
	}

	player := &FPlayer{}
	param := &fDecodeParam{}

	for i, v := range gPlayerBasicFields {
		param.field = v.field
		param.val = vals[i]
		if err := v.valDecoder(param, player); err != nil {
			return recoverBasicPlayerFromDb(userId)
		}
	}

	return &player.FLookupBasic, nil
}

func GetGuildMember(userId cms.FUserId, member *co.FGuildMember) {
	member.UserId = userId

	player, err := GetBasicPlayer(userId)
	if err != nil {
		return
	}

	member.Nickname = player.Nickname
	member.Lv = int32(player.Lv)
	member.ChatProfileImageNo = player.ChatProfileImageNo
	member.IsOnline = session.IsOnlineByUserId(userId)
	member.LastLogoutUs = player.LastLogoutUs
}

func GetPlayer(userId cms.FUserId) (*FPlayer, error) {
	vals, err := wredis.HMGet(wredis.MakeHeroKey(userId), gAllPlayerFields...)
	if err != nil {
		return nil, fmt.Errorf("get player from redis failed: %w", err)
	}

	if len(vals) != len(gAllPlayerFields) {
		return nil, fmt.Errorf("player from redis has invalid values length: %d", len(vals))
	}

	_, isIdentified := gIdentifiedPlayers.Load(userId)
	player := &FPlayer{}
	param := &fDecodeParam{
		isIdentified: isIdentified,
		dbCtx: &wdb.FLookupCtx{
			UserId: userId,
		},
	}

	for i := 0; i < len(gAllPlayerDecoders); {
		fn := gAllPlayerDecoders[i]
		param.field = gAllPlayerFields[i]
		param.val = vals[i]
		if err := fn(param, player); err != nil {
			if i < len(gPlayerBasicFields) {
				if basicPlayer, err := recoverBasicPlayerFromDb(userId); err != nil {
					return nil, fmt.Errorf("get player failed: %w", err)
				} else {
					player.FLookupBasic = *basicPlayer
					i = len(gPlayerBasicFields)
					continue
				}
			}
			return nil, fmt.Errorf("decode complex field failed: %w", err)
		}
		i++
	}

	gIdentifiedPlayers.Store(userId, true)
	return player, nil
}

func recoverBasicPlayerFromDb(userId cms.FUserId) (*co.FLookupBasic, error) {
	player, err := wdb.LookupBasic(userId)
	if err != nil {
		return nil, fmt.Errorf("recover failed to lookup db: %w", err)
	}

	args := make([]interface{}, 0, len(gPlayerBasicFields)*2)

	for _, v := range gPlayerBasicFields {
		args = append(args, v.field, v.valBasicEncoder(player))
	}

	if err := wredis.HSet(wredis.MakeHeroKey(userId), args...); err != nil {
		return nil, fmt.Errorf("recover failed to run redis hset: %w", err)
	}

	return player, nil
}

func saveAll(userId cms.FUserId, store *genv.FStore) error {
	args := make([]interface{}, 0, len(gAllPlayerFields)*2)

	for _, v := range gPlayerBasicFields {
		args = append(args, v.field, v.valEncoder(store))
	}

	for _, v := range gPlayerComplexFields {
		if msg, err := v.valEncoder(store); err != nil {
			return err
		} else {
			args = append(args, v.field, msg)
		}
	}

	return wredis.HSet(wredis.MakeHeroKey(userId), args...)
}

func encPlayerNickname(store *genv.FStore) interface{} {
	return store.UserProfile.Name
}

func encPlayerServerId(store *genv.FStore) interface{} {
	return int(store.Hero.RegServer.ServerId)
}

func encPlayerServerFlag(store *genv.FStore) interface{} {
	return store.Hero.RegServer.ServerFlag
}

func encPlayerLv(store *genv.FStore) interface{} {
	return store.Hero.LvRow.Lv
}

func encPlayerGirlCombatPower(store *genv.FStore) interface{} {
	return fmt.Sprintf("%.0f", store.Hero.GirlCombatPower)
}

func encPlayerLordCombatPower(store *genv.FStore) interface{} {
	return fmt.Sprintf("%.0f", store.Hero.LordCombatPower)
}

func encPlayerCpin(store *genv.FStore) interface{} {
	return int(store.UserProfile.ChatProfileImageRow.No)
}

func encPlayerGuildId(store *genv.FStore) interface{} {
	return int(store.Hero.UserGuild.GuildId)
}

func encPlayerLastLogoutUs(store *genv.FStore) interface{} {
	return int(store.Hero.LastLogoutTime.Unix())
}

func encBasicPlayerNickname(player *co.FLookupBasic) interface{} {
	return player.Nickname
}

func encBasicPlayerServerId(player *co.FLookupBasic) interface{} {
	return int(player.ServerId)
}

func encBasicPlayerServerFlag(player *co.FLookupBasic) interface{} {
	return player.ServerFlag
}

func encBasicPlayerLv(player *co.FLookupBasic) interface{} {
	return player.Lv
}

func encBasicPlayerGirlCombatPower(player *co.FLookupBasic) interface{} {
	return fmt.Sprintf("%.0f", player.GirlCombatPower)
}

func encBasicPlayerLordCombatPower(player *co.FLookupBasic) interface{} {
	return fmt.Sprintf("%.0f", player.LordCombatPower)
}

func encBasicPlayerCpin(player *co.FLookupBasic) interface{} {
	return int(player.ChatProfileImageNo)
}

func encBasicPlayerGuildId(player *co.FLookupBasic) interface{} {
	return int(player.GuildId)
}

func encBasicPlayerLastLogoutUs(player *co.FLookupBasic) interface{} {
	return int(player.LastLogoutUs)
}

func encPlayerComplex[T any](field string, obj T) ([]byte, error) {
	if err := gValidate.Struct(obj); err != nil {
		return nil, fmt.Errorf("validate %s: %v", field, err)
	}

	return json.Marshal(obj)
}

func encPlayerPreset(store *genv.FStore) ([]byte, error) {
	myHero := store.Hero

	preset := &co.FLookupPreset{
		CombatPresets: genv.ToProtoCombatPresets(myHero.CombatPreset),
		CpContents:    myHero.CpContents,
	}

	return encPlayerComplex("preset", preset)
}

func encPlayerTalent(store *genv.FStore) ([]byte, error) {
	myHero := store.Hero

	talent := &co.FLookupTalent{
		TalentPresets: genv.ToProtoTalentPresets(myHero.TalentStatus.PresetInfo.TalentPresets),
		DarkLv:        int32(myHero.DarkLv),
	}

	return encPlayerComplex("talent", talent)
}

func encPlayerMastery(store *genv.FStore) ([]byte, error) {
	myHero := store.Hero
	myInven := store.Inven

	myHuntTrainingInfo := store.HuntContent.TrainingInfo

	mastery := &co.FLookupMastery{
		WmSlots:            genv.ToProtoWeaponMastery(myHero.WeaponMastery),
		LumiPresets:        myHero.Lumi.Presets[:],
		HuntTraining:       myHuntTrainingInfo.ToProto(),
		DpTransformedItems: container.MapKeyToSlice(myInven.DpTransformedItems),
		Collection:         container.MapToSlice(myHero.Collection.Entries),
	}

	return encPlayerComplex("mastery", mastery)
}

func encPlayerEquip(store *genv.FStore) ([]byte, error) {
	myHero := store.Hero

	equip := &co.FLookupEquip{
		Slots: genv.ToProtoEquip(myHero.Equip),
		Items: container.MapToSliceFunc(store.Inven.MapByEquipNo, genv.ToProtoLvItem),
	}

	return encPlayerComplex("equip", equip)
}

func encPlayerSkill(store *genv.FStore) ([]byte, error) {
	myHero := store.Hero

	skill := &co.FLookupSkill{
		Presets: genv.ToProtoSkillPresets(*myHero.SkillPresets),
		Items:   container.MapToSliceFunc(store.Inven.MapBySkillItemNo, genv.ToProtoLvItem),
	}

	return encPlayerComplex("skill", skill)
}

func encPlayerJob(store *genv.FStore) ([]byte, error) {
	job := &co.FLookupJob{
		GirlJobNo:      store.Job.GirlJobRow.No,
		LordJobNo:      store.Job.LordJobRow.No,
		AwakEntries:    genv.ToProtoAwakEntries(store.JobAwak),
		AwakAttrGroups: genv.ToProtoAwakGroups(store.JobAwak.Groups),
	}

	return encPlayerComplex("job", job)
}

func encPlayerMate(store *genv.FStore) ([]byte, error) {
	mate := &co.FLookupMate{
		Lv:      store.MateReg.LvRow.Lv,
		DuelLv:  int32(store.MateReg.DuelLv),
		Presets: genv.ToProtoMatePresets(store.MateReg.Presets[:]),
		Mates:   genv.ToProtoViewMates(store.Inven.MapByMateNo),
		Skills:  container.MapToSliceFunc(store.Inven.MapByMateSkillNo, genv.ToProtoLvItem),
	}

	return encPlayerComplex("mate", mate)
}

func encPlayerDg(store *genv.FStore) ([]byte, error) {
	dg := &co.FLookupDg{
		Trainings:  genv.ToProtoTrainings(store.Dungeon.Trainings),
		Facilities: genv.ToProtoFacilities(store.Dungeon.Facilities),
		Shelter:    store.Dungeon.Shelter.ToProto(),
	}

	return encPlayerComplex("dg", dg)
}

func encPlayerMaseki(store *genv.FStore) ([]byte, error) {
	myMa := store.Hero.MasekiAlchemy
	maseki := &co.FLookupMaseki{
		AlchemyGrade: int32(myMa.Grade),
		AlchemyLv:    int32(myMa.Lv),
		AlchemyStep:  int32(myMa.Step),
		Presets:      genv.ToProtoViewMasekiPresets(store.Hero.MasekiPresets.Presets[:]),
	}

	return encPlayerComplex("maseki", maseki)
}

func decPlayerNickname(param *fDecodeParam, player *FPlayer) error {
	if len(param.val) == 0 {
		return fmt.Errorf("empty nickname")
	}

	player.Nickname = param.val
	return nil
}

func decPlayerServerId(param *fDecodeParam, player *FPlayer) error {
	if sid, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis server_id to int: %w", err)
	} else {
		player.ServerId = cms.FServerId(sid)
	}
	return nil
}

func decPlayerServerFlag(param *fDecodeParam, player *FPlayer) error {
	if sflag, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis server_flag to int: %w", err)
	} else {
		player.ServerFlag = int8(sflag)
	}
	return nil
}

func decPlayerLv(param *fDecodeParam, player *FPlayer) error {
	if lv, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis lv to int: %w", err)
	} else {
		player.Lv = int32(lv)
	}
	return nil
}

func decPlayerGirlCombatPower(param *fDecodeParam, player *FPlayer) error {
	if cp, err := strconv.ParseFloat(param.val, 64); err != nil {
		return fmt.Errorf("redis combat_power to float64: %w", err)
	} else {
		player.GirlCombatPower = cp
	}
	return nil
}

func decPlayerLordCombatPower(param *fDecodeParam, player *FPlayer) error {
	if cp, err := strconv.ParseFloat(param.val, 64); err != nil {
		return fmt.Errorf("redis combat_power to float64: %w", err)
	} else {
		player.LordCombatPower = cp
	}
	return nil
}

func decPlayerCpin(param *fDecodeParam, player *FPlayer) error {
	if cpin, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis chat_profile_image_no to int: %w", err)
	} else {
		player.ChatProfileImageNo = cms.FChatProfileImageNo(cpin)
	}
	return nil
}

func decPlayerGuildId(param *fDecodeParam, player *FPlayer) error {
	if gid, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis guild_id to int: %w", err)
	} else {
		player.GuildId = cms.FGuildId(gid)
	}
	return nil
}

func decPlayerLastLogoutUs(param *fDecodeParam, player *FPlayer) error {
	if lastLogoutUs, err := strconv.Atoi(param.val); err != nil {
		return fmt.Errorf("redis last_logout_us to int: %w", err)
	} else {
		player.LastLogoutUs = cms.FI64Id(lastLogoutUs)
	}
	return nil
}

func decPlayerComplex[T any](param *fDecodeParam, obj T,
	dbFn fGetDbPlayerFieldFn[T]) (json.RawMessage, error) {

	raw := json.RawMessage(param.val)
	if param.isIdentified {
		return raw, nil
	}

	if len(param.val) != 0 {
		if err := json.Unmarshal(raw, obj); err == nil {
			if err := gValidate.Struct(obj); err == nil {
				return raw, nil
			}
		}
	}

	if err := dbFn(param.dbCtx, obj); err != nil {
		return nil, fmt.Errorf("db lookup %s: %v", param.field, err)
	}

	if raw, err := encPlayerComplex(param.field, obj); err != nil {
		return nil, fmt.Errorf("encode to recover: %v", err)
	} else {
		if err := wredis.HSet(wredis.MakeHeroKey(param.dbCtx.UserId), param.field, raw); err != nil {
			return nil, fmt.Errorf("redis set %s: %v", param.field, err)
		}
		return raw, nil
	}
}

func decPlayerPreset(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupPreset{}, wdb.LookupPreset); err != nil {
		return err
	} else {
		player.Preset = raw
		return nil
	}
}

func decPlayerTalent(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupTalent{}, wdb.LookupTalent); err != nil {
		return err
	} else {
		player.Talent = raw
		return nil
	}
}

func decPlayerMastery(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupMastery{}, wdb.LookupMastery); err != nil {
		return err
	} else {
		player.Mastery = raw
		return nil
	}
}

func decPlayerEquip(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupEquip{}, wdb.LookupEquip); err != nil {
		return err
	} else {
		player.Equip = raw
		return nil
	}
}

func decPlayerSkill(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupSkill{}, wdb.LookupSkill); err != nil {
		return err
	} else {
		player.Skill = raw
		return nil
	}
}

func decPlayerJob(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupJob{}, wdb.LookupJob); err != nil {
		return err
	} else {
		player.Job = raw
		return nil
	}
}

func decPlayerMate(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupMate{}, wdb.LookupMate); err != nil {
		return err
	} else {
		player.Mate = raw
		return nil
	}
}

func decPlayerDg(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupDg{}, wdb.LookupDg); err != nil {
		return err
	} else {
		player.Dg = raw
		return nil
	}
}

func decPlayerMaseki(param *fDecodeParam, player *FPlayer) error {
	if raw, err := decPlayerComplex(param, &co.FLookupMaseki{}, wdb.LookupMaseki); err != nil {
		return err
	} else {
		player.Maseki = raw
		return nil
	}
}

func TryRestoreLookupFieldByCommandLine() error {
	if len(gconf.RestoreLookupField) == 0 {
		return nil
	}

	field := gconf.RestoreLookupField

	if field != "job" {
		return fmt.Errorf("unsupported restore_lookup field: %s", field)
	}

	start := time.Now()
	zapper.Info("Restoring redis lookup field from database", "Field", field)

	const query = `
	SELECT
		u.user_id,
		u.server_id,
		n.nickname
	FROM
		users u
	JOIN nicknames n ON u.user_id = n.user_id
	WHERE
		u.server_flag & 1 = 1
	`

	rows, err := wdb.GetDbe().Query(query)
	if err != nil {
		return err
	}
	defer rows.Close()

	count := 0

	parallel := runtime.NumCPU()
	jobCh := make(chan *fRestoreFieldJob, parallel)
	wg := sync.WaitGroup{}
	var pJobErr atomic.Pointer[error]

	for i := 0; i < parallel; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for job := range jobCh {
				err := restoreLookupField(job)
				if err != nil {
					pJobErr.Store(&err)
				}
			}
		}()
	}

	for rows.Next() {
		var uid, sid int
		var nickname string
		err = rows.Scan(&uid, &sid, &nickname)
		if err != nil {
			return err
		}

		serverId := cms.FServerId(sid)

		jobCh <- &fRestoreFieldJob{
			field:    field,
			userId:   cms.FUserId(uid),
			serverId: serverId,
			nickname: nickname,
		}

		count++

		if pJobErr.Load() != nil {
			break
		}
	}

	close(jobCh)
	wg.Wait()

	if err := pJobErr.Load(); err != nil {
		return *err
	}

	if err := rows.Err(); err != nil {
		return err
	}

	zapper.Info("Restored redis lookup field from database", "Field", field, "Count", count,
		"Duration", time.Since(start))

	os.Exit(0)

	return nil
}

func restoreLookupField(job *fRestoreFieldJob) error {
	// to prevent other programmers from mistake
	if job.field != "job" {
		return fmt.Errorf("unsupported restore_lookup field: %s", job.field)
	}

	obj := &co.FLookupJob{}
	dbFn := wdb.LookupJob
	dbCtx := &wdb.FLookupCtx{UserId: job.userId}

	if err := dbFn(dbCtx, obj); err != nil {
		return fmt.Errorf("db lookup %s for user_id %d nickname %s: %v",
			job.field, job.userId, job.nickname, err)
	}

	if raw, err := json.Marshal(obj); err != nil {
		return fmt.Errorf("encode to recover %s for user_id %d nickname %s: %v",
			job.field, job.userId, job.nickname, err)
	} else {
		if err := wredis.HSet(wredis.MakeHeroKey(job.userId), job.field, raw); err != nil {
			return fmt.Errorf("redis set %s for user_id %d nickname %s: %v",
				job.field, job.userId, job.nickname, err)
		}
		return nil
	}
}
*/
