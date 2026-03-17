package cms

import (
	"encoding/json"
	"fmt"
	"strconv"
)

// EAccountType is enumeration
type EAccountType uint8

const (
	AccountTypePlayer    EAccountType = 0
	AccountTypeDeveloper EAccountType = 1
	AccountTypeGm        EAccountType = 2
)
const AccountTypeMax EAccountType = 3

var gAccountTypeValues = map[string]EAccountType{
	"Player":    AccountTypePlayer,
	"Developer": AccountTypeDeveloper,
	"Gm":        AccountTypeGm,
}

var gAccountTypeNames = map[EAccountType]string{
	AccountTypePlayer:    "Player",
	AccountTypeDeveloper: "Developer",
	AccountTypeGm:        "Gm",
}

func (this EAccountType) String() string {
	if s, ok := gAccountTypeNames[this]; ok {
		return s
	}
	return "EAccountType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EAccountType) Set(name string) error {
	if e, ok := gAccountTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EAccountType: undefined enum name")
}

func (this EAccountType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EAccountType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidAccountType(val int32) bool {
	return val >= int32(AccountTypePlayer) && val < int32(AccountTypeMax)
}

// EAdvType is enumeration
type EAdvType uint8

const (
	AdvTypeHero EAdvType = 0
	AdvTypeMate EAdvType = 1
)
const AdvTypeMax EAdvType = 2

var gAdvTypeValues = map[string]EAdvType{
	"Hero": AdvTypeHero,
	"Mate": AdvTypeMate,
}

var gAdvTypeNames = map[EAdvType]string{
	AdvTypeHero: "Hero",
	AdvTypeMate: "Mate",
}

func (this EAdvType) String() string {
	if s, ok := gAdvTypeNames[this]; ok {
		return s
	}
	return "EAdvType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EAdvType) Set(name string) error {
	if e, ok := gAdvTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EAdvType: undefined enum name")
}

func (this EAdvType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EAdvType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidAdvType(val int32) bool {
	return val >= int32(AdvTypeHero) && val < int32(AdvTypeMax)
}

// EAreaStateType is enumeration
type EAreaStateType uint8

const (
	AreaStateTypeSafe     EAreaStateType = 0
	AreaStateTypeNeutral  EAreaStateType = 1
	AreaStateTypeConflict EAreaStateType = 2
)
const AreaStateTypeMax EAreaStateType = 3

var gAreaStateTypeValues = map[string]EAreaStateType{
	"Safe":     AreaStateTypeSafe,
	"Neutral":  AreaStateTypeNeutral,
	"Conflict": AreaStateTypeConflict,
}

var gAreaStateTypeNames = map[EAreaStateType]string{
	AreaStateTypeSafe:     "Safe",
	AreaStateTypeNeutral:  "Neutral",
	AreaStateTypeConflict: "Conflict",
}

func (this EAreaStateType) String() string {
	if s, ok := gAreaStateTypeNames[this]; ok {
		return s
	}
	return "EAreaStateType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EAreaStateType) Set(name string) error {
	if e, ok := gAreaStateTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EAreaStateType: undefined enum name")
}

func (this EAreaStateType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EAreaStateType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidAreaStateType(val int32) bool {
	return val >= int32(AreaStateTypeSafe) && val < int32(AreaStateTypeMax)
}

// EArenaCandiDiff is enumeration
type EArenaCandiDiff uint8

const (
	ArenaCandiDiffVeryEasy  EArenaCandiDiff = 0
	ArenaCandiDiffEasy      EArenaCandiDiff = 1
	ArenaCandiDiffNormal    EArenaCandiDiff = 2
	ArenaCandiDiffHard      EArenaCandiDiff = 3
	ArenaCandiDiffVeryHard  EArenaCandiDiff = 4
	ArenaCandiDiffVery2Hard EArenaCandiDiff = 5
)
const ArenaCandiDiffMax EArenaCandiDiff = 6

var gArenaCandiDiffValues = map[string]EArenaCandiDiff{
	"VeryEasy":  ArenaCandiDiffVeryEasy,
	"Easy":      ArenaCandiDiffEasy,
	"Normal":    ArenaCandiDiffNormal,
	"Hard":      ArenaCandiDiffHard,
	"VeryHard":  ArenaCandiDiffVeryHard,
	"Very2Hard": ArenaCandiDiffVery2Hard,
}

var gArenaCandiDiffNames = map[EArenaCandiDiff]string{
	ArenaCandiDiffVeryEasy:  "VeryEasy",
	ArenaCandiDiffEasy:      "Easy",
	ArenaCandiDiffNormal:    "Normal",
	ArenaCandiDiffHard:      "Hard",
	ArenaCandiDiffVeryHard:  "VeryHard",
	ArenaCandiDiffVery2Hard: "Very2Hard",
}

func (this EArenaCandiDiff) String() string {
	if s, ok := gArenaCandiDiffNames[this]; ok {
		return s
	}
	return "EArenaCandiDiff(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EArenaCandiDiff) Set(name string) error {
	if e, ok := gArenaCandiDiffValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EArenaCandiDiff: undefined enum name")
}

func (this EArenaCandiDiff) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EArenaCandiDiff) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidArenaCandiDiff(val int32) bool {
	return val >= int32(ArenaCandiDiffVeryEasy) && val < int32(ArenaCandiDiffMax)
}

// EAttributeType is enumeration
type EAttributeType uint8

const (
	AttributeTypeOwned    EAttributeType = 0
	AttributeTypeEquipped EAttributeType = 1
)
const AttributeTypeMax EAttributeType = 2

var gAttributeTypeValues = map[string]EAttributeType{
	"Owned":    AttributeTypeOwned,
	"Equipped": AttributeTypeEquipped,
}

var gAttributeTypeNames = map[EAttributeType]string{
	AttributeTypeOwned:    "Owned",
	AttributeTypeEquipped: "Equipped",
}

func (this EAttributeType) String() string {
	if s, ok := gAttributeTypeNames[this]; ok {
		return s
	}
	return "EAttributeType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EAttributeType) Set(name string) error {
	if e, ok := gAttributeTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EAttributeType: undefined enum name")
}

func (this EAttributeType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EAttributeType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidAttributeType(val int32) bool {
	return val >= int32(AttributeTypeOwned) && val < int32(AttributeTypeMax)
}

// EAttributeAssignType is enumeration
type EAttributeAssignType uint8

const (
	AttributeAssignTypeHero EAttributeAssignType = 0
	AttributeAssignTypeMate EAttributeAssignType = 1
	AttributeAssignTypeAll  EAttributeAssignType = 2
)
const AttributeAssignTypeMax EAttributeAssignType = 3

var gAttributeAssignTypeValues = map[string]EAttributeAssignType{
	"Hero": AttributeAssignTypeHero,
	"Mate": AttributeAssignTypeMate,
	"All":  AttributeAssignTypeAll,
}

var gAttributeAssignTypeNames = map[EAttributeAssignType]string{
	AttributeAssignTypeHero: "Hero",
	AttributeAssignTypeMate: "Mate",
	AttributeAssignTypeAll:  "All",
}

func (this EAttributeAssignType) String() string {
	if s, ok := gAttributeAssignTypeNames[this]; ok {
		return s
	}
	return "EAttributeAssignType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EAttributeAssignType) Set(name string) error {
	if e, ok := gAttributeAssignTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EAttributeAssignType: undefined enum name")
}

func (this EAttributeAssignType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EAttributeAssignType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidAttributeAssignType(val int32) bool {
	return val >= int32(AttributeAssignTypeHero) && val < int32(AttributeAssignTypeMax)
}

// EBuffDebuffType is enumeration
type EBuffDebuffType uint8

const (
	BuffDebuffTypeNeutralBuff   EBuffDebuffType = 0
	BuffDebuffTypeNeutralDebuff EBuffDebuffType = 1
	BuffDebuffTypeBuff          EBuffDebuffType = 2
	BuffDebuffTypeDebuff        EBuffDebuffType = 3
)
const BuffDebuffTypeMax EBuffDebuffType = 4

var gBuffDebuffTypeValues = map[string]EBuffDebuffType{
	"NeutralBuff":   BuffDebuffTypeNeutralBuff,
	"NeutralDebuff": BuffDebuffTypeNeutralDebuff,
	"Buff":          BuffDebuffTypeBuff,
	"Debuff":        BuffDebuffTypeDebuff,
}

var gBuffDebuffTypeNames = map[EBuffDebuffType]string{
	BuffDebuffTypeNeutralBuff:   "NeutralBuff",
	BuffDebuffTypeNeutralDebuff: "NeutralDebuff",
	BuffDebuffTypeBuff:          "Buff",
	BuffDebuffTypeDebuff:        "Debuff",
}

func (this EBuffDebuffType) String() string {
	if s, ok := gBuffDebuffTypeNames[this]; ok {
		return s
	}
	return "EBuffDebuffType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EBuffDebuffType) Set(name string) error {
	if e, ok := gBuffDebuffTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EBuffDebuffType: undefined enum name")
}

func (this EBuffDebuffType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EBuffDebuffType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidBuffDebuffType(val int32) bool {
	return val >= int32(BuffDebuffTypeNeutralBuff) && val < int32(BuffDebuffTypeMax)
}

// EChatCategoryType is enumeration
type EChatCategoryType uint8

const (
	ChatCategoryTypeSystem  EChatCategoryType = 0
	ChatCategoryTypeServer  EChatCategoryType = 1
	ChatCategoryTypeCluster EChatCategoryType = 2
	ChatCategoryTypeGlobal  EChatCategoryType = 3
	ChatCategoryTypeGuild   EChatCategoryType = 4
)
const ChatCategoryTypeMax EChatCategoryType = 5

var gChatCategoryTypeValues = map[string]EChatCategoryType{
	"System":  ChatCategoryTypeSystem,
	"Server":  ChatCategoryTypeServer,
	"Cluster": ChatCategoryTypeCluster,
	"Global":  ChatCategoryTypeGlobal,
	"Guild":   ChatCategoryTypeGuild,
}

var gChatCategoryTypeNames = map[EChatCategoryType]string{
	ChatCategoryTypeSystem:  "System",
	ChatCategoryTypeServer:  "Server",
	ChatCategoryTypeCluster: "Cluster",
	ChatCategoryTypeGlobal:  "Global",
	ChatCategoryTypeGuild:   "Guild",
}

func (this EChatCategoryType) String() string {
	if s, ok := gChatCategoryTypeNames[this]; ok {
		return s
	}
	return "EChatCategoryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EChatCategoryType) Set(name string) error {
	if e, ok := gChatCategoryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EChatCategoryType: undefined enum name")
}

func (this EChatCategoryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EChatCategoryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidChatCategoryType(val int32) bool {
	return val >= int32(ChatCategoryTypeSystem) && val < int32(ChatCategoryTypeMax)
}

// EClientLanguage is enumeration
type EClientLanguage uint8

const (
	ClientLanguageNone   EClientLanguage = 0
	ClientLanguageKo     EClientLanguage = 1
	ClientLanguageEn     EClientLanguage = 2
	ClientLanguageJa     EClientLanguage = 3
	ClientLanguageEs     EClientLanguage = 4
	ClientLanguageZhHans EClientLanguage = 5
	ClientLanguageZhHant EClientLanguage = 6
)
const ClientLanguageMax EClientLanguage = 7

var gClientLanguageValues = map[string]EClientLanguage{
	"None":   ClientLanguageNone,
	"Ko":     ClientLanguageKo,
	"En":     ClientLanguageEn,
	"Ja":     ClientLanguageJa,
	"Es":     ClientLanguageEs,
	"ZhHans": ClientLanguageZhHans,
	"ZhHant": ClientLanguageZhHant,
}

var gClientLanguageNames = map[EClientLanguage]string{
	ClientLanguageNone:   "None",
	ClientLanguageKo:     "Ko",
	ClientLanguageEn:     "En",
	ClientLanguageJa:     "Ja",
	ClientLanguageEs:     "Es",
	ClientLanguageZhHans: "ZhHans",
	ClientLanguageZhHant: "ZhHant",
}

func (this EClientLanguage) String() string {
	if s, ok := gClientLanguageNames[this]; ok {
		return s
	}
	return "EClientLanguage(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EClientLanguage) Set(name string) error {
	if e, ok := gClientLanguageValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EClientLanguage: undefined enum name")
}

func (this EClientLanguage) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EClientLanguage) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidClientLanguage(val int32) bool {
	return val >= int32(ClientLanguageNone) && val < int32(ClientLanguageMax)
}

// EClientPlatform is enumeration
type EClientPlatform uint8

const (
	ClientPlatformNA  EClientPlatform = 0
	ClientPlatformIOS EClientPlatform = 1
	ClientPlatformAOS EClientPlatform = 2
	ClientPlatformWin EClientPlatform = 3
	ClientPlatformMac EClientPlatform = 4
	ClientPlatformBot EClientPlatform = 5
)
const ClientPlatformMax EClientPlatform = 6

var gClientPlatformValues = map[string]EClientPlatform{
	"NA":  ClientPlatformNA,
	"IOS": ClientPlatformIOS,
	"AOS": ClientPlatformAOS,
	"Win": ClientPlatformWin,
	"Mac": ClientPlatformMac,
	"Bot": ClientPlatformBot,
}

var gClientPlatformNames = map[EClientPlatform]string{
	ClientPlatformNA:  "NA",
	ClientPlatformIOS: "IOS",
	ClientPlatformAOS: "AOS",
	ClientPlatformWin: "Win",
	ClientPlatformMac: "Mac",
	ClientPlatformBot: "Bot",
}

func (this EClientPlatform) String() string {
	if s, ok := gClientPlatformNames[this]; ok {
		return s
	}
	return "EClientPlatform(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EClientPlatform) Set(name string) error {
	if e, ok := gClientPlatformValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EClientPlatform: undefined enum name")
}

func (this EClientPlatform) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EClientPlatform) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidClientPlatform(val int32) bool {
	return val >= int32(ClientPlatformNA) && val < int32(ClientPlatformMax)
}

// EClientCacheJson is enumeration
type EClientCacheJson uint8

const (
	ClientCacheJsonMonStatAccCache EClientCacheJson = 0
	ClientCacheJsonMonStatIncCache EClientCacheJson = 1
)
const ClientCacheJsonMax EClientCacheJson = 2

var gClientCacheJsonValues = map[string]EClientCacheJson{
	"MonStatAccCache": ClientCacheJsonMonStatAccCache,
	"MonStatIncCache": ClientCacheJsonMonStatIncCache,
}

var gClientCacheJsonNames = map[EClientCacheJson]string{
	ClientCacheJsonMonStatAccCache: "MonStatAccCache",
	ClientCacheJsonMonStatIncCache: "MonStatIncCache",
}

func (this EClientCacheJson) String() string {
	if s, ok := gClientCacheJsonNames[this]; ok {
		return s
	}
	return "EClientCacheJson(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EClientCacheJson) Set(name string) error {
	if e, ok := gClientCacheJsonValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EClientCacheJson: undefined enum name")
}

func (this EClientCacheJson) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EClientCacheJson) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidClientCacheJson(val int32) bool {
	return val >= int32(ClientCacheJsonMonStatAccCache) && val < int32(ClientCacheJsonMax)
}

// ECollectionType is enumeration
type ECollectionType uint8

const (
	CollectionTypeStatue ECollectionType = 0
	CollectionTypeRelic  ECollectionType = 1
)
const CollectionTypeMax ECollectionType = 2

var gCollectionTypeValues = map[string]ECollectionType{
	"Statue": CollectionTypeStatue,
	"Relic":  CollectionTypeRelic,
}

var gCollectionTypeNames = map[ECollectionType]string{
	CollectionTypeStatue: "Statue",
	CollectionTypeRelic:  "Relic",
}

func (this ECollectionType) String() string {
	if s, ok := gCollectionTypeNames[this]; ok {
		return s
	}
	return "ECollectionType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ECollectionType) Set(name string) error {
	if e, ok := gCollectionTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ECollectionType: undefined enum name")
}

func (this ECollectionType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ECollectionType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidCollectionType(val int32) bool {
	return val >= int32(CollectionTypeStatue) && val < int32(CollectionTypeMax)
}

// ECondHeroStance is enumeration
type ECondHeroStance uint8

const (
	CondHeroStanceGirl ECondHeroStance = 0
	CondHeroStanceLord ECondHeroStance = 1
	CondHeroStanceAll  ECondHeroStance = 2
)
const CondHeroStanceMax ECondHeroStance = 3

var gCondHeroStanceValues = map[string]ECondHeroStance{
	"Girl": CondHeroStanceGirl,
	"Lord": CondHeroStanceLord,
	"All":  CondHeroStanceAll,
}

var gCondHeroStanceNames = map[ECondHeroStance]string{
	CondHeroStanceGirl: "Girl",
	CondHeroStanceLord: "Lord",
	CondHeroStanceAll:  "All",
}

func (this ECondHeroStance) String() string {
	if s, ok := gCondHeroStanceNames[this]; ok {
		return s
	}
	return "ECondHeroStance(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ECondHeroStance) Set(name string) error {
	if e, ok := gCondHeroStanceValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ECondHeroStance: undefined enum name")
}

func (this ECondHeroStance) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ECondHeroStance) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidCondHeroStance(val int32) bool {
	return val >= int32(CondHeroStanceGirl) && val < int32(CondHeroStanceMax)
}

// EContentStatType is enumeration
type EContentStatType uint8

const (
	ContentStatTypeNone                     EContentStatType = 0
	ContentStatTypeOfflineAmountIncr        EContentStatType = 1
	ContentStatTypeOfflineMaxTime           EContentStatType = 2
	ContentStatTypeOnlineAmountIncr         EContentStatType = 3
	ContentStatTypeOnlineMaxTime            EContentStatType = 4
	ContentStatTypeAnt01Drop                EContentStatType = 5
	ContentStatTypeAnt01Enter               EContentStatType = 6
	ContentStatTypeAnt01EnterDuration       EContentStatType = 7
	ContentStatTypeAnt03Enter               EContentStatType = 8
	ContentStatTypeAnt03EnterDuration       EContentStatType = 9
	ContentStatTypeAnt04Gain                EContentStatType = 10
	ContentStatTypeAnt05Enter               EContentStatType = 11
	ContentStatTypeAnt05Gain                EContentStatType = 12
	ContentStatTypeAnt07Enter               EContentStatType = 13
	ContentStatTypeAnt08Enter               EContentStatType = 14
	ContentStatTypeTaliaCreateDurationRatio EContentStatType = 15
	ContentStatTypeTaliaCreateGain          EContentStatType = 16
	ContentStatTypeDgMain01Enter            EContentStatType = 17
	ContentStatTypeDgMain02Enter            EContentStatType = 18
	ContentStatTypeDgMain03Enter            EContentStatType = 19
	ContentStatTypeDgMain04Enter            EContentStatType = 20
	ContentStatTypeDgMain05Enter            EContentStatType = 21
	ContentStatTypeDgMain06Enter            EContentStatType = 22
	ContentStatTypeDgMain07Enter            EContentStatType = 23
	ContentStatTypeDgMain08Enter            EContentStatType = 24
)
const ContentStatTypeMax EContentStatType = 25

var gContentStatTypeValues = map[string]EContentStatType{
	"None":                     ContentStatTypeNone,
	"OfflineAmountIncr":        ContentStatTypeOfflineAmountIncr,
	"OfflineMaxTime":           ContentStatTypeOfflineMaxTime,
	"OnlineAmountIncr":         ContentStatTypeOnlineAmountIncr,
	"OnlineMaxTime":            ContentStatTypeOnlineMaxTime,
	"Ant01Drop":                ContentStatTypeAnt01Drop,
	"Ant01Enter":               ContentStatTypeAnt01Enter,
	"Ant01EnterDuration":       ContentStatTypeAnt01EnterDuration,
	"Ant03Enter":               ContentStatTypeAnt03Enter,
	"Ant03EnterDuration":       ContentStatTypeAnt03EnterDuration,
	"Ant04Gain":                ContentStatTypeAnt04Gain,
	"Ant05Enter":               ContentStatTypeAnt05Enter,
	"Ant05Gain":                ContentStatTypeAnt05Gain,
	"Ant07Enter":               ContentStatTypeAnt07Enter,
	"Ant08Enter":               ContentStatTypeAnt08Enter,
	"TaliaCreateDurationRatio": ContentStatTypeTaliaCreateDurationRatio,
	"TaliaCreateGain":          ContentStatTypeTaliaCreateGain,
	"DgMain01Enter":            ContentStatTypeDgMain01Enter,
	"DgMain02Enter":            ContentStatTypeDgMain02Enter,
	"DgMain03Enter":            ContentStatTypeDgMain03Enter,
	"DgMain04Enter":            ContentStatTypeDgMain04Enter,
	"DgMain05Enter":            ContentStatTypeDgMain05Enter,
	"DgMain06Enter":            ContentStatTypeDgMain06Enter,
	"DgMain07Enter":            ContentStatTypeDgMain07Enter,
	"DgMain08Enter":            ContentStatTypeDgMain08Enter,
}

var gContentStatTypeNames = map[EContentStatType]string{
	ContentStatTypeNone:                     "None",
	ContentStatTypeOfflineAmountIncr:        "OfflineAmountIncr",
	ContentStatTypeOfflineMaxTime:           "OfflineMaxTime",
	ContentStatTypeOnlineAmountIncr:         "OnlineAmountIncr",
	ContentStatTypeOnlineMaxTime:            "OnlineMaxTime",
	ContentStatTypeAnt01Drop:                "Ant01Drop",
	ContentStatTypeAnt01Enter:               "Ant01Enter",
	ContentStatTypeAnt01EnterDuration:       "Ant01EnterDuration",
	ContentStatTypeAnt03Enter:               "Ant03Enter",
	ContentStatTypeAnt03EnterDuration:       "Ant03EnterDuration",
	ContentStatTypeAnt04Gain:                "Ant04Gain",
	ContentStatTypeAnt05Enter:               "Ant05Enter",
	ContentStatTypeAnt05Gain:                "Ant05Gain",
	ContentStatTypeAnt07Enter:               "Ant07Enter",
	ContentStatTypeAnt08Enter:               "Ant08Enter",
	ContentStatTypeTaliaCreateDurationRatio: "TaliaCreateDurationRatio",
	ContentStatTypeTaliaCreateGain:          "TaliaCreateGain",
	ContentStatTypeDgMain01Enter:            "DgMain01Enter",
	ContentStatTypeDgMain02Enter:            "DgMain02Enter",
	ContentStatTypeDgMain03Enter:            "DgMain03Enter",
	ContentStatTypeDgMain04Enter:            "DgMain04Enter",
	ContentStatTypeDgMain05Enter:            "DgMain05Enter",
	ContentStatTypeDgMain06Enter:            "DgMain06Enter",
	ContentStatTypeDgMain07Enter:            "DgMain07Enter",
	ContentStatTypeDgMain08Enter:            "DgMain08Enter",
}

func (this EContentStatType) String() string {
	if s, ok := gContentStatTypeNames[this]; ok {
		return s
	}
	return "EContentStatType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EContentStatType) Set(name string) error {
	if e, ok := gContentStatTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EContentStatType: undefined enum name")
}

func (this EContentStatType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EContentStatType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidContentStatType(val int32) bool {
	return val >= int32(ContentStatTypeNone) && val < int32(ContentStatTypeMax)
}

// EContentTicketType is enumeration
type EContentTicketType uint8

const (
	ContentTicketTypeItemRegen EContentTicketType = 0
	ContentTicketTypeItemReset EContentTicketType = 1
	ContentTicketTypeAdReset   EContentTicketType = 2
)
const ContentTicketTypeMax EContentTicketType = 3

var gContentTicketTypeValues = map[string]EContentTicketType{
	"ItemRegen": ContentTicketTypeItemRegen,
	"ItemReset": ContentTicketTypeItemReset,
	"AdReset":   ContentTicketTypeAdReset,
}

var gContentTicketTypeNames = map[EContentTicketType]string{
	ContentTicketTypeItemRegen: "ItemRegen",
	ContentTicketTypeItemReset: "ItemReset",
	ContentTicketTypeAdReset:   "AdReset",
}

func (this EContentTicketType) String() string {
	if s, ok := gContentTicketTypeNames[this]; ok {
		return s
	}
	return "EContentTicketType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EContentTicketType) Set(name string) error {
	if e, ok := gContentTicketTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EContentTicketType: undefined enum name")
}

func (this EContentTicketType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EContentTicketType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidContentTicketType(val int32) bool {
	return val >= int32(ContentTicketTypeItemRegen) && val < int32(ContentTicketTypeMax)
}

// ECpSubType is enumeration
type ECpSubType uint8

const (
	CpSubTypeGirlTalent     ECpSubType = 0
	CpSubTypeGirlSkill      ECpSubType = 1
	CpSubTypeGirlWeaponLook ECpSubType = 2
	CpSubTypeGirlAcc        ECpSubType = 3
	CpSubTypeGirlMaseki     ECpSubType = 4
	CpSubTypeGirlLumi       ECpSubType = 5
	CpSubTypeLordTalent     ECpSubType = 6
	CpSubTypeLordSkill      ECpSubType = 7
	CpSubTypeLordWeaponLook ECpSubType = 8
	CpSubTypeLordAcc        ECpSubType = 9
	CpSubTypeLordMaseki     ECpSubType = 10
	CpSubTypeLordLumi       ECpSubType = 11
	CpSubTypeCostume        ECpSubType = 12
	CpSubTypeMate           ECpSubType = 13
)
const CpSubTypeMax ECpSubType = 14

var gCpSubTypeValues = map[string]ECpSubType{
	"GirlTalent":     CpSubTypeGirlTalent,
	"GirlSkill":      CpSubTypeGirlSkill,
	"GirlWeaponLook": CpSubTypeGirlWeaponLook,
	"GirlAcc":        CpSubTypeGirlAcc,
	"GirlMaseki":     CpSubTypeGirlMaseki,
	"GirlLumi":       CpSubTypeGirlLumi,
	"LordTalent":     CpSubTypeLordTalent,
	"LordSkill":      CpSubTypeLordSkill,
	"LordWeaponLook": CpSubTypeLordWeaponLook,
	"LordAcc":        CpSubTypeLordAcc,
	"LordMaseki":     CpSubTypeLordMaseki,
	"LordLumi":       CpSubTypeLordLumi,
	"Costume":        CpSubTypeCostume,
	"Mate":           CpSubTypeMate,
}

var gCpSubTypeNames = map[ECpSubType]string{
	CpSubTypeGirlTalent:     "GirlTalent",
	CpSubTypeGirlSkill:      "GirlSkill",
	CpSubTypeGirlWeaponLook: "GirlWeaponLook",
	CpSubTypeGirlAcc:        "GirlAcc",
	CpSubTypeGirlMaseki:     "GirlMaseki",
	CpSubTypeGirlLumi:       "GirlLumi",
	CpSubTypeLordTalent:     "LordTalent",
	CpSubTypeLordSkill:      "LordSkill",
	CpSubTypeLordWeaponLook: "LordWeaponLook",
	CpSubTypeLordAcc:        "LordAcc",
	CpSubTypeLordMaseki:     "LordMaseki",
	CpSubTypeLordLumi:       "LordLumi",
	CpSubTypeCostume:        "Costume",
	CpSubTypeMate:           "Mate",
}

func (this ECpSubType) String() string {
	if s, ok := gCpSubTypeNames[this]; ok {
		return s
	}
	return "ECpSubType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ECpSubType) Set(name string) error {
	if e, ok := gCpSubTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ECpSubType: undefined enum name")
}

func (this ECpSubType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ECpSubType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidCpSubType(val int32) bool {
	return val >= int32(CpSubTypeGirlTalent) && val < int32(CpSubTypeMax)
}

// ECpContent is enumeration
type ECpContent uint8

const (
	CpContentAdv          ECpContent = 0
	CpContentAnt          ECpContent = 1
	CpContentPvp          ECpContent = 2
	CpContentEvt1Ctg1Dg1  ECpContent = 3
	CpContentEvt1Ctg1Dg2  ECpContent = 4
	CpContentEvt1Ctg1Dg3  ECpContent = 5
	CpContentEvt1Ctg1Dg4  ECpContent = 6
	CpContentEvt1Ctg1Dg5  ECpContent = 7
	CpContentEvt1Ctg2Dg1  ECpContent = 8
	CpContentEvt1Ctg2Dg2  ECpContent = 9
	CpContentEvt1Ctg2Dg3  ECpContent = 10
	CpContentEvt1Ctg2Dg4  ECpContent = 11
	CpContentEvt1Ctg2Dg5  ECpContent = 12
	CpContentEvt1Ctg3Dg1  ECpContent = 13
	CpContentEvt1Ctg3Dg2  ECpContent = 14
	CpContentEvt1Ctg3Dg3  ECpContent = 15
	CpContentEvt1Ctg3Dg4  ECpContent = 16
	CpContentEvt1Ctg3Dg5  ECpContent = 17
	CpContentEvt1Ctg4Dg1  ECpContent = 18
	CpContentEvt1Ctg4Dg2  ECpContent = 19
	CpContentEvt1Ctg4Dg3  ECpContent = 20
	CpContentEvt1Ctg4Dg4  ECpContent = 21
	CpContentEvt1Ctg4Dg5  ECpContent = 22
	CpContentEvt1Ctg5Dg1  ECpContent = 23
	CpContentEvt1Ctg5Dg2  ECpContent = 24
	CpContentEvt1Ctg5Dg3  ECpContent = 25
	CpContentEvt1Ctg5Dg4  ECpContent = 26
	CpContentEvt1Ctg5Dg5  ECpContent = 27
	CpContentEvt2Ctg1Dg1  ECpContent = 28
	CpContentEvt2Ctg1Dg2  ECpContent = 29
	CpContentEvt2Ctg1Dg3  ECpContent = 30
	CpContentEvt2Ctg1Dg4  ECpContent = 31
	CpContentEvt2Ctg1Dg5  ECpContent = 32
	CpContentEvt2Ctg2Dg1  ECpContent = 33
	CpContentEvt2Ctg2Dg2  ECpContent = 34
	CpContentEvt2Ctg2Dg3  ECpContent = 35
	CpContentEvt2Ctg2Dg4  ECpContent = 36
	CpContentEvt2Ctg2Dg5  ECpContent = 37
	CpContentEvt2Ctg3Dg1  ECpContent = 38
	CpContentEvt2Ctg3Dg2  ECpContent = 39
	CpContentEvt2Ctg3Dg3  ECpContent = 40
	CpContentEvt2Ctg3Dg4  ECpContent = 41
	CpContentEvt2Ctg3Dg5  ECpContent = 42
	CpContentEvt2Ctg4Dg1  ECpContent = 43
	CpContentEvt2Ctg4Dg2  ECpContent = 44
	CpContentEvt2Ctg4Dg3  ECpContent = 45
	CpContentEvt2Ctg4Dg4  ECpContent = 46
	CpContentEvt2Ctg4Dg5  ECpContent = 47
	CpContentEvt2Ctg5Dg1  ECpContent = 48
	CpContentEvt2Ctg5Dg2  ECpContent = 49
	CpContentEvt2Ctg5Dg3  ECpContent = 50
	CpContentEvt2Ctg5Dg4  ECpContent = 51
	CpContentEvt2Ctg5Dg5  ECpContent = 52
	CpContentMainCtg1Dg1  ECpContent = 53
	CpContentMainCtg1Dg2  ECpContent = 54
	CpContentMainCtg1Dg3  ECpContent = 55
	CpContentMainCtg1Dg4  ECpContent = 56
	CpContentMainCtg1Dg5  ECpContent = 57
	CpContentMainCtg1Dg6  ECpContent = 58
	CpContentMainCtg1Dg7  ECpContent = 59
	CpContentMainCtg1Dg8  ECpContent = 60
	CpContentMainCtg1Dg9  ECpContent = 61
	CpContentMainCtg1Dg10 ECpContent = 62
	CpContentMainCtg2Dg1  ECpContent = 63
	CpContentMainCtg2Dg2  ECpContent = 64
	CpContentMainCtg2Dg3  ECpContent = 65
	CpContentMainCtg2Dg4  ECpContent = 66
	CpContentMainCtg2Dg5  ECpContent = 67
	CpContentMainCtg2Dg6  ECpContent = 68
	CpContentMainCtg2Dg7  ECpContent = 69
	CpContentMainCtg2Dg8  ECpContent = 70
	CpContentMainCtg2Dg9  ECpContent = 71
	CpContentMainCtg2Dg10 ECpContent = 72
	CpContentMainCtg3Dg1  ECpContent = 73
	CpContentMainCtg3Dg2  ECpContent = 74
	CpContentMainCtg3Dg3  ECpContent = 75
	CpContentMainCtg3Dg4  ECpContent = 76
	CpContentMainCtg3Dg5  ECpContent = 77
	CpContentMainCtg3Dg6  ECpContent = 78
	CpContentMainCtg3Dg7  ECpContent = 79
	CpContentMainCtg3Dg8  ECpContent = 80
	CpContentMainCtg3Dg9  ECpContent = 81
	CpContentMainCtg3Dg10 ECpContent = 82
	CpContentMainCtg4Dg1  ECpContent = 83
	CpContentMainCtg4Dg2  ECpContent = 84
	CpContentMainCtg4Dg3  ECpContent = 85
	CpContentMainCtg4Dg4  ECpContent = 86
	CpContentMainCtg4Dg5  ECpContent = 87
	CpContentMainCtg4Dg6  ECpContent = 88
	CpContentMainCtg4Dg7  ECpContent = 89
	CpContentMainCtg4Dg8  ECpContent = 90
	CpContentMainCtg4Dg9  ECpContent = 91
	CpContentMainCtg4Dg10 ECpContent = 92
	CpContentMainCtg5Dg1  ECpContent = 93
	CpContentMainCtg5Dg2  ECpContent = 94
	CpContentMainCtg5Dg3  ECpContent = 95
	CpContentMainCtg5Dg4  ECpContent = 96
	CpContentMainCtg5Dg5  ECpContent = 97
	CpContentMainCtg5Dg6  ECpContent = 98
	CpContentMainCtg5Dg7  ECpContent = 99
	CpContentMainCtg5Dg8  ECpContent = 100
	CpContentMainCtg5Dg9  ECpContent = 101
	CpContentMainCtg5Dg10 ECpContent = 102
	CpContentGuildRaid    ECpContent = 103
	CpContentBattleField  ECpContent = 104
)
const CpContentMax ECpContent = 105

var gCpContentValues = map[string]ECpContent{
	"Adv":          CpContentAdv,
	"Ant":          CpContentAnt,
	"Pvp":          CpContentPvp,
	"Evt1Ctg1Dg1":  CpContentEvt1Ctg1Dg1,
	"Evt1Ctg1Dg2":  CpContentEvt1Ctg1Dg2,
	"Evt1Ctg1Dg3":  CpContentEvt1Ctg1Dg3,
	"Evt1Ctg1Dg4":  CpContentEvt1Ctg1Dg4,
	"Evt1Ctg1Dg5":  CpContentEvt1Ctg1Dg5,
	"Evt1Ctg2Dg1":  CpContentEvt1Ctg2Dg1,
	"Evt1Ctg2Dg2":  CpContentEvt1Ctg2Dg2,
	"Evt1Ctg2Dg3":  CpContentEvt1Ctg2Dg3,
	"Evt1Ctg2Dg4":  CpContentEvt1Ctg2Dg4,
	"Evt1Ctg2Dg5":  CpContentEvt1Ctg2Dg5,
	"Evt1Ctg3Dg1":  CpContentEvt1Ctg3Dg1,
	"Evt1Ctg3Dg2":  CpContentEvt1Ctg3Dg2,
	"Evt1Ctg3Dg3":  CpContentEvt1Ctg3Dg3,
	"Evt1Ctg3Dg4":  CpContentEvt1Ctg3Dg4,
	"Evt1Ctg3Dg5":  CpContentEvt1Ctg3Dg5,
	"Evt1Ctg4Dg1":  CpContentEvt1Ctg4Dg1,
	"Evt1Ctg4Dg2":  CpContentEvt1Ctg4Dg2,
	"Evt1Ctg4Dg3":  CpContentEvt1Ctg4Dg3,
	"Evt1Ctg4Dg4":  CpContentEvt1Ctg4Dg4,
	"Evt1Ctg4Dg5":  CpContentEvt1Ctg4Dg5,
	"Evt1Ctg5Dg1":  CpContentEvt1Ctg5Dg1,
	"Evt1Ctg5Dg2":  CpContentEvt1Ctg5Dg2,
	"Evt1Ctg5Dg3":  CpContentEvt1Ctg5Dg3,
	"Evt1Ctg5Dg4":  CpContentEvt1Ctg5Dg4,
	"Evt1Ctg5Dg5":  CpContentEvt1Ctg5Dg5,
	"Evt2Ctg1Dg1":  CpContentEvt2Ctg1Dg1,
	"Evt2Ctg1Dg2":  CpContentEvt2Ctg1Dg2,
	"Evt2Ctg1Dg3":  CpContentEvt2Ctg1Dg3,
	"Evt2Ctg1Dg4":  CpContentEvt2Ctg1Dg4,
	"Evt2Ctg1Dg5":  CpContentEvt2Ctg1Dg5,
	"Evt2Ctg2Dg1":  CpContentEvt2Ctg2Dg1,
	"Evt2Ctg2Dg2":  CpContentEvt2Ctg2Dg2,
	"Evt2Ctg2Dg3":  CpContentEvt2Ctg2Dg3,
	"Evt2Ctg2Dg4":  CpContentEvt2Ctg2Dg4,
	"Evt2Ctg2Dg5":  CpContentEvt2Ctg2Dg5,
	"Evt2Ctg3Dg1":  CpContentEvt2Ctg3Dg1,
	"Evt2Ctg3Dg2":  CpContentEvt2Ctg3Dg2,
	"Evt2Ctg3Dg3":  CpContentEvt2Ctg3Dg3,
	"Evt2Ctg3Dg4":  CpContentEvt2Ctg3Dg4,
	"Evt2Ctg3Dg5":  CpContentEvt2Ctg3Dg5,
	"Evt2Ctg4Dg1":  CpContentEvt2Ctg4Dg1,
	"Evt2Ctg4Dg2":  CpContentEvt2Ctg4Dg2,
	"Evt2Ctg4Dg3":  CpContentEvt2Ctg4Dg3,
	"Evt2Ctg4Dg4":  CpContentEvt2Ctg4Dg4,
	"Evt2Ctg4Dg5":  CpContentEvt2Ctg4Dg5,
	"Evt2Ctg5Dg1":  CpContentEvt2Ctg5Dg1,
	"Evt2Ctg5Dg2":  CpContentEvt2Ctg5Dg2,
	"Evt2Ctg5Dg3":  CpContentEvt2Ctg5Dg3,
	"Evt2Ctg5Dg4":  CpContentEvt2Ctg5Dg4,
	"Evt2Ctg5Dg5":  CpContentEvt2Ctg5Dg5,
	"MainCtg1Dg1":  CpContentMainCtg1Dg1,
	"MainCtg1Dg2":  CpContentMainCtg1Dg2,
	"MainCtg1Dg3":  CpContentMainCtg1Dg3,
	"MainCtg1Dg4":  CpContentMainCtg1Dg4,
	"MainCtg1Dg5":  CpContentMainCtg1Dg5,
	"MainCtg1Dg6":  CpContentMainCtg1Dg6,
	"MainCtg1Dg7":  CpContentMainCtg1Dg7,
	"MainCtg1Dg8":  CpContentMainCtg1Dg8,
	"MainCtg1Dg9":  CpContentMainCtg1Dg9,
	"MainCtg1Dg10": CpContentMainCtg1Dg10,
	"MainCtg2Dg1":  CpContentMainCtg2Dg1,
	"MainCtg2Dg2":  CpContentMainCtg2Dg2,
	"MainCtg2Dg3":  CpContentMainCtg2Dg3,
	"MainCtg2Dg4":  CpContentMainCtg2Dg4,
	"MainCtg2Dg5":  CpContentMainCtg2Dg5,
	"MainCtg2Dg6":  CpContentMainCtg2Dg6,
	"MainCtg2Dg7":  CpContentMainCtg2Dg7,
	"MainCtg2Dg8":  CpContentMainCtg2Dg8,
	"MainCtg2Dg9":  CpContentMainCtg2Dg9,
	"MainCtg2Dg10": CpContentMainCtg2Dg10,
	"MainCtg3Dg1":  CpContentMainCtg3Dg1,
	"MainCtg3Dg2":  CpContentMainCtg3Dg2,
	"MainCtg3Dg3":  CpContentMainCtg3Dg3,
	"MainCtg3Dg4":  CpContentMainCtg3Dg4,
	"MainCtg3Dg5":  CpContentMainCtg3Dg5,
	"MainCtg3Dg6":  CpContentMainCtg3Dg6,
	"MainCtg3Dg7":  CpContentMainCtg3Dg7,
	"MainCtg3Dg8":  CpContentMainCtg3Dg8,
	"MainCtg3Dg9":  CpContentMainCtg3Dg9,
	"MainCtg3Dg10": CpContentMainCtg3Dg10,
	"MainCtg4Dg1":  CpContentMainCtg4Dg1,
	"MainCtg4Dg2":  CpContentMainCtg4Dg2,
	"MainCtg4Dg3":  CpContentMainCtg4Dg3,
	"MainCtg4Dg4":  CpContentMainCtg4Dg4,
	"MainCtg4Dg5":  CpContentMainCtg4Dg5,
	"MainCtg4Dg6":  CpContentMainCtg4Dg6,
	"MainCtg4Dg7":  CpContentMainCtg4Dg7,
	"MainCtg4Dg8":  CpContentMainCtg4Dg8,
	"MainCtg4Dg9":  CpContentMainCtg4Dg9,
	"MainCtg4Dg10": CpContentMainCtg4Dg10,
	"MainCtg5Dg1":  CpContentMainCtg5Dg1,
	"MainCtg5Dg2":  CpContentMainCtg5Dg2,
	"MainCtg5Dg3":  CpContentMainCtg5Dg3,
	"MainCtg5Dg4":  CpContentMainCtg5Dg4,
	"MainCtg5Dg5":  CpContentMainCtg5Dg5,
	"MainCtg5Dg6":  CpContentMainCtg5Dg6,
	"MainCtg5Dg7":  CpContentMainCtg5Dg7,
	"MainCtg5Dg8":  CpContentMainCtg5Dg8,
	"MainCtg5Dg9":  CpContentMainCtg5Dg9,
	"MainCtg5Dg10": CpContentMainCtg5Dg10,
	"GuildRaid":    CpContentGuildRaid,
	"BattleField":  CpContentBattleField,
}

var gCpContentNames = map[ECpContent]string{
	CpContentAdv:          "Adv",
	CpContentAnt:          "Ant",
	CpContentPvp:          "Pvp",
	CpContentEvt1Ctg1Dg1:  "Evt1Ctg1Dg1",
	CpContentEvt1Ctg1Dg2:  "Evt1Ctg1Dg2",
	CpContentEvt1Ctg1Dg3:  "Evt1Ctg1Dg3",
	CpContentEvt1Ctg1Dg4:  "Evt1Ctg1Dg4",
	CpContentEvt1Ctg1Dg5:  "Evt1Ctg1Dg5",
	CpContentEvt1Ctg2Dg1:  "Evt1Ctg2Dg1",
	CpContentEvt1Ctg2Dg2:  "Evt1Ctg2Dg2",
	CpContentEvt1Ctg2Dg3:  "Evt1Ctg2Dg3",
	CpContentEvt1Ctg2Dg4:  "Evt1Ctg2Dg4",
	CpContentEvt1Ctg2Dg5:  "Evt1Ctg2Dg5",
	CpContentEvt1Ctg3Dg1:  "Evt1Ctg3Dg1",
	CpContentEvt1Ctg3Dg2:  "Evt1Ctg3Dg2",
	CpContentEvt1Ctg3Dg3:  "Evt1Ctg3Dg3",
	CpContentEvt1Ctg3Dg4:  "Evt1Ctg3Dg4",
	CpContentEvt1Ctg3Dg5:  "Evt1Ctg3Dg5",
	CpContentEvt1Ctg4Dg1:  "Evt1Ctg4Dg1",
	CpContentEvt1Ctg4Dg2:  "Evt1Ctg4Dg2",
	CpContentEvt1Ctg4Dg3:  "Evt1Ctg4Dg3",
	CpContentEvt1Ctg4Dg4:  "Evt1Ctg4Dg4",
	CpContentEvt1Ctg4Dg5:  "Evt1Ctg4Dg5",
	CpContentEvt1Ctg5Dg1:  "Evt1Ctg5Dg1",
	CpContentEvt1Ctg5Dg2:  "Evt1Ctg5Dg2",
	CpContentEvt1Ctg5Dg3:  "Evt1Ctg5Dg3",
	CpContentEvt1Ctg5Dg4:  "Evt1Ctg5Dg4",
	CpContentEvt1Ctg5Dg5:  "Evt1Ctg5Dg5",
	CpContentEvt2Ctg1Dg1:  "Evt2Ctg1Dg1",
	CpContentEvt2Ctg1Dg2:  "Evt2Ctg1Dg2",
	CpContentEvt2Ctg1Dg3:  "Evt2Ctg1Dg3",
	CpContentEvt2Ctg1Dg4:  "Evt2Ctg1Dg4",
	CpContentEvt2Ctg1Dg5:  "Evt2Ctg1Dg5",
	CpContentEvt2Ctg2Dg1:  "Evt2Ctg2Dg1",
	CpContentEvt2Ctg2Dg2:  "Evt2Ctg2Dg2",
	CpContentEvt2Ctg2Dg3:  "Evt2Ctg2Dg3",
	CpContentEvt2Ctg2Dg4:  "Evt2Ctg2Dg4",
	CpContentEvt2Ctg2Dg5:  "Evt2Ctg2Dg5",
	CpContentEvt2Ctg3Dg1:  "Evt2Ctg3Dg1",
	CpContentEvt2Ctg3Dg2:  "Evt2Ctg3Dg2",
	CpContentEvt2Ctg3Dg3:  "Evt2Ctg3Dg3",
	CpContentEvt2Ctg3Dg4:  "Evt2Ctg3Dg4",
	CpContentEvt2Ctg3Dg5:  "Evt2Ctg3Dg5",
	CpContentEvt2Ctg4Dg1:  "Evt2Ctg4Dg1",
	CpContentEvt2Ctg4Dg2:  "Evt2Ctg4Dg2",
	CpContentEvt2Ctg4Dg3:  "Evt2Ctg4Dg3",
	CpContentEvt2Ctg4Dg4:  "Evt2Ctg4Dg4",
	CpContentEvt2Ctg4Dg5:  "Evt2Ctg4Dg5",
	CpContentEvt2Ctg5Dg1:  "Evt2Ctg5Dg1",
	CpContentEvt2Ctg5Dg2:  "Evt2Ctg5Dg2",
	CpContentEvt2Ctg5Dg3:  "Evt2Ctg5Dg3",
	CpContentEvt2Ctg5Dg4:  "Evt2Ctg5Dg4",
	CpContentEvt2Ctg5Dg5:  "Evt2Ctg5Dg5",
	CpContentMainCtg1Dg1:  "MainCtg1Dg1",
	CpContentMainCtg1Dg2:  "MainCtg1Dg2",
	CpContentMainCtg1Dg3:  "MainCtg1Dg3",
	CpContentMainCtg1Dg4:  "MainCtg1Dg4",
	CpContentMainCtg1Dg5:  "MainCtg1Dg5",
	CpContentMainCtg1Dg6:  "MainCtg1Dg6",
	CpContentMainCtg1Dg7:  "MainCtg1Dg7",
	CpContentMainCtg1Dg8:  "MainCtg1Dg8",
	CpContentMainCtg1Dg9:  "MainCtg1Dg9",
	CpContentMainCtg1Dg10: "MainCtg1Dg10",
	CpContentMainCtg2Dg1:  "MainCtg2Dg1",
	CpContentMainCtg2Dg2:  "MainCtg2Dg2",
	CpContentMainCtg2Dg3:  "MainCtg2Dg3",
	CpContentMainCtg2Dg4:  "MainCtg2Dg4",
	CpContentMainCtg2Dg5:  "MainCtg2Dg5",
	CpContentMainCtg2Dg6:  "MainCtg2Dg6",
	CpContentMainCtg2Dg7:  "MainCtg2Dg7",
	CpContentMainCtg2Dg8:  "MainCtg2Dg8",
	CpContentMainCtg2Dg9:  "MainCtg2Dg9",
	CpContentMainCtg2Dg10: "MainCtg2Dg10",
	CpContentMainCtg3Dg1:  "MainCtg3Dg1",
	CpContentMainCtg3Dg2:  "MainCtg3Dg2",
	CpContentMainCtg3Dg3:  "MainCtg3Dg3",
	CpContentMainCtg3Dg4:  "MainCtg3Dg4",
	CpContentMainCtg3Dg5:  "MainCtg3Dg5",
	CpContentMainCtg3Dg6:  "MainCtg3Dg6",
	CpContentMainCtg3Dg7:  "MainCtg3Dg7",
	CpContentMainCtg3Dg8:  "MainCtg3Dg8",
	CpContentMainCtg3Dg9:  "MainCtg3Dg9",
	CpContentMainCtg3Dg10: "MainCtg3Dg10",
	CpContentMainCtg4Dg1:  "MainCtg4Dg1",
	CpContentMainCtg4Dg2:  "MainCtg4Dg2",
	CpContentMainCtg4Dg3:  "MainCtg4Dg3",
	CpContentMainCtg4Dg4:  "MainCtg4Dg4",
	CpContentMainCtg4Dg5:  "MainCtg4Dg5",
	CpContentMainCtg4Dg6:  "MainCtg4Dg6",
	CpContentMainCtg4Dg7:  "MainCtg4Dg7",
	CpContentMainCtg4Dg8:  "MainCtg4Dg8",
	CpContentMainCtg4Dg9:  "MainCtg4Dg9",
	CpContentMainCtg4Dg10: "MainCtg4Dg10",
	CpContentMainCtg5Dg1:  "MainCtg5Dg1",
	CpContentMainCtg5Dg2:  "MainCtg5Dg2",
	CpContentMainCtg5Dg3:  "MainCtg5Dg3",
	CpContentMainCtg5Dg4:  "MainCtg5Dg4",
	CpContentMainCtg5Dg5:  "MainCtg5Dg5",
	CpContentMainCtg5Dg6:  "MainCtg5Dg6",
	CpContentMainCtg5Dg7:  "MainCtg5Dg7",
	CpContentMainCtg5Dg8:  "MainCtg5Dg8",
	CpContentMainCtg5Dg9:  "MainCtg5Dg9",
	CpContentMainCtg5Dg10: "MainCtg5Dg10",
	CpContentGuildRaid:    "GuildRaid",
	CpContentBattleField:  "BattleField",
}

func (this ECpContent) String() string {
	if s, ok := gCpContentNames[this]; ok {
		return s
	}
	return "ECpContent(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ECpContent) Set(name string) error {
	if e, ok := gCpContentValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ECpContent: undefined enum name")
}

func (this ECpContent) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ECpContent) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidCpContent(val int32) bool {
	return val >= int32(CpContentAdv) && val < int32(CpContentMax)
}

// ECrowdControl is enumeration
type ECrowdControl uint8

const (
	CrowdControlStun ECrowdControl = 0
)
const CrowdControlMax ECrowdControl = 1

var gCrowdControlValues = map[string]ECrowdControl{
	"Stun": CrowdControlStun,
}

var gCrowdControlNames = map[ECrowdControl]string{
	CrowdControlStun: "Stun",
}

func (this ECrowdControl) String() string {
	if s, ok := gCrowdControlNames[this]; ok {
		return s
	}
	return "ECrowdControl(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ECrowdControl) Set(name string) error {
	if e, ok := gCrowdControlValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ECrowdControl: undefined enum name")
}

func (this ECrowdControl) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ECrowdControl) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidCrowdControl(val int32) bool {
	return val >= int32(CrowdControlStun) && val < int32(CrowdControlMax)
}

// EDamageEffectAttribute is enumeration
type EDamageEffectAttribute uint8

const (
	DamageEffectAttributeMagic    EDamageEffectAttribute = 0
	DamageEffectAttributePhysical EDamageEffectAttribute = 1
)
const DamageEffectAttributeMax EDamageEffectAttribute = 2

var gDamageEffectAttributeValues = map[string]EDamageEffectAttribute{
	"Magic":    DamageEffectAttributeMagic,
	"Physical": DamageEffectAttributePhysical,
}

var gDamageEffectAttributeNames = map[EDamageEffectAttribute]string{
	DamageEffectAttributeMagic:    "Magic",
	DamageEffectAttributePhysical: "Physical",
}

func (this EDamageEffectAttribute) String() string {
	if s, ok := gDamageEffectAttributeNames[this]; ok {
		return s
	}
	return "EDamageEffectAttribute(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EDamageEffectAttribute) Set(name string) error {
	if e, ok := gDamageEffectAttributeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EDamageEffectAttribute: undefined enum name")
}

func (this EDamageEffectAttribute) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EDamageEffectAttribute) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidDamageEffectAttribute(val int32) bool {
	return val >= int32(DamageEffectAttributeMagic) && val < int32(DamageEffectAttributeMax)
}

// EDisplayPerTime is enumeration
type EDisplayPerTime uint8

const (
	DisplayPerTimeMin EDisplayPerTime = 0
	DisplayPerTimeHr  EDisplayPerTime = 1
)
const DisplayPerTimeMax EDisplayPerTime = 2

var gDisplayPerTimeValues = map[string]EDisplayPerTime{
	"Min": DisplayPerTimeMin,
	"Hr":  DisplayPerTimeHr,
}

var gDisplayPerTimeNames = map[EDisplayPerTime]string{
	DisplayPerTimeMin: "Min",
	DisplayPerTimeHr:  "Hr",
}

func (this EDisplayPerTime) String() string {
	if s, ok := gDisplayPerTimeNames[this]; ok {
		return s
	}
	return "EDisplayPerTime(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EDisplayPerTime) Set(name string) error {
	if e, ok := gDisplayPerTimeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EDisplayPerTime: undefined enum name")
}

func (this EDisplayPerTime) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EDisplayPerTime) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidDisplayPerTime(val int32) bool {
	return val >= int32(DisplayPerTimeMin) && val < int32(DisplayPerTimeMax)
}

// EElementalAttrType is enumeration
type EElementalAttrType uint8

const (
	ElementalAttrTypeNone       EElementalAttrType = 0
	ElementalAttrTypeFire       EElementalAttrType = 1
	ElementalAttrTypeWater      EElementalAttrType = 2
	ElementalAttrTypeWind       EElementalAttrType = 3
	ElementalAttrTypeBrightness EElementalAttrType = 4
	ElementalAttrTypeDarkness   EElementalAttrType = 5
)
const ElementalAttrTypeMax EElementalAttrType = 6

var gElementalAttrTypeValues = map[string]EElementalAttrType{
	"None":       ElementalAttrTypeNone,
	"Fire":       ElementalAttrTypeFire,
	"Water":      ElementalAttrTypeWater,
	"Wind":       ElementalAttrTypeWind,
	"Brightness": ElementalAttrTypeBrightness,
	"Darkness":   ElementalAttrTypeDarkness,
}

var gElementalAttrTypeNames = map[EElementalAttrType]string{
	ElementalAttrTypeNone:       "None",
	ElementalAttrTypeFire:       "Fire",
	ElementalAttrTypeWater:      "Water",
	ElementalAttrTypeWind:       "Wind",
	ElementalAttrTypeBrightness: "Brightness",
	ElementalAttrTypeDarkness:   "Darkness",
}

func (this EElementalAttrType) String() string {
	if s, ok := gElementalAttrTypeNames[this]; ok {
		return s
	}
	return "EElementalAttrType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EElementalAttrType) Set(name string) error {
	if e, ok := gElementalAttrTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EElementalAttrType: undefined enum name")
}

func (this EElementalAttrType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EElementalAttrType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidElementalAttrType(val int32) bool {
	return val >= int32(ElementalAttrTypeNone) && val < int32(ElementalAttrTypeMax)
}

// EEquipCategoryType is enumeration
type EEquipCategoryType uint8

const (
	EquipCategoryTypeNA             EEquipCategoryType = 0
	EquipCategoryTypeWand           EEquipCategoryType = 1
	EquipCategoryTypeSpellbook      EEquipCategoryType = 2
	EquipCategoryTypeOrb            EEquipCategoryType = 3
	EquipCategoryTypeTiara          EEquipCategoryType = 4
	EquipCategoryTypeStaff          EEquipCategoryType = 5
	EquipCategoryTypeOneHandedSword EEquipCategoryType = 6
	EquipCategoryTypeBattleAxe      EEquipCategoryType = 7
	EquipCategoryTypeRapier         EEquipCategoryType = 8
	EquipCategoryTypeKatana         EEquipCategoryType = 9
	EquipCategoryTypeTwoHandedSword EEquipCategoryType = 10
	EquipCategoryTypeDualAxe        EEquipCategoryType = 11
)
const EquipCategoryTypeMax EEquipCategoryType = 12

var gEquipCategoryTypeValues = map[string]EEquipCategoryType{
	"NA":             EquipCategoryTypeNA,
	"Wand":           EquipCategoryTypeWand,
	"Spellbook":      EquipCategoryTypeSpellbook,
	"Orb":            EquipCategoryTypeOrb,
	"Tiara":          EquipCategoryTypeTiara,
	"Staff":          EquipCategoryTypeStaff,
	"OneHandedSword": EquipCategoryTypeOneHandedSword,
	"BattleAxe":      EquipCategoryTypeBattleAxe,
	"Rapier":         EquipCategoryTypeRapier,
	"Katana":         EquipCategoryTypeKatana,
	"TwoHandedSword": EquipCategoryTypeTwoHandedSword,
	"DualAxe":        EquipCategoryTypeDualAxe,
}

var gEquipCategoryTypeNames = map[EEquipCategoryType]string{
	EquipCategoryTypeNA:             "NA",
	EquipCategoryTypeWand:           "Wand",
	EquipCategoryTypeSpellbook:      "Spellbook",
	EquipCategoryTypeOrb:            "Orb",
	EquipCategoryTypeTiara:          "Tiara",
	EquipCategoryTypeStaff:          "Staff",
	EquipCategoryTypeOneHandedSword: "OneHandedSword",
	EquipCategoryTypeBattleAxe:      "BattleAxe",
	EquipCategoryTypeRapier:         "Rapier",
	EquipCategoryTypeKatana:         "Katana",
	EquipCategoryTypeTwoHandedSword: "TwoHandedSword",
	EquipCategoryTypeDualAxe:        "DualAxe",
}

func (this EEquipCategoryType) String() string {
	if s, ok := gEquipCategoryTypeNames[this]; ok {
		return s
	}
	return "EEquipCategoryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EEquipCategoryType) Set(name string) error {
	if e, ok := gEquipCategoryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EEquipCategoryType: undefined enum name")
}

func (this EEquipCategoryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EEquipCategoryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidEquipCategoryType(val int32) bool {
	return val >= int32(EquipCategoryTypeNA) && val < int32(EquipCategoryTypeMax)
}

// EEquipSlotType is enumeration
type EEquipSlotType uint8

const (
	EquipSlotTypeWeaponM       EEquipSlotType = 0
	EquipSlotTypeWeaponP       EEquipSlotType = 1
	EquipSlotTypeArmor         EEquipSlotType = 2
	EquipSlotTypeDivineWeaponM EEquipSlotType = 3
	EquipSlotTypeDivineWeaponP EEquipSlotType = 4
	EquipSlotTypeCostumeM      EEquipSlotType = 5
	EquipSlotTypeCostumeP      EEquipSlotType = 6
	EquipSlotTypeAccM          EEquipSlotType = 7
	EquipSlotTypeAccP          EEquipSlotType = 8
)
const EquipSlotTypeMax EEquipSlotType = 9

var gEquipSlotTypeValues = map[string]EEquipSlotType{
	"WeaponM":       EquipSlotTypeWeaponM,
	"WeaponP":       EquipSlotTypeWeaponP,
	"Armor":         EquipSlotTypeArmor,
	"DivineWeaponM": EquipSlotTypeDivineWeaponM,
	"DivineWeaponP": EquipSlotTypeDivineWeaponP,
	"CostumeM":      EquipSlotTypeCostumeM,
	"CostumeP":      EquipSlotTypeCostumeP,
	"AccM":          EquipSlotTypeAccM,
	"AccP":          EquipSlotTypeAccP,
}

var gEquipSlotTypeNames = map[EEquipSlotType]string{
	EquipSlotTypeWeaponM:       "WeaponM",
	EquipSlotTypeWeaponP:       "WeaponP",
	EquipSlotTypeArmor:         "Armor",
	EquipSlotTypeDivineWeaponM: "DivineWeaponM",
	EquipSlotTypeDivineWeaponP: "DivineWeaponP",
	EquipSlotTypeCostumeM:      "CostumeM",
	EquipSlotTypeCostumeP:      "CostumeP",
	EquipSlotTypeAccM:          "AccM",
	EquipSlotTypeAccP:          "AccP",
}

func (this EEquipSlotType) String() string {
	if s, ok := gEquipSlotTypeNames[this]; ok {
		return s
	}
	return "EEquipSlotType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EEquipSlotType) Set(name string) error {
	if e, ok := gEquipSlotTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EEquipSlotType: undefined enum name")
}

func (this EEquipSlotType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EEquipSlotType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidEquipSlotType(val int32) bool {
	return val >= int32(EquipSlotTypeWeaponM) && val < int32(EquipSlotTypeMax)
}

// EEventStep is enumeration
type EEventStep uint8

const (
	EventStepBeforeRelease EEventStep = 0
	EventStepPlayable      EEventStep = 1
	EventStepPlayExpired   EEventStep = 2
	EventStepUiExpired     EEventStep = 3
)
const EventStepMax EEventStep = 4

var gEventStepValues = map[string]EEventStep{
	"BeforeRelease": EventStepBeforeRelease,
	"Playable":      EventStepPlayable,
	"PlayExpired":   EventStepPlayExpired,
	"UiExpired":     EventStepUiExpired,
}

var gEventStepNames = map[EEventStep]string{
	EventStepBeforeRelease: "BeforeRelease",
	EventStepPlayable:      "Playable",
	EventStepPlayExpired:   "PlayExpired",
	EventStepUiExpired:     "UiExpired",
}

func (this EEventStep) String() string {
	if s, ok := gEventStepNames[this]; ok {
		return s
	}
	return "EEventStep(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EEventStep) Set(name string) error {
	if e, ok := gEventStepValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EEventStep: undefined enum name")
}

func (this EEventStep) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EEventStep) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidEventStep(val int32) bool {
	return val >= int32(EventStepBeforeRelease) && val < int32(EventStepMax)
}

// EEventBtnType is enumeration
type EEventBtnType uint8

const (
	EventBtnTypeSummonEventPack EEventBtnType = 0
	EventBtnTypeShopPack        EEventBtnType = 1
	EventBtnTypeDgEventPack     EEventBtnType = 2
	EventBtnTypeAchvQuestPack   EEventBtnType = 3
	EventBtnTypePassPack        EEventBtnType = 4
	EventBtnTypeQuestPack       EEventBtnType = 5
	EventBtnTypeRankingPack     EEventBtnType = 6
)
const EventBtnTypeMax EEventBtnType = 7

var gEventBtnTypeValues = map[string]EEventBtnType{
	"SummonEventPack": EventBtnTypeSummonEventPack,
	"ShopPack":        EventBtnTypeShopPack,
	"DgEventPack":     EventBtnTypeDgEventPack,
	"AchvQuestPack":   EventBtnTypeAchvQuestPack,
	"PassPack":        EventBtnTypePassPack,
	"QuestPack":       EventBtnTypeQuestPack,
	"RankingPack":     EventBtnTypeRankingPack,
}

var gEventBtnTypeNames = map[EEventBtnType]string{
	EventBtnTypeSummonEventPack: "SummonEventPack",
	EventBtnTypeShopPack:        "ShopPack",
	EventBtnTypeDgEventPack:     "DgEventPack",
	EventBtnTypeAchvQuestPack:   "AchvQuestPack",
	EventBtnTypePassPack:        "PassPack",
	EventBtnTypeQuestPack:       "QuestPack",
	EventBtnTypeRankingPack:     "RankingPack",
}

func (this EEventBtnType) String() string {
	if s, ok := gEventBtnTypeNames[this]; ok {
		return s
	}
	return "EEventBtnType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EEventBtnType) Set(name string) error {
	if e, ok := gEventBtnTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EEventBtnType: undefined enum name")
}

func (this EEventBtnType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EEventBtnType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidEventBtnType(val int32) bool {
	return val >= int32(EventBtnTypeSummonEventPack) && val < int32(EventBtnTypeMax)
}

// EFestivalStep is enumeration
type EFestivalStep uint8

const (
	FestivalStepBeforeRelease EFestivalStep = 0
	FestivalStepPlayable      EFestivalStep = 1
	FestivalStepPlayExpired   EFestivalStep = 2
	FestivalStepUiExpired     EFestivalStep = 3
)
const FestivalStepMax EFestivalStep = 4

var gFestivalStepValues = map[string]EFestivalStep{
	"BeforeRelease": FestivalStepBeforeRelease,
	"Playable":      FestivalStepPlayable,
	"PlayExpired":   FestivalStepPlayExpired,
	"UiExpired":     FestivalStepUiExpired,
}

var gFestivalStepNames = map[EFestivalStep]string{
	FestivalStepBeforeRelease: "BeforeRelease",
	FestivalStepPlayable:      "Playable",
	FestivalStepPlayExpired:   "PlayExpired",
	FestivalStepUiExpired:     "UiExpired",
}

func (this EFestivalStep) String() string {
	if s, ok := gFestivalStepNames[this]; ok {
		return s
	}
	return "EFestivalStep(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EFestivalStep) Set(name string) error {
	if e, ok := gFestivalStepValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EFestivalStep: undefined enum name")
}

func (this EFestivalStep) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EFestivalStep) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidFestivalStep(val int32) bool {
	return val >= int32(FestivalStepBeforeRelease) && val < int32(FestivalStepMax)
}

// EFestivalType is enumeration
type EFestivalType uint8

const (
	FestivalTypeSummonSkill           EFestivalType = 0
	FestivalTypeStage                 EFestivalType = 1
	FestivalTypeSummonWeapon          EFestivalType = 2
	FestivalTypeSummonArmor           EFestivalType = 3
	FestivalTypeLumi                  EFestivalType = 4
	FestivalTypeDgTraining            EFestivalType = 5
	FestivalTypeWeaponMasteryMagic    EFestivalType = 6
	FestivalTypeWeaponMasteryPhysical EFestivalType = 7
	FestivalTypeSummonRelic           EFestivalType = 8
)
const FestivalTypeMax EFestivalType = 9

var gFestivalTypeValues = map[string]EFestivalType{
	"SummonSkill":           FestivalTypeSummonSkill,
	"Stage":                 FestivalTypeStage,
	"SummonWeapon":          FestivalTypeSummonWeapon,
	"SummonArmor":           FestivalTypeSummonArmor,
	"Lumi":                  FestivalTypeLumi,
	"DgTraining":            FestivalTypeDgTraining,
	"WeaponMasteryMagic":    FestivalTypeWeaponMasteryMagic,
	"WeaponMasteryPhysical": FestivalTypeWeaponMasteryPhysical,
	"SummonRelic":           FestivalTypeSummonRelic,
}

var gFestivalTypeNames = map[EFestivalType]string{
	FestivalTypeSummonSkill:           "SummonSkill",
	FestivalTypeStage:                 "Stage",
	FestivalTypeSummonWeapon:          "SummonWeapon",
	FestivalTypeSummonArmor:           "SummonArmor",
	FestivalTypeLumi:                  "Lumi",
	FestivalTypeDgTraining:            "DgTraining",
	FestivalTypeWeaponMasteryMagic:    "WeaponMasteryMagic",
	FestivalTypeWeaponMasteryPhysical: "WeaponMasteryPhysical",
	FestivalTypeSummonRelic:           "SummonRelic",
}

func (this EFestivalType) String() string {
	if s, ok := gFestivalTypeNames[this]; ok {
		return s
	}
	return "EFestivalType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EFestivalType) Set(name string) error {
	if e, ok := gFestivalTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EFestivalType: undefined enum name")
}

func (this EFestivalType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EFestivalType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidFestivalType(val int32) bool {
	return val >= int32(FestivalTypeSummonSkill) && val < int32(FestivalTypeMax)
}

// EFireMode is enumeration
type EFireMode uint8

const (
	FireModeLoop  EFireMode = 0
	FireModeCombo EFireMode = 1
	FireModeBeam  EFireMode = 2
)
const FireModeMax EFireMode = 3

var gFireModeValues = map[string]EFireMode{
	"Loop":  FireModeLoop,
	"Combo": FireModeCombo,
	"Beam":  FireModeBeam,
}

var gFireModeNames = map[EFireMode]string{
	FireModeLoop:  "Loop",
	FireModeCombo: "Combo",
	FireModeBeam:  "Beam",
}

func (this EFireMode) String() string {
	if s, ok := gFireModeNames[this]; ok {
		return s
	}
	return "EFireMode(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EFireMode) Set(name string) error {
	if e, ok := gFireModeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EFireMode: undefined enum name")
}

func (this EFireMode) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EFireMode) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidFireMode(val int32) bool {
	return val >= int32(FireModeLoop) && val < int32(FireModeMax)
}

// EGuideFingerTarget is enumeration
type EGuideFingerTarget uint8

const (
	GuideFingerTargetNone                   EGuideFingerTarget = 0
	GuideFingerTargetBtnCreateTalent        EGuideFingerTarget = 1
	GuideFingerTargetBtnCreateTalentConfirm EGuideFingerTarget = 2
	GuideFingerTargetBtnChallengeAreaBoss   EGuideFingerTarget = 3
	GuideFingerTargetBtnSummonWeapon2       EGuideFingerTarget = 4
	GuideFingerTargetBtnEquip               EGuideFingerTarget = 5
	GuideFingerTargetBtnSummonArmor2        EGuideFingerTarget = 6
	GuideFingerTargetBtnGrowth              EGuideFingerTarget = 7
	GuideFingerTargetBtnSummonSkill2        EGuideFingerTarget = 8
	GuideFingerTargetBtnSkillEnchant        EGuideFingerTarget = 9
	GuideFingerTargetBtnSkillEquip          EGuideFingerTarget = 10
	GuideFingerTargetBtnStanceChange        EGuideFingerTarget = 11
	GuideFingerTargetSkillAuto              EGuideFingerTarget = 12
	GuideFingerTargetBtnTalentAutoGrade     EGuideFingerTarget = 13
	GuideFingerTargetMateSkillAuto          EGuideFingerTarget = 14
	GuideFingerTargetHeroMove               EGuideFingerTarget = 15
	GuideFingerTargetBtnHunt                EGuideFingerTarget = 16
	GuideFingerTargetBtnDgMain              EGuideFingerTarget = 17
	GuideFingerTargetBtnDgAnt               EGuideFingerTarget = 18
	GuideFingerTargetBtnTalia               EGuideFingerTarget = 19
	GuideFingerTargetBtnMate                EGuideFingerTarget = 20
	GuideFingerTargetBtnPickupSummon        EGuideFingerTarget = 21
	GuideFingerTargetBtnMateAdv             EGuideFingerTarget = 22
)
const GuideFingerTargetMax EGuideFingerTarget = 23

var gGuideFingerTargetValues = map[string]EGuideFingerTarget{
	"None":                   GuideFingerTargetNone,
	"BtnCreateTalent":        GuideFingerTargetBtnCreateTalent,
	"BtnCreateTalentConfirm": GuideFingerTargetBtnCreateTalentConfirm,
	"BtnChallengeAreaBoss":   GuideFingerTargetBtnChallengeAreaBoss,
	"BtnSummonWeapon2":       GuideFingerTargetBtnSummonWeapon2,
	"BtnEquip":               GuideFingerTargetBtnEquip,
	"BtnSummonArmor2":        GuideFingerTargetBtnSummonArmor2,
	"BtnGrowth":              GuideFingerTargetBtnGrowth,
	"BtnSummonSkill2":        GuideFingerTargetBtnSummonSkill2,
	"BtnSkillEnchant":        GuideFingerTargetBtnSkillEnchant,
	"BtnSkillEquip":          GuideFingerTargetBtnSkillEquip,
	"BtnStanceChange":        GuideFingerTargetBtnStanceChange,
	"SkillAuto":              GuideFingerTargetSkillAuto,
	"BtnTalentAutoGrade":     GuideFingerTargetBtnTalentAutoGrade,
	"MateSkillAuto":          GuideFingerTargetMateSkillAuto,
	"HeroMove":               GuideFingerTargetHeroMove,
	"BtnHunt":                GuideFingerTargetBtnHunt,
	"BtnDgMain":              GuideFingerTargetBtnDgMain,
	"BtnDgAnt":               GuideFingerTargetBtnDgAnt,
	"BtnTalia":               GuideFingerTargetBtnTalia,
	"BtnMate":                GuideFingerTargetBtnMate,
	"BtnPickupSummon":        GuideFingerTargetBtnPickupSummon,
	"BtnMateAdv":             GuideFingerTargetBtnMateAdv,
}

var gGuideFingerTargetNames = map[EGuideFingerTarget]string{
	GuideFingerTargetNone:                   "None",
	GuideFingerTargetBtnCreateTalent:        "BtnCreateTalent",
	GuideFingerTargetBtnCreateTalentConfirm: "BtnCreateTalentConfirm",
	GuideFingerTargetBtnChallengeAreaBoss:   "BtnChallengeAreaBoss",
	GuideFingerTargetBtnSummonWeapon2:       "BtnSummonWeapon2",
	GuideFingerTargetBtnEquip:               "BtnEquip",
	GuideFingerTargetBtnSummonArmor2:        "BtnSummonArmor2",
	GuideFingerTargetBtnGrowth:              "BtnGrowth",
	GuideFingerTargetBtnSummonSkill2:        "BtnSummonSkill2",
	GuideFingerTargetBtnSkillEnchant:        "BtnSkillEnchant",
	GuideFingerTargetBtnSkillEquip:          "BtnSkillEquip",
	GuideFingerTargetBtnStanceChange:        "BtnStanceChange",
	GuideFingerTargetSkillAuto:              "SkillAuto",
	GuideFingerTargetBtnTalentAutoGrade:     "BtnTalentAutoGrade",
	GuideFingerTargetMateSkillAuto:          "MateSkillAuto",
	GuideFingerTargetHeroMove:               "HeroMove",
	GuideFingerTargetBtnHunt:                "BtnHunt",
	GuideFingerTargetBtnDgMain:              "BtnDgMain",
	GuideFingerTargetBtnDgAnt:               "BtnDgAnt",
	GuideFingerTargetBtnTalia:               "BtnTalia",
	GuideFingerTargetBtnMate:                "BtnMate",
	GuideFingerTargetBtnPickupSummon:        "BtnPickupSummon",
	GuideFingerTargetBtnMateAdv:             "BtnMateAdv",
}

func (this EGuideFingerTarget) String() string {
	if s, ok := gGuideFingerTargetNames[this]; ok {
		return s
	}
	return "EGuideFingerTarget(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EGuideFingerTarget) Set(name string) error {
	if e, ok := gGuideFingerTargetValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EGuideFingerTarget: undefined enum name")
}

func (this EGuideFingerTarget) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EGuideFingerTarget) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidGuideFingerTarget(val int32) bool {
	return val >= int32(GuideFingerTargetNone) && val < int32(GuideFingerTargetMax)
}

// EGuildJoinPolicy is enumeration
type EGuildJoinPolicy uint8

const (
	GuildJoinPolicyAuto    EGuildJoinPolicy = 0
	GuildJoinPolicyApprove EGuildJoinPolicy = 1
)
const GuildJoinPolicyMax EGuildJoinPolicy = 2

var gGuildJoinPolicyValues = map[string]EGuildJoinPolicy{
	"Auto":    GuildJoinPolicyAuto,
	"Approve": GuildJoinPolicyApprove,
}

var gGuildJoinPolicyNames = map[EGuildJoinPolicy]string{
	GuildJoinPolicyAuto:    "Auto",
	GuildJoinPolicyApprove: "Approve",
}

func (this EGuildJoinPolicy) String() string {
	if s, ok := gGuildJoinPolicyNames[this]; ok {
		return s
	}
	return "EGuildJoinPolicy(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EGuildJoinPolicy) Set(name string) error {
	if e, ok := gGuildJoinPolicyValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EGuildJoinPolicy: undefined enum name")
}

func (this EGuildJoinPolicy) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EGuildJoinPolicy) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidGuildJoinPolicy(val int32) bool {
	return val >= int32(GuildJoinPolicyAuto) && val < int32(GuildJoinPolicyMax)
}

// EGuildRole is enumeration
type EGuildRole uint8

const (
	GuildRoleMaster EGuildRole = 0
	GuildRoleVice   EGuildRole = 1
	GuildRoleMember EGuildRole = 2
)
const GuildRoleMax EGuildRole = 3

var gGuildRoleValues = map[string]EGuildRole{
	"Master": GuildRoleMaster,
	"Vice":   GuildRoleVice,
	"Member": GuildRoleMember,
}

var gGuildRoleNames = map[EGuildRole]string{
	GuildRoleMaster: "Master",
	GuildRoleVice:   "Vice",
	GuildRoleMember: "Member",
}

func (this EGuildRole) String() string {
	if s, ok := gGuildRoleNames[this]; ok {
		return s
	}
	return "EGuildRole(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EGuildRole) Set(name string) error {
	if e, ok := gGuildRoleValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EGuildRole: undefined enum name")
}

func (this EGuildRole) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EGuildRole) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidGuildRole(val int32) bool {
	return val >= int32(GuildRoleMaster) && val < int32(GuildRoleMax)
}

// EHealEffectAttribute is enumeration
type EHealEffectAttribute uint8

const (
	HealEffectAttributeHp            EHealEffectAttribute = 0
	HealEffectAttributeHpRatio       EHealEffectAttribute = 1
	HealEffectAttributeMp            EHealEffectAttribute = 2
	HealEffectAttributeMpRatio       EHealEffectAttribute = 3
	HealEffectAttributeStamina       EHealEffectAttribute = 4
	HealEffectAttributeStaminaRatio  EHealEffectAttribute = 5
	HealEffectAttributeHpAttackPower EHealEffectAttribute = 6
)
const HealEffectAttributeMax EHealEffectAttribute = 7

var gHealEffectAttributeValues = map[string]EHealEffectAttribute{
	"Hp":            HealEffectAttributeHp,
	"HpRatio":       HealEffectAttributeHpRatio,
	"Mp":            HealEffectAttributeMp,
	"MpRatio":       HealEffectAttributeMpRatio,
	"Stamina":       HealEffectAttributeStamina,
	"StaminaRatio":  HealEffectAttributeStaminaRatio,
	"HpAttackPower": HealEffectAttributeHpAttackPower,
}

var gHealEffectAttributeNames = map[EHealEffectAttribute]string{
	HealEffectAttributeHp:            "Hp",
	HealEffectAttributeHpRatio:       "HpRatio",
	HealEffectAttributeMp:            "Mp",
	HealEffectAttributeMpRatio:       "MpRatio",
	HealEffectAttributeStamina:       "Stamina",
	HealEffectAttributeStaminaRatio:  "StaminaRatio",
	HealEffectAttributeHpAttackPower: "HpAttackPower",
}

func (this EHealEffectAttribute) String() string {
	if s, ok := gHealEffectAttributeNames[this]; ok {
		return s
	}
	return "EHealEffectAttribute(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHealEffectAttribute) Set(name string) error {
	if e, ok := gHealEffectAttributeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHealEffectAttribute: undefined enum name")
}

func (this EHealEffectAttribute) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHealEffectAttribute) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHealEffectAttribute(val int32) bool {
	return val >= int32(HealEffectAttributeHp) && val < int32(HealEffectAttributeMax)
}

// EHeroStance is enumeration
type EHeroStance uint8

const (
	HeroStanceGirl EHeroStance = 0
	HeroStanceLord EHeroStance = 1
)
const HeroStanceMax EHeroStance = 2

var gHeroStanceValues = map[string]EHeroStance{
	"Girl": HeroStanceGirl,
	"Lord": HeroStanceLord,
}

var gHeroStanceNames = map[EHeroStance]string{
	HeroStanceGirl: "Girl",
	HeroStanceLord: "Lord",
}

func (this EHeroStance) String() string {
	if s, ok := gHeroStanceNames[this]; ok {
		return s
	}
	return "EHeroStance(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHeroStance) Set(name string) error {
	if e, ok := gHeroStanceValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHeroStance: undefined enum name")
}

func (this EHeroStance) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHeroStance) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHeroStance(val int32) bool {
	return val >= int32(HeroStanceGirl) && val < int32(HeroStanceMax)
}

// EGmBanStatus is enumeration
type EGmBanStatus uint8

const (
	GmBanStatusNone      EGmBanStatus = 0
	GmBanStatusSuspended EGmBanStatus = 1
	GmBanStatusBanned    EGmBanStatus = 2
)
const GmBanStatusMax EGmBanStatus = 3

var gGmBanStatusValues = map[string]EGmBanStatus{
	"None":      GmBanStatusNone,
	"Suspended": GmBanStatusSuspended,
	"Banned":    GmBanStatusBanned,
}

var gGmBanStatusNames = map[EGmBanStatus]string{
	GmBanStatusNone:      "None",
	GmBanStatusSuspended: "Suspended",
	GmBanStatusBanned:    "Banned",
}

func (this EGmBanStatus) String() string {
	if s, ok := gGmBanStatusNames[this]; ok {
		return s
	}
	return "EGmBanStatus(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EGmBanStatus) Set(name string) error {
	if e, ok := gGmBanStatusValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EGmBanStatus: undefined enum name")
}

func (this EGmBanStatus) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EGmBanStatus) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidGmBanStatus(val int32) bool {
	return val >= int32(GmBanStatusNone) && val < int32(GmBanStatusMax)
}

// EGmMailed is enumeration
type EGmMailed uint8

const (
	GmMailedNo       EGmMailed = 0
	GmMailedYes      EGmMailed = 1
	GmMailedError    EGmMailed = 2
	GmMailedCanceled EGmMailed = 3
)
const GmMailedMax EGmMailed = 4

var gGmMailedValues = map[string]EGmMailed{
	"No":       GmMailedNo,
	"Yes":      GmMailedYes,
	"Error":    GmMailedError,
	"Canceled": GmMailedCanceled,
}

var gGmMailedNames = map[EGmMailed]string{
	GmMailedNo:       "No",
	GmMailedYes:      "Yes",
	GmMailedError:    "Error",
	GmMailedCanceled: "Canceled",
}

func (this EGmMailed) String() string {
	if s, ok := gGmMailedNames[this]; ok {
		return s
	}
	return "EGmMailed(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EGmMailed) Set(name string) error {
	if e, ok := gGmMailedValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EGmMailed: undefined enum name")
}

func (this EGmMailed) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EGmMailed) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidGmMailed(val int32) bool {
	return val >= int32(GmMailedNo) && val < int32(GmMailedMax)
}

// EUserBanStatus is enumeration
type EUserBanStatus uint8

const (
	UserBanStatusNone     EUserBanStatus = 0
	UserBanStatusComeback EUserBanStatus = 1
)
const UserBanStatusMax EUserBanStatus = 2

var gUserBanStatusValues = map[string]EUserBanStatus{
	"None":     UserBanStatusNone,
	"Comeback": UserBanStatusComeback,
}

var gUserBanStatusNames = map[EUserBanStatus]string{
	UserBanStatusNone:     "None",
	UserBanStatusComeback: "Comeback",
}

func (this EUserBanStatus) String() string {
	if s, ok := gUserBanStatusNames[this]; ok {
		return s
	}
	return "EUserBanStatus(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EUserBanStatus) Set(name string) error {
	if e, ok := gUserBanStatusValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EUserBanStatus: undefined enum name")
}

func (this EUserBanStatus) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EUserBanStatus) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidUserBanStatus(val int32) bool {
	return val >= int32(UserBanStatusNone) && val < int32(UserBanStatusMax)
}

// EHackColor is enumeration
type EHackColor uint8

const (
	HackColorClean EHackColor = 0
	HackColorGray  EHackColor = 1
	HackColorBlack EHackColor = 2
)
const HackColorMax EHackColor = 3

var gHackColorValues = map[string]EHackColor{
	"Clean": HackColorClean,
	"Gray":  HackColorGray,
	"Black": HackColorBlack,
}

var gHackColorNames = map[EHackColor]string{
	HackColorClean: "Clean",
	HackColorGray:  "Gray",
	HackColorBlack: "Black",
}

func (this EHackColor) String() string {
	if s, ok := gHackColorNames[this]; ok {
		return s
	}
	return "EHackColor(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHackColor) Set(name string) error {
	if e, ok := gHackColorValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHackColor: undefined enum name")
}

func (this EHackColor) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHackColor) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHackColor(val int32) bool {
	return val >= int32(HackColorClean) && val < int32(HackColorMax)
}

// EHackReason is enumeration
type EHackReason uint8

const (
	HackReasonNone      EHackReason = 0
	HackReasonGm        EHackReason = 1
	HackReasonStageTime EHackReason = 2
	HackReasonDgScore   EHackReason = 3
)
const HackReasonMax EHackReason = 4

var gHackReasonValues = map[string]EHackReason{
	"None":      HackReasonNone,
	"Gm":        HackReasonGm,
	"StageTime": HackReasonStageTime,
	"DgScore":   HackReasonDgScore,
}

var gHackReasonNames = map[EHackReason]string{
	HackReasonNone:      "None",
	HackReasonGm:        "Gm",
	HackReasonStageTime: "StageTime",
	HackReasonDgScore:   "DgScore",
}

func (this EHackReason) String() string {
	if s, ok := gHackReasonNames[this]; ok {
		return s
	}
	return "EHackReason(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHackReason) Set(name string) error {
	if e, ok := gHackReasonValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHackReason: undefined enum name")
}

func (this EHackReason) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHackReason) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHackReason(val int32) bool {
	return val >= int32(HackReasonNone) && val < int32(HackReasonMax)
}

// EHeroStatType is enumeration
type EHeroStatType uint8

const (
	HeroStatTypeNone                              EHeroStatType = 0
	HeroStatTypeMaxHp                             EHeroStatType = 1
	HeroStatTypeMaxHpRatio                        EHeroStatType = 2
	HeroStatTypeRegenHpInSec                      EHeroStatType = 3
	HeroStatTypeRegenHpInSecRatio                 EHeroStatType = 4
	HeroStatTypeHealHpAfterStageRatio             EHeroStatType = 5
	HeroStatTypeHealHpAfterkillRatio              EHeroStatType = 6
	HeroStatTypeMaxMp                             EHeroStatType = 7
	HeroStatTypeMaxMpRatio                        EHeroStatType = 8
	HeroStatTypeRegenMpInSec                      EHeroStatType = 9
	HeroStatTypeRegenMpInSecRatio                 EHeroStatType = 10
	HeroStatTypeHealMpAfterStageRatio             EHeroStatType = 11
	HeroStatTypeHealMpAfterkillRatio              EHeroStatType = 12
	HeroStatTypeMagicAttackPower                  EHeroStatType = 13
	HeroStatTypeMagicAttackPowerRatio             EHeroStatType = 14
	HeroStatTypePhysicalAttackPower               EHeroStatType = 15
	HeroStatTypePhysicalAttackPowerRatio          EHeroStatType = 16
	HeroStatTypeAllAttackPower                    EHeroStatType = 17
	HeroStatTypeAllAttackPowerRatio               EHeroStatType = 18
	HeroStatTypeMagicDefencePower                 EHeroStatType = 19
	HeroStatTypeMagicDefencePowerRatio            EHeroStatType = 20
	HeroStatTypePhysicalDefencePower              EHeroStatType = 21
	HeroStatTypePhysicalDefencePowerRatio         EHeroStatType = 22
	HeroStatTypeAllDefencePower                   EHeroStatType = 23
	HeroStatTypeAllDefencePowerRatio              EHeroStatType = 24
	HeroStatTypeCriticalProbability               EHeroStatType = 25
	HeroStatTypeCriticalCoefficient               EHeroStatType = 26
	HeroStatTypeCriticalProbabilityRes            EHeroStatType = 27
	HeroStatTypeCriticalCoefficientRes            EHeroStatType = 28
	HeroStatTypeCriticalProbabilitySkill          EHeroStatType = 29
	HeroStatTypeCriticalCoefficientSkill          EHeroStatType = 30
	HeroStatTypeCriticalProbabilityResSkill       EHeroStatType = 31
	HeroStatTypeCriticalCoefficientResSkill       EHeroStatType = 32
	HeroStatTypeAccuracy                          EHeroStatType = 33
	HeroStatTypeAccuracyRatio                     EHeroStatType = 34
	HeroStatTypePerfectAccuracy                   EHeroStatType = 35
	HeroStatTypeDodge                             EHeroStatType = 36
	HeroStatTypeDodgeRatio                        EHeroStatType = 37
	HeroStatTypePenetrationRatio                  EHeroStatType = 38
	HeroStatTypeVampiricRatio                     EHeroStatType = 39
	HeroStatTypeVampiricResRatio                  EHeroStatType = 40
	HeroStatTypeAttackAccuracy                    EHeroStatType = 41
	HeroStatTypeAttackSpeedRatio                  EHeroStatType = 42
	HeroStatTypeMoveSpeedRatio                    EHeroStatType = 43
	HeroStatTypeCooldown                          EHeroStatType = 44
	HeroStatTypeCooldownRatio                     EHeroStatType = 45
	HeroStatTypeMagicNormalAtkDamageDoneRatio     EHeroStatType = 46
	HeroStatTypePhysicalNormalAtkDamageDoneRatio  EHeroStatType = 47
	HeroStatTypeAllNormalAtkDamageDoneRatio       EHeroStatType = 48
	HeroStatTypeMagicNormalAtkDamageTakenRatio    EHeroStatType = 49
	HeroStatTypePhysicalNormalAtkDamageTakenRatio EHeroStatType = 50
	HeroStatTypeAllNormalAtkDamageTakenRatio      EHeroStatType = 51
	HeroStatTypeMagicSkillDamageDoneRatio         EHeroStatType = 52
	HeroStatTypePhysicalSkillDamageDoneRatio      EHeroStatType = 53
	HeroStatTypeAllSkillDamageDoneRatio           EHeroStatType = 54
	HeroStatTypeMagicSkillDamageTakenRatio        EHeroStatType = 55
	HeroStatTypePhysicalSkillDamageTakenRatio     EHeroStatType = 56
	HeroStatTypeAllSkillDamageTakenRatio          EHeroStatType = 57
	HeroStatTypeMagicDamageDoneRatio              EHeroStatType = 58
	HeroStatTypePhysicalDamageDoneRatio           EHeroStatType = 59
	HeroStatTypeAllDamageDoneRatio                EHeroStatType = 60
	HeroStatTypeMagicDamageTakenRatio             EHeroStatType = 61
	HeroStatTypePhysicalDamageTakenRatio          EHeroStatType = 62
	HeroStatTypeAllDamageTakenRatio               EHeroStatType = 63
	HeroStatTypeWeaknessDamageDoneRatio           EHeroStatType = 64
	HeroStatTypeWeaknessDamageTakenRatio          EHeroStatType = 65
	HeroStatTypeNormalMonDamageDoneRatio          EHeroStatType = 66
	HeroStatTypeNormalMonDamageTakenRatio         EHeroStatType = 67
	HeroStatTypeBossMonDamageDoneRatio            EHeroStatType = 68
	HeroStatTypeBossMonDamageTakenRatio           EHeroStatType = 69
	HeroStatTypeBreakDamageDoneRatio              EHeroStatType = 70
	HeroStatTypeBreakDamageTakenRatio             EHeroStatType = 71
	HeroStatTypeHealHpDoneRatio                   EHeroStatType = 72
	HeroStatTypeHealHpTakenRatio                  EHeroStatType = 73
	HeroStatTypeHealMpDoneRatio                   EHeroStatType = 74
	HeroStatTypeHealMpTakenRatio                  EHeroStatType = 75
	HeroStatTypeHealStaminaDoneRatio              EHeroStatType = 76
	HeroStatTypeHealStaminaTakenRatio             EHeroStatType = 77
	HeroStatTypeHealAllDoneRatio                  EHeroStatType = 78
	HeroStatTypeHealAllTakenRatio                 EHeroStatType = 79
	HeroStatTypeMaxBreakMagic                     EHeroStatType = 80
	HeroStatTypeMaxBreakPhysical                  EHeroStatType = 81
	HeroStatTypeBreakTime                         EHeroStatType = 82
	HeroStatTypeBreakTimeRatio                    EHeroStatType = 83
	HeroStatTypeBreakImmuneTime                   EHeroStatType = 84
	HeroStatTypeStanceChange                      EHeroStatType = 85
	HeroStatTypeStanceChangeRatio                 EHeroStatType = 86
	HeroStatTypeGetGoldRatio                      EHeroStatType = 87
	HeroStatTypeFixedMaxHp                        EHeroStatType = 88
	HeroStatTypeMagicNormalAttackCount            EHeroStatType = 89
	HeroStatTypePhysicalNormalAttackCount         EHeroStatType = 90
	HeroStatTypeBreakMagic                        EHeroStatType = 91
	HeroStatTypeBreakPhysical                     EHeroStatType = 92
	HeroStatTypeMaxStamina                        EHeroStatType = 93
	HeroStatTypeRegenStaminaInSec                 EHeroStatType = 94
	HeroStatTypeFinalMaxHpRatio                   EHeroStatType = 95
	HeroStatTypeFinalAllAttackPowerRatio          EHeroStatType = 96
	HeroStatTypeFinalAllDefencePowerRatio         EHeroStatType = 97
	HeroStatTypeFinalAllDamageDoneRatio           EHeroStatType = 98
	HeroStatTypeEnhancedMaxHpRatio                EHeroStatType = 99
	HeroStatTypeEnhancedAllAttackPowerRatio       EHeroStatType = 100
	HeroStatTypeEnhancedAllDefencePowerRatio      EHeroStatType = 101
	HeroStatTypeEnhancedAllDamageDoneRatio        EHeroStatType = 102
	HeroStatTypeMateRestRegenHpInSecRatio         EHeroStatType = 103
	HeroStatTypeMateRestRegenMpInSecRatio         EHeroStatType = 104
	HeroStatTypeMateAllNormalAtkDamageDoneRatio   EHeroStatType = 105
	HeroStatTypeMateAllSkillDamageDoneRatio       EHeroStatType = 106
	HeroStatTypeMateFinalMaxHpRatio               EHeroStatType = 107
	HeroStatTypeMateAllDamageDoneRatio            EHeroStatType = 108
	HeroStatTypeMateAllDamageTakenRatio           EHeroStatType = 109
	HeroStatTypeBackAttackDamageDoneRatio         EHeroStatType = 110
	HeroStatTypeBackAttackDamageTakenRatio        EHeroStatType = 111
	HeroStatTypeIncreaseTargetCount               EHeroStatType = 112
	HeroStatTypeDarkPower                         EHeroStatType = 113
	HeroStatTypeAllMateMaxHp                      EHeroStatType = 114
	HeroStatTypeAllMateMaxHpRatio                 EHeroStatType = 115
	HeroStatTypeAllMateAllAttackPower             EHeroStatType = 116
	HeroStatTypeAllMateAllAttackPowerRatio        EHeroStatType = 117
	HeroStatTypeAllMateAllDefencePower            EHeroStatType = 118
	HeroStatTypeAllMateAllDefencePowerRatio       EHeroStatType = 119
	HeroStatTypeAllMateMagicAttackPower           EHeroStatType = 120
	HeroStatTypeAllMateMagicAttackPowerRatio      EHeroStatType = 121
	HeroStatTypeAllMatePhysicalAttackPower        EHeroStatType = 122
	HeroStatTypeAllMatePhysicalAttackPowerRatio   EHeroStatType = 123
	HeroStatTypeAllMateMagicDefencePower          EHeroStatType = 124
	HeroStatTypeAllMateMagicDefencePowerRatio     EHeroStatType = 125
	HeroStatTypeAllMatePhysicalDefencePower       EHeroStatType = 126
	HeroStatTypeAllMatePhysicalDefencePowerRatio  EHeroStatType = 127
	HeroStatTypeAllMateCriticalProbability        EHeroStatType = 128
	HeroStatTypeAllMateCriticalCoefficient        EHeroStatType = 129
	HeroStatTypeAllMateCriticalProbabilitySkill   EHeroStatType = 130
	HeroStatTypeAllMateCriticalCoefficientSkill   EHeroStatType = 131
	HeroStatTypeAllMateAttackAccuracy             EHeroStatType = 132
	HeroStatTypeAllMateAttackSpeedRatio           EHeroStatType = 133
	HeroStatTypeAllMateHealHpDoneRatio            EHeroStatType = 134
	HeroStatTypeAllMateHealHpTakenRatio           EHeroStatType = 135
	HeroStatTypeBacklashChance                    EHeroStatType = 136
	HeroStatTypeBacklashResistChance              EHeroStatType = 137
	HeroStatTypeBacklashDamageRatio               EHeroStatType = 138
	HeroStatTypeBacklashDamageResistRatio         EHeroStatType = 139
	HeroStatTypePvpDamageTakenRatio               EHeroStatType = 140
	HeroStatTypeCombatPower                       EHeroStatType = 141
)
const HeroStatTypeMax EHeroStatType = 142

var gHeroStatTypeValues = map[string]EHeroStatType{
	"None":                              HeroStatTypeNone,
	"MaxHp":                             HeroStatTypeMaxHp,
	"MaxHpRatio":                        HeroStatTypeMaxHpRatio,
	"RegenHpInSec":                      HeroStatTypeRegenHpInSec,
	"RegenHpInSecRatio":                 HeroStatTypeRegenHpInSecRatio,
	"HealHpAfterStageRatio":             HeroStatTypeHealHpAfterStageRatio,
	"HealHpAfterkillRatio":              HeroStatTypeHealHpAfterkillRatio,
	"MaxMp":                             HeroStatTypeMaxMp,
	"MaxMpRatio":                        HeroStatTypeMaxMpRatio,
	"RegenMpInSec":                      HeroStatTypeRegenMpInSec,
	"RegenMpInSecRatio":                 HeroStatTypeRegenMpInSecRatio,
	"HealMpAfterStageRatio":             HeroStatTypeHealMpAfterStageRatio,
	"HealMpAfterkillRatio":              HeroStatTypeHealMpAfterkillRatio,
	"MagicAttackPower":                  HeroStatTypeMagicAttackPower,
	"MagicAttackPowerRatio":             HeroStatTypeMagicAttackPowerRatio,
	"PhysicalAttackPower":               HeroStatTypePhysicalAttackPower,
	"PhysicalAttackPowerRatio":          HeroStatTypePhysicalAttackPowerRatio,
	"AllAttackPower":                    HeroStatTypeAllAttackPower,
	"AllAttackPowerRatio":               HeroStatTypeAllAttackPowerRatio,
	"MagicDefencePower":                 HeroStatTypeMagicDefencePower,
	"MagicDefencePowerRatio":            HeroStatTypeMagicDefencePowerRatio,
	"PhysicalDefencePower":              HeroStatTypePhysicalDefencePower,
	"PhysicalDefencePowerRatio":         HeroStatTypePhysicalDefencePowerRatio,
	"AllDefencePower":                   HeroStatTypeAllDefencePower,
	"AllDefencePowerRatio":              HeroStatTypeAllDefencePowerRatio,
	"CriticalProbability":               HeroStatTypeCriticalProbability,
	"CriticalCoefficient":               HeroStatTypeCriticalCoefficient,
	"CriticalProbabilityRes":            HeroStatTypeCriticalProbabilityRes,
	"CriticalCoefficientRes":            HeroStatTypeCriticalCoefficientRes,
	"CriticalProbabilitySkill":          HeroStatTypeCriticalProbabilitySkill,
	"CriticalCoefficientSkill":          HeroStatTypeCriticalCoefficientSkill,
	"CriticalProbabilityResSkill":       HeroStatTypeCriticalProbabilityResSkill,
	"CriticalCoefficientResSkill":       HeroStatTypeCriticalCoefficientResSkill,
	"Accuracy":                          HeroStatTypeAccuracy,
	"AccuracyRatio":                     HeroStatTypeAccuracyRatio,
	"PerfectAccuracy":                   HeroStatTypePerfectAccuracy,
	"Dodge":                             HeroStatTypeDodge,
	"DodgeRatio":                        HeroStatTypeDodgeRatio,
	"PenetrationRatio":                  HeroStatTypePenetrationRatio,
	"VampiricRatio":                     HeroStatTypeVampiricRatio,
	"VampiricResRatio":                  HeroStatTypeVampiricResRatio,
	"AttackAccuracy":                    HeroStatTypeAttackAccuracy,
	"AttackSpeedRatio":                  HeroStatTypeAttackSpeedRatio,
	"MoveSpeedRatio":                    HeroStatTypeMoveSpeedRatio,
	"Cooldown":                          HeroStatTypeCooldown,
	"CooldownRatio":                     HeroStatTypeCooldownRatio,
	"MagicNormalAtkDamageDoneRatio":     HeroStatTypeMagicNormalAtkDamageDoneRatio,
	"PhysicalNormalAtkDamageDoneRatio":  HeroStatTypePhysicalNormalAtkDamageDoneRatio,
	"AllNormalAtkDamageDoneRatio":       HeroStatTypeAllNormalAtkDamageDoneRatio,
	"MagicNormalAtkDamageTakenRatio":    HeroStatTypeMagicNormalAtkDamageTakenRatio,
	"PhysicalNormalAtkDamageTakenRatio": HeroStatTypePhysicalNormalAtkDamageTakenRatio,
	"AllNormalAtkDamageTakenRatio":      HeroStatTypeAllNormalAtkDamageTakenRatio,
	"MagicSkillDamageDoneRatio":         HeroStatTypeMagicSkillDamageDoneRatio,
	"PhysicalSkillDamageDoneRatio":      HeroStatTypePhysicalSkillDamageDoneRatio,
	"AllSkillDamageDoneRatio":           HeroStatTypeAllSkillDamageDoneRatio,
	"MagicSkillDamageTakenRatio":        HeroStatTypeMagicSkillDamageTakenRatio,
	"PhysicalSkillDamageTakenRatio":     HeroStatTypePhysicalSkillDamageTakenRatio,
	"AllSkillDamageTakenRatio":          HeroStatTypeAllSkillDamageTakenRatio,
	"MagicDamageDoneRatio":              HeroStatTypeMagicDamageDoneRatio,
	"PhysicalDamageDoneRatio":           HeroStatTypePhysicalDamageDoneRatio,
	"AllDamageDoneRatio":                HeroStatTypeAllDamageDoneRatio,
	"MagicDamageTakenRatio":             HeroStatTypeMagicDamageTakenRatio,
	"PhysicalDamageTakenRatio":          HeroStatTypePhysicalDamageTakenRatio,
	"AllDamageTakenRatio":               HeroStatTypeAllDamageTakenRatio,
	"WeaknessDamageDoneRatio":           HeroStatTypeWeaknessDamageDoneRatio,
	"WeaknessDamageTakenRatio":          HeroStatTypeWeaknessDamageTakenRatio,
	"NormalMonDamageDoneRatio":          HeroStatTypeNormalMonDamageDoneRatio,
	"NormalMonDamageTakenRatio":         HeroStatTypeNormalMonDamageTakenRatio,
	"BossMonDamageDoneRatio":            HeroStatTypeBossMonDamageDoneRatio,
	"BossMonDamageTakenRatio":           HeroStatTypeBossMonDamageTakenRatio,
	"BreakDamageDoneRatio":              HeroStatTypeBreakDamageDoneRatio,
	"BreakDamageTakenRatio":             HeroStatTypeBreakDamageTakenRatio,
	"HealHpDoneRatio":                   HeroStatTypeHealHpDoneRatio,
	"HealHpTakenRatio":                  HeroStatTypeHealHpTakenRatio,
	"HealMpDoneRatio":                   HeroStatTypeHealMpDoneRatio,
	"HealMpTakenRatio":                  HeroStatTypeHealMpTakenRatio,
	"HealStaminaDoneRatio":              HeroStatTypeHealStaminaDoneRatio,
	"HealStaminaTakenRatio":             HeroStatTypeHealStaminaTakenRatio,
	"HealAllDoneRatio":                  HeroStatTypeHealAllDoneRatio,
	"HealAllTakenRatio":                 HeroStatTypeHealAllTakenRatio,
	"MaxBreakMagic":                     HeroStatTypeMaxBreakMagic,
	"MaxBreakPhysical":                  HeroStatTypeMaxBreakPhysical,
	"BreakTime":                         HeroStatTypeBreakTime,
	"BreakTimeRatio":                    HeroStatTypeBreakTimeRatio,
	"BreakImmuneTime":                   HeroStatTypeBreakImmuneTime,
	"StanceChange":                      HeroStatTypeStanceChange,
	"StanceChangeRatio":                 HeroStatTypeStanceChangeRatio,
	"GetGoldRatio":                      HeroStatTypeGetGoldRatio,
	"FixedMaxHp":                        HeroStatTypeFixedMaxHp,
	"MagicNormalAttackCount":            HeroStatTypeMagicNormalAttackCount,
	"PhysicalNormalAttackCount":         HeroStatTypePhysicalNormalAttackCount,
	"BreakMagic":                        HeroStatTypeBreakMagic,
	"BreakPhysical":                     HeroStatTypeBreakPhysical,
	"MaxStamina":                        HeroStatTypeMaxStamina,
	"RegenStaminaInSec":                 HeroStatTypeRegenStaminaInSec,
	"FinalMaxHpRatio":                   HeroStatTypeFinalMaxHpRatio,
	"FinalAllAttackPowerRatio":          HeroStatTypeFinalAllAttackPowerRatio,
	"FinalAllDefencePowerRatio":         HeroStatTypeFinalAllDefencePowerRatio,
	"FinalAllDamageDoneRatio":           HeroStatTypeFinalAllDamageDoneRatio,
	"EnhancedMaxHpRatio":                HeroStatTypeEnhancedMaxHpRatio,
	"EnhancedAllAttackPowerRatio":       HeroStatTypeEnhancedAllAttackPowerRatio,
	"EnhancedAllDefencePowerRatio":      HeroStatTypeEnhancedAllDefencePowerRatio,
	"EnhancedAllDamageDoneRatio":        HeroStatTypeEnhancedAllDamageDoneRatio,
	"MateRestRegenHpInSecRatio":         HeroStatTypeMateRestRegenHpInSecRatio,
	"MateRestRegenMpInSecRatio":         HeroStatTypeMateRestRegenMpInSecRatio,
	"MateAllNormalAtkDamageDoneRatio":   HeroStatTypeMateAllNormalAtkDamageDoneRatio,
	"MateAllSkillDamageDoneRatio":       HeroStatTypeMateAllSkillDamageDoneRatio,
	"MateFinalMaxHpRatio":               HeroStatTypeMateFinalMaxHpRatio,
	"MateAllDamageDoneRatio":            HeroStatTypeMateAllDamageDoneRatio,
	"MateAllDamageTakenRatio":           HeroStatTypeMateAllDamageTakenRatio,
	"BackAttackDamageDoneRatio":         HeroStatTypeBackAttackDamageDoneRatio,
	"BackAttackDamageTakenRatio":        HeroStatTypeBackAttackDamageTakenRatio,
	"IncreaseTargetCount":               HeroStatTypeIncreaseTargetCount,
	"DarkPower":                         HeroStatTypeDarkPower,
	"AllMateMaxHp":                      HeroStatTypeAllMateMaxHp,
	"AllMateMaxHpRatio":                 HeroStatTypeAllMateMaxHpRatio,
	"AllMateAllAttackPower":             HeroStatTypeAllMateAllAttackPower,
	"AllMateAllAttackPowerRatio":        HeroStatTypeAllMateAllAttackPowerRatio,
	"AllMateAllDefencePower":            HeroStatTypeAllMateAllDefencePower,
	"AllMateAllDefencePowerRatio":       HeroStatTypeAllMateAllDefencePowerRatio,
	"AllMateMagicAttackPower":           HeroStatTypeAllMateMagicAttackPower,
	"AllMateMagicAttackPowerRatio":      HeroStatTypeAllMateMagicAttackPowerRatio,
	"AllMatePhysicalAttackPower":        HeroStatTypeAllMatePhysicalAttackPower,
	"AllMatePhysicalAttackPowerRatio":   HeroStatTypeAllMatePhysicalAttackPowerRatio,
	"AllMateMagicDefencePower":          HeroStatTypeAllMateMagicDefencePower,
	"AllMateMagicDefencePowerRatio":     HeroStatTypeAllMateMagicDefencePowerRatio,
	"AllMatePhysicalDefencePower":       HeroStatTypeAllMatePhysicalDefencePower,
	"AllMatePhysicalDefencePowerRatio":  HeroStatTypeAllMatePhysicalDefencePowerRatio,
	"AllMateCriticalProbability":        HeroStatTypeAllMateCriticalProbability,
	"AllMateCriticalCoefficient":        HeroStatTypeAllMateCriticalCoefficient,
	"AllMateCriticalProbabilitySkill":   HeroStatTypeAllMateCriticalProbabilitySkill,
	"AllMateCriticalCoefficientSkill":   HeroStatTypeAllMateCriticalCoefficientSkill,
	"AllMateAttackAccuracy":             HeroStatTypeAllMateAttackAccuracy,
	"AllMateAttackSpeedRatio":           HeroStatTypeAllMateAttackSpeedRatio,
	"AllMateHealHpDoneRatio":            HeroStatTypeAllMateHealHpDoneRatio,
	"AllMateHealHpTakenRatio":           HeroStatTypeAllMateHealHpTakenRatio,
	"BacklashChance":                    HeroStatTypeBacklashChance,
	"BacklashResistChance":              HeroStatTypeBacklashResistChance,
	"BacklashDamageRatio":               HeroStatTypeBacklashDamageRatio,
	"BacklashDamageResistRatio":         HeroStatTypeBacklashDamageResistRatio,
	"PvpDamageTakenRatio":               HeroStatTypePvpDamageTakenRatio,
	"CombatPower":                       HeroStatTypeCombatPower,
}

var gHeroStatTypeNames = map[EHeroStatType]string{
	HeroStatTypeNone:                              "None",
	HeroStatTypeMaxHp:                             "MaxHp",
	HeroStatTypeMaxHpRatio:                        "MaxHpRatio",
	HeroStatTypeRegenHpInSec:                      "RegenHpInSec",
	HeroStatTypeRegenHpInSecRatio:                 "RegenHpInSecRatio",
	HeroStatTypeHealHpAfterStageRatio:             "HealHpAfterStageRatio",
	HeroStatTypeHealHpAfterkillRatio:              "HealHpAfterkillRatio",
	HeroStatTypeMaxMp:                             "MaxMp",
	HeroStatTypeMaxMpRatio:                        "MaxMpRatio",
	HeroStatTypeRegenMpInSec:                      "RegenMpInSec",
	HeroStatTypeRegenMpInSecRatio:                 "RegenMpInSecRatio",
	HeroStatTypeHealMpAfterStageRatio:             "HealMpAfterStageRatio",
	HeroStatTypeHealMpAfterkillRatio:              "HealMpAfterkillRatio",
	HeroStatTypeMagicAttackPower:                  "MagicAttackPower",
	HeroStatTypeMagicAttackPowerRatio:             "MagicAttackPowerRatio",
	HeroStatTypePhysicalAttackPower:               "PhysicalAttackPower",
	HeroStatTypePhysicalAttackPowerRatio:          "PhysicalAttackPowerRatio",
	HeroStatTypeAllAttackPower:                    "AllAttackPower",
	HeroStatTypeAllAttackPowerRatio:               "AllAttackPowerRatio",
	HeroStatTypeMagicDefencePower:                 "MagicDefencePower",
	HeroStatTypeMagicDefencePowerRatio:            "MagicDefencePowerRatio",
	HeroStatTypePhysicalDefencePower:              "PhysicalDefencePower",
	HeroStatTypePhysicalDefencePowerRatio:         "PhysicalDefencePowerRatio",
	HeroStatTypeAllDefencePower:                   "AllDefencePower",
	HeroStatTypeAllDefencePowerRatio:              "AllDefencePowerRatio",
	HeroStatTypeCriticalProbability:               "CriticalProbability",
	HeroStatTypeCriticalCoefficient:               "CriticalCoefficient",
	HeroStatTypeCriticalProbabilityRes:            "CriticalProbabilityRes",
	HeroStatTypeCriticalCoefficientRes:            "CriticalCoefficientRes",
	HeroStatTypeCriticalProbabilitySkill:          "CriticalProbabilitySkill",
	HeroStatTypeCriticalCoefficientSkill:          "CriticalCoefficientSkill",
	HeroStatTypeCriticalProbabilityResSkill:       "CriticalProbabilityResSkill",
	HeroStatTypeCriticalCoefficientResSkill:       "CriticalCoefficientResSkill",
	HeroStatTypeAccuracy:                          "Accuracy",
	HeroStatTypeAccuracyRatio:                     "AccuracyRatio",
	HeroStatTypePerfectAccuracy:                   "PerfectAccuracy",
	HeroStatTypeDodge:                             "Dodge",
	HeroStatTypeDodgeRatio:                        "DodgeRatio",
	HeroStatTypePenetrationRatio:                  "PenetrationRatio",
	HeroStatTypeVampiricRatio:                     "VampiricRatio",
	HeroStatTypeVampiricResRatio:                  "VampiricResRatio",
	HeroStatTypeAttackAccuracy:                    "AttackAccuracy",
	HeroStatTypeAttackSpeedRatio:                  "AttackSpeedRatio",
	HeroStatTypeMoveSpeedRatio:                    "MoveSpeedRatio",
	HeroStatTypeCooldown:                          "Cooldown",
	HeroStatTypeCooldownRatio:                     "CooldownRatio",
	HeroStatTypeMagicNormalAtkDamageDoneRatio:     "MagicNormalAtkDamageDoneRatio",
	HeroStatTypePhysicalNormalAtkDamageDoneRatio:  "PhysicalNormalAtkDamageDoneRatio",
	HeroStatTypeAllNormalAtkDamageDoneRatio:       "AllNormalAtkDamageDoneRatio",
	HeroStatTypeMagicNormalAtkDamageTakenRatio:    "MagicNormalAtkDamageTakenRatio",
	HeroStatTypePhysicalNormalAtkDamageTakenRatio: "PhysicalNormalAtkDamageTakenRatio",
	HeroStatTypeAllNormalAtkDamageTakenRatio:      "AllNormalAtkDamageTakenRatio",
	HeroStatTypeMagicSkillDamageDoneRatio:         "MagicSkillDamageDoneRatio",
	HeroStatTypePhysicalSkillDamageDoneRatio:      "PhysicalSkillDamageDoneRatio",
	HeroStatTypeAllSkillDamageDoneRatio:           "AllSkillDamageDoneRatio",
	HeroStatTypeMagicSkillDamageTakenRatio:        "MagicSkillDamageTakenRatio",
	HeroStatTypePhysicalSkillDamageTakenRatio:     "PhysicalSkillDamageTakenRatio",
	HeroStatTypeAllSkillDamageTakenRatio:          "AllSkillDamageTakenRatio",
	HeroStatTypeMagicDamageDoneRatio:              "MagicDamageDoneRatio",
	HeroStatTypePhysicalDamageDoneRatio:           "PhysicalDamageDoneRatio",
	HeroStatTypeAllDamageDoneRatio:                "AllDamageDoneRatio",
	HeroStatTypeMagicDamageTakenRatio:             "MagicDamageTakenRatio",
	HeroStatTypePhysicalDamageTakenRatio:          "PhysicalDamageTakenRatio",
	HeroStatTypeAllDamageTakenRatio:               "AllDamageTakenRatio",
	HeroStatTypeWeaknessDamageDoneRatio:           "WeaknessDamageDoneRatio",
	HeroStatTypeWeaknessDamageTakenRatio:          "WeaknessDamageTakenRatio",
	HeroStatTypeNormalMonDamageDoneRatio:          "NormalMonDamageDoneRatio",
	HeroStatTypeNormalMonDamageTakenRatio:         "NormalMonDamageTakenRatio",
	HeroStatTypeBossMonDamageDoneRatio:            "BossMonDamageDoneRatio",
	HeroStatTypeBossMonDamageTakenRatio:           "BossMonDamageTakenRatio",
	HeroStatTypeBreakDamageDoneRatio:              "BreakDamageDoneRatio",
	HeroStatTypeBreakDamageTakenRatio:             "BreakDamageTakenRatio",
	HeroStatTypeHealHpDoneRatio:                   "HealHpDoneRatio",
	HeroStatTypeHealHpTakenRatio:                  "HealHpTakenRatio",
	HeroStatTypeHealMpDoneRatio:                   "HealMpDoneRatio",
	HeroStatTypeHealMpTakenRatio:                  "HealMpTakenRatio",
	HeroStatTypeHealStaminaDoneRatio:              "HealStaminaDoneRatio",
	HeroStatTypeHealStaminaTakenRatio:             "HealStaminaTakenRatio",
	HeroStatTypeHealAllDoneRatio:                  "HealAllDoneRatio",
	HeroStatTypeHealAllTakenRatio:                 "HealAllTakenRatio",
	HeroStatTypeMaxBreakMagic:                     "MaxBreakMagic",
	HeroStatTypeMaxBreakPhysical:                  "MaxBreakPhysical",
	HeroStatTypeBreakTime:                         "BreakTime",
	HeroStatTypeBreakTimeRatio:                    "BreakTimeRatio",
	HeroStatTypeBreakImmuneTime:                   "BreakImmuneTime",
	HeroStatTypeStanceChange:                      "StanceChange",
	HeroStatTypeStanceChangeRatio:                 "StanceChangeRatio",
	HeroStatTypeGetGoldRatio:                      "GetGoldRatio",
	HeroStatTypeFixedMaxHp:                        "FixedMaxHp",
	HeroStatTypeMagicNormalAttackCount:            "MagicNormalAttackCount",
	HeroStatTypePhysicalNormalAttackCount:         "PhysicalNormalAttackCount",
	HeroStatTypeBreakMagic:                        "BreakMagic",
	HeroStatTypeBreakPhysical:                     "BreakPhysical",
	HeroStatTypeMaxStamina:                        "MaxStamina",
	HeroStatTypeRegenStaminaInSec:                 "RegenStaminaInSec",
	HeroStatTypeFinalMaxHpRatio:                   "FinalMaxHpRatio",
	HeroStatTypeFinalAllAttackPowerRatio:          "FinalAllAttackPowerRatio",
	HeroStatTypeFinalAllDefencePowerRatio:         "FinalAllDefencePowerRatio",
	HeroStatTypeFinalAllDamageDoneRatio:           "FinalAllDamageDoneRatio",
	HeroStatTypeEnhancedMaxHpRatio:                "EnhancedMaxHpRatio",
	HeroStatTypeEnhancedAllAttackPowerRatio:       "EnhancedAllAttackPowerRatio",
	HeroStatTypeEnhancedAllDefencePowerRatio:      "EnhancedAllDefencePowerRatio",
	HeroStatTypeEnhancedAllDamageDoneRatio:        "EnhancedAllDamageDoneRatio",
	HeroStatTypeMateRestRegenHpInSecRatio:         "MateRestRegenHpInSecRatio",
	HeroStatTypeMateRestRegenMpInSecRatio:         "MateRestRegenMpInSecRatio",
	HeroStatTypeMateAllNormalAtkDamageDoneRatio:   "MateAllNormalAtkDamageDoneRatio",
	HeroStatTypeMateAllSkillDamageDoneRatio:       "MateAllSkillDamageDoneRatio",
	HeroStatTypeMateFinalMaxHpRatio:               "MateFinalMaxHpRatio",
	HeroStatTypeMateAllDamageDoneRatio:            "MateAllDamageDoneRatio",
	HeroStatTypeMateAllDamageTakenRatio:           "MateAllDamageTakenRatio",
	HeroStatTypeBackAttackDamageDoneRatio:         "BackAttackDamageDoneRatio",
	HeroStatTypeBackAttackDamageTakenRatio:        "BackAttackDamageTakenRatio",
	HeroStatTypeIncreaseTargetCount:               "IncreaseTargetCount",
	HeroStatTypeDarkPower:                         "DarkPower",
	HeroStatTypeAllMateMaxHp:                      "AllMateMaxHp",
	HeroStatTypeAllMateMaxHpRatio:                 "AllMateMaxHpRatio",
	HeroStatTypeAllMateAllAttackPower:             "AllMateAllAttackPower",
	HeroStatTypeAllMateAllAttackPowerRatio:        "AllMateAllAttackPowerRatio",
	HeroStatTypeAllMateAllDefencePower:            "AllMateAllDefencePower",
	HeroStatTypeAllMateAllDefencePowerRatio:       "AllMateAllDefencePowerRatio",
	HeroStatTypeAllMateMagicAttackPower:           "AllMateMagicAttackPower",
	HeroStatTypeAllMateMagicAttackPowerRatio:      "AllMateMagicAttackPowerRatio",
	HeroStatTypeAllMatePhysicalAttackPower:        "AllMatePhysicalAttackPower",
	HeroStatTypeAllMatePhysicalAttackPowerRatio:   "AllMatePhysicalAttackPowerRatio",
	HeroStatTypeAllMateMagicDefencePower:          "AllMateMagicDefencePower",
	HeroStatTypeAllMateMagicDefencePowerRatio:     "AllMateMagicDefencePowerRatio",
	HeroStatTypeAllMatePhysicalDefencePower:       "AllMatePhysicalDefencePower",
	HeroStatTypeAllMatePhysicalDefencePowerRatio:  "AllMatePhysicalDefencePowerRatio",
	HeroStatTypeAllMateCriticalProbability:        "AllMateCriticalProbability",
	HeroStatTypeAllMateCriticalCoefficient:        "AllMateCriticalCoefficient",
	HeroStatTypeAllMateCriticalProbabilitySkill:   "AllMateCriticalProbabilitySkill",
	HeroStatTypeAllMateCriticalCoefficientSkill:   "AllMateCriticalCoefficientSkill",
	HeroStatTypeAllMateAttackAccuracy:             "AllMateAttackAccuracy",
	HeroStatTypeAllMateAttackSpeedRatio:           "AllMateAttackSpeedRatio",
	HeroStatTypeAllMateHealHpDoneRatio:            "AllMateHealHpDoneRatio",
	HeroStatTypeAllMateHealHpTakenRatio:           "AllMateHealHpTakenRatio",
	HeroStatTypeBacklashChance:                    "BacklashChance",
	HeroStatTypeBacklashResistChance:              "BacklashResistChance",
	HeroStatTypeBacklashDamageRatio:               "BacklashDamageRatio",
	HeroStatTypeBacklashDamageResistRatio:         "BacklashDamageResistRatio",
	HeroStatTypePvpDamageTakenRatio:               "PvpDamageTakenRatio",
	HeroStatTypeCombatPower:                       "CombatPower",
}

func (this EHeroStatType) String() string {
	if s, ok := gHeroStatTypeNames[this]; ok {
		return s
	}
	return "EHeroStatType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHeroStatType) Set(name string) error {
	if e, ok := gHeroStatTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHeroStatType: undefined enum name")
}

func (this EHeroStatType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHeroStatType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHeroStatType(val int32) bool {
	return val >= int32(HeroStatTypeNone) && val < int32(HeroStatTypeMax)
}

// EHeroStatUpdateMode is enumeration
type EHeroStatUpdateMode uint8

const (
	HeroStatUpdateModeNone      EHeroStatUpdateMode = 0
	HeroStatUpdateModeMaxHpOnly EHeroStatUpdateMode = 1
	HeroStatUpdateModeAll       EHeroStatUpdateMode = 2
)
const HeroStatUpdateModeMax EHeroStatUpdateMode = 3

var gHeroStatUpdateModeValues = map[string]EHeroStatUpdateMode{
	"None":      HeroStatUpdateModeNone,
	"MaxHpOnly": HeroStatUpdateModeMaxHpOnly,
	"All":       HeroStatUpdateModeAll,
}

var gHeroStatUpdateModeNames = map[EHeroStatUpdateMode]string{
	HeroStatUpdateModeNone:      "None",
	HeroStatUpdateModeMaxHpOnly: "MaxHpOnly",
	HeroStatUpdateModeAll:       "All",
}

func (this EHeroStatUpdateMode) String() string {
	if s, ok := gHeroStatUpdateModeNames[this]; ok {
		return s
	}
	return "EHeroStatUpdateMode(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHeroStatUpdateMode) Set(name string) error {
	if e, ok := gHeroStatUpdateModeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHeroStatUpdateMode: undefined enum name")
}

func (this EHeroStatUpdateMode) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHeroStatUpdateMode) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHeroStatUpdateMode(val int32) bool {
	return val >= int32(HeroStatUpdateModeNone) && val < int32(HeroStatUpdateModeMax)
}

// EHuntState is enumeration
type EHuntState uint8

const (
	HuntStateReady    EHuntState = 0
	HuntStatePlaying  EHuntState = 1
	HuntStatePaused   EHuntState = 2
	HuntStateStopped  EHuntState = 3
	HuntStateFinished EHuntState = 4
)
const HuntStateMax EHuntState = 5

var gHuntStateValues = map[string]EHuntState{
	"Ready":    HuntStateReady,
	"Playing":  HuntStatePlaying,
	"Paused":   HuntStatePaused,
	"Stopped":  HuntStateStopped,
	"Finished": HuntStateFinished,
}

var gHuntStateNames = map[EHuntState]string{
	HuntStateReady:    "Ready",
	HuntStatePlaying:  "Playing",
	HuntStatePaused:   "Paused",
	HuntStateStopped:  "Stopped",
	HuntStateFinished: "Finished",
}

func (this EHuntState) String() string {
	if s, ok := gHuntStateNames[this]; ok {
		return s
	}
	return "EHuntState(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHuntState) Set(name string) error {
	if e, ok := gHuntStateValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHuntState: undefined enum name")
}

func (this EHuntState) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHuntState) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHuntState(val int32) bool {
	return val >= int32(HuntStateReady) && val < int32(HuntStateMax)
}

// EHuntTrainingUpType is enumeration
type EHuntTrainingUpType uint8

const (
	HuntTrainingUpTypeStep  EHuntTrainingUpType = 0
	HuntTrainingUpTypeLv    EHuntTrainingUpType = 1
	HuntTrainingUpTypeGrade EHuntTrainingUpType = 2
)
const HuntTrainingUpTypeMax EHuntTrainingUpType = 3

var gHuntTrainingUpTypeValues = map[string]EHuntTrainingUpType{
	"Step":  HuntTrainingUpTypeStep,
	"Lv":    HuntTrainingUpTypeLv,
	"Grade": HuntTrainingUpTypeGrade,
}

var gHuntTrainingUpTypeNames = map[EHuntTrainingUpType]string{
	HuntTrainingUpTypeStep:  "Step",
	HuntTrainingUpTypeLv:    "Lv",
	HuntTrainingUpTypeGrade: "Grade",
}

func (this EHuntTrainingUpType) String() string {
	if s, ok := gHuntTrainingUpTypeNames[this]; ok {
		return s
	}
	return "EHuntTrainingUpType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EHuntTrainingUpType) Set(name string) error {
	if e, ok := gHuntTrainingUpTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EHuntTrainingUpType: undefined enum name")
}

func (this EHuntTrainingUpType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EHuntTrainingUpType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidHuntTrainingUpType(val int32) bool {
	return val >= int32(HuntTrainingUpTypeStep) && val < int32(HuntTrainingUpTypeMax)
}

// EItemGrade is enumeration
type EItemGrade uint8

const (
	ItemGradeCrude     EItemGrade = 0
	ItemGradeCommon    EItemGrade = 1
	ItemGradeUncommon  EItemGrade = 2
	ItemGradeRare      EItemGrade = 3
	ItemGradeEpic      EItemGrade = 4
	ItemGradeLegendary EItemGrade = 5
	ItemGradeMythic    EItemGrade = 6
	ItemGradeRelic     EItemGrade = 7
	ItemGradeAncient   EItemGrade = 8
	ItemGradeUltimate  EItemGrade = 9
	ItemGradeEternal   EItemGrade = 10
	ItemGradeDivine    EItemGrade = 11
)
const ItemGradeMax EItemGrade = 12

var gItemGradeValues = map[string]EItemGrade{
	"Crude":     ItemGradeCrude,
	"Common":    ItemGradeCommon,
	"Uncommon":  ItemGradeUncommon,
	"Rare":      ItemGradeRare,
	"Epic":      ItemGradeEpic,
	"Legendary": ItemGradeLegendary,
	"Mythic":    ItemGradeMythic,
	"Relic":     ItemGradeRelic,
	"Ancient":   ItemGradeAncient,
	"Ultimate":  ItemGradeUltimate,
	"Eternal":   ItemGradeEternal,
	"Divine":    ItemGradeDivine,
}

var gItemGradeNames = map[EItemGrade]string{
	ItemGradeCrude:     "Crude",
	ItemGradeCommon:    "Common",
	ItemGradeUncommon:  "Uncommon",
	ItemGradeRare:      "Rare",
	ItemGradeEpic:      "Epic",
	ItemGradeLegendary: "Legendary",
	ItemGradeMythic:    "Mythic",
	ItemGradeRelic:     "Relic",
	ItemGradeAncient:   "Ancient",
	ItemGradeUltimate:  "Ultimate",
	ItemGradeEternal:   "Eternal",
	ItemGradeDivine:    "Divine",
}

func (this EItemGrade) String() string {
	if s, ok := gItemGradeNames[this]; ok {
		return s
	}
	return "EItemGrade(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EItemGrade) Set(name string) error {
	if e, ok := gItemGradeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EItemGrade: undefined enum name")
}

func (this EItemGrade) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EItemGrade) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidItemGrade(val int32) bool {
	return val >= int32(ItemGradeCrude) && val < int32(ItemGradeMax)
}

// EItemType is enumeration
type EItemType uint8

const (
	ItemTypeNone                 EItemType = 0
	ItemTypeMoney                EItemType = 1
	ItemTypeMaterial             EItemType = 2
	ItemTypeMonster              EItemType = 3
	ItemTypeHolyrelic            EItemType = 4
	ItemTypeTicket               EItemType = 5
	ItemTypeEquipWeaponMagic     EItemType = 6
	ItemTypeEquipWeaponPhysical  EItemType = 7
	ItemTypeEquipArmorHead       EItemType = 8
	ItemTypeEquipArmorChest      EItemType = 9
	ItemTypeEquipArmorLeg        EItemType = 10
	ItemTypeEquipArmorHand       EItemType = 11
	ItemTypeEquipArmorFoot       EItemType = 12
	ItemTypeEquipAccessories     EItemType = 13
	ItemTypeEquipSub             EItemType = 14
	ItemTypeEquipCostume         EItemType = 15
	ItemTypeSkillPublic          EItemType = 16
	ItemTypeSkillMagic           EItemType = 17
	ItemTypeSkillMagicPassive    EItemType = 18
	ItemTypeSkillPhysical        EItemType = 19
	ItemTypeSkillPhysicalPassive EItemType = 20
	ItemTypeDirectDrop           EItemType = 21
	ItemTypeRandomItem           EItemType = 22
	ItemTypeExp                  EItemType = 23
	ItemTypeMateSkill            EItemType = 24
	ItemTypeMate                 EItemType = 25
	ItemTypeCollection           EItemType = 26
	ItemTypeMateGear             EItemType = 27
	ItemTypeItemBox              EItemType = 28
	ItemTypeMaseki               EItemType = 29
	ItemTypePermContract         EItemType = 30
	ItemTypeDailyContract        EItemType = 31
	ItemTypeWeeklyContract       EItemType = 32
	ItemTypeMonthlyContract      EItemType = 33
	ItemTypeSeasonPass           EItemType = 34
)
const ItemTypeMax EItemType = 35

var gItemTypeValues = map[string]EItemType{
	"None":                 ItemTypeNone,
	"Money":                ItemTypeMoney,
	"Material":             ItemTypeMaterial,
	"Monster":              ItemTypeMonster,
	"Holyrelic":            ItemTypeHolyrelic,
	"Ticket":               ItemTypeTicket,
	"EquipWeaponMagic":     ItemTypeEquipWeaponMagic,
	"EquipWeaponPhysical":  ItemTypeEquipWeaponPhysical,
	"EquipArmorHead":       ItemTypeEquipArmorHead,
	"EquipArmorChest":      ItemTypeEquipArmorChest,
	"EquipArmorLeg":        ItemTypeEquipArmorLeg,
	"EquipArmorHand":       ItemTypeEquipArmorHand,
	"EquipArmorFoot":       ItemTypeEquipArmorFoot,
	"EquipAccessories":     ItemTypeEquipAccessories,
	"EquipSub":             ItemTypeEquipSub,
	"EquipCostume":         ItemTypeEquipCostume,
	"SkillPublic":          ItemTypeSkillPublic,
	"SkillMagic":           ItemTypeSkillMagic,
	"SkillMagicPassive":    ItemTypeSkillMagicPassive,
	"SkillPhysical":        ItemTypeSkillPhysical,
	"SkillPhysicalPassive": ItemTypeSkillPhysicalPassive,
	"DirectDrop":           ItemTypeDirectDrop,
	"RandomItem":           ItemTypeRandomItem,
	"Exp":                  ItemTypeExp,
	"MateSkill":            ItemTypeMateSkill,
	"Mate":                 ItemTypeMate,
	"Collection":           ItemTypeCollection,
	"MateGear":             ItemTypeMateGear,
	"ItemBox":              ItemTypeItemBox,
	"Maseki":               ItemTypeMaseki,
	"PermContract":         ItemTypePermContract,
	"DailyContract":        ItemTypeDailyContract,
	"WeeklyContract":       ItemTypeWeeklyContract,
	"MonthlyContract":      ItemTypeMonthlyContract,
	"SeasonPass":           ItemTypeSeasonPass,
}

var gItemTypeNames = map[EItemType]string{
	ItemTypeNone:                 "None",
	ItemTypeMoney:                "Money",
	ItemTypeMaterial:             "Material",
	ItemTypeMonster:              "Monster",
	ItemTypeHolyrelic:            "Holyrelic",
	ItemTypeTicket:               "Ticket",
	ItemTypeEquipWeaponMagic:     "EquipWeaponMagic",
	ItemTypeEquipWeaponPhysical:  "EquipWeaponPhysical",
	ItemTypeEquipArmorHead:       "EquipArmorHead",
	ItemTypeEquipArmorChest:      "EquipArmorChest",
	ItemTypeEquipArmorLeg:        "EquipArmorLeg",
	ItemTypeEquipArmorHand:       "EquipArmorHand",
	ItemTypeEquipArmorFoot:       "EquipArmorFoot",
	ItemTypeEquipAccessories:     "EquipAccessories",
	ItemTypeEquipSub:             "EquipSub",
	ItemTypeEquipCostume:         "EquipCostume",
	ItemTypeSkillPublic:          "SkillPublic",
	ItemTypeSkillMagic:           "SkillMagic",
	ItemTypeSkillMagicPassive:    "SkillMagicPassive",
	ItemTypeSkillPhysical:        "SkillPhysical",
	ItemTypeSkillPhysicalPassive: "SkillPhysicalPassive",
	ItemTypeDirectDrop:           "DirectDrop",
	ItemTypeRandomItem:           "RandomItem",
	ItemTypeExp:                  "Exp",
	ItemTypeMateSkill:            "MateSkill",
	ItemTypeMate:                 "Mate",
	ItemTypeCollection:           "Collection",
	ItemTypeMateGear:             "MateGear",
	ItemTypeItemBox:              "ItemBox",
	ItemTypeMaseki:               "Maseki",
	ItemTypePermContract:         "PermContract",
	ItemTypeDailyContract:        "DailyContract",
	ItemTypeWeeklyContract:       "WeeklyContract",
	ItemTypeMonthlyContract:      "MonthlyContract",
	ItemTypeSeasonPass:           "SeasonPass",
}

func (this EItemType) String() string {
	if s, ok := gItemTypeNames[this]; ok {
		return s
	}
	return "EItemType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EItemType) Set(name string) error {
	if e, ok := gItemTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EItemType: undefined enum name")
}

func (this EItemType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EItemType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidItemType(val int32) bool {
	return val >= int32(ItemTypeNone) && val < int32(ItemTypeMax)
}

// EItemLock is enumeration
type EItemLock uint8

const (
	ItemLockDecompose EItemLock = 0
	ItemLockEnchant   EItemLock = 1
)
const ItemLockMax EItemLock = 2

var gItemLockValues = map[string]EItemLock{
	"Decompose": ItemLockDecompose,
	"Enchant":   ItemLockEnchant,
}

var gItemLockNames = map[EItemLock]string{
	ItemLockDecompose: "Decompose",
	ItemLockEnchant:   "Enchant",
}

func (this EItemLock) String() string {
	if s, ok := gItemLockNames[this]; ok {
		return s
	}
	return "EItemLock(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EItemLock) Set(name string) error {
	if e, ok := gItemLockValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EItemLock: undefined enum name")
}

func (this EItemLock) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EItemLock) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidItemLock(val int32) bool {
	return val >= int32(ItemLockDecompose) && val < int32(ItemLockMax)
}

// EJobQuestPackState is enumeration
type EJobQuestPackState uint8

const (
	JobQuestPackStateLocked   EJobQuestPackState = 0
	JobQuestPackStateUnlocked EJobQuestPackState = 1
	JobQuestPackStateComplete EJobQuestPackState = 2
)
const JobQuestPackStateMax EJobQuestPackState = 3

var gJobQuestPackStateValues = map[string]EJobQuestPackState{
	"Locked":   JobQuestPackStateLocked,
	"Unlocked": JobQuestPackStateUnlocked,
	"Complete": JobQuestPackStateComplete,
}

var gJobQuestPackStateNames = map[EJobQuestPackState]string{
	JobQuestPackStateLocked:   "Locked",
	JobQuestPackStateUnlocked: "Unlocked",
	JobQuestPackStateComplete: "Complete",
}

func (this EJobQuestPackState) String() string {
	if s, ok := gJobQuestPackStateNames[this]; ok {
		return s
	}
	return "EJobQuestPackState(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EJobQuestPackState) Set(name string) error {
	if e, ok := gJobQuestPackStateValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EJobQuestPackState: undefined enum name")
}

func (this EJobQuestPackState) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EJobQuestPackState) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidJobQuestPackState(val int32) bool {
	return val >= int32(JobQuestPackStateLocked) && val < int32(JobQuestPackStateMax)
}

// ELimitedSaleType is enumeration
type ELimitedSaleType uint8

const (
	LimitedSaleTypeNone     ELimitedSaleType = 0
	LimitedSaleTypeDaily    ELimitedSaleType = 1
	LimitedSaleTypeWeekly   ELimitedSaleType = 2
	LimitedSaleTypeMonthly  ELimitedSaleType = 3
	LimitedSaleTypeForever  ELimitedSaleType = 4
	LimitedSaleTypeFestival ELimitedSaleType = 5
)
const LimitedSaleTypeMax ELimitedSaleType = 6

var gLimitedSaleTypeValues = map[string]ELimitedSaleType{
	"None":     LimitedSaleTypeNone,
	"Daily":    LimitedSaleTypeDaily,
	"Weekly":   LimitedSaleTypeWeekly,
	"Monthly":  LimitedSaleTypeMonthly,
	"Forever":  LimitedSaleTypeForever,
	"Festival": LimitedSaleTypeFestival,
}

var gLimitedSaleTypeNames = map[ELimitedSaleType]string{
	LimitedSaleTypeNone:     "None",
	LimitedSaleTypeDaily:    "Daily",
	LimitedSaleTypeWeekly:   "Weekly",
	LimitedSaleTypeMonthly:  "Monthly",
	LimitedSaleTypeForever:  "Forever",
	LimitedSaleTypeFestival: "Festival",
}

func (this ELimitedSaleType) String() string {
	if s, ok := gLimitedSaleTypeNames[this]; ok {
		return s
	}
	return "ELimitedSaleType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ELimitedSaleType) Set(name string) error {
	if e, ok := gLimitedSaleTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ELimitedSaleType: undefined enum name")
}

func (this ELimitedSaleType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ELimitedSaleType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidLimitedSaleType(val int32) bool {
	return val >= int32(LimitedSaleTypeNone) && val < int32(LimitedSaleTypeMax)
}

// EMailOrigin is enumeration
type EMailOrigin uint8

const (
	MailOriginSystem  EMailOrigin = 0
	MailOriginShop    EMailOrigin = 1
	MailOriginRanking EMailOrigin = 2
	MailOriginGm      EMailOrigin = 3
)
const MailOriginMax EMailOrigin = 4

var gMailOriginValues = map[string]EMailOrigin{
	"System":  MailOriginSystem,
	"Shop":    MailOriginShop,
	"Ranking": MailOriginRanking,
	"Gm":      MailOriginGm,
}

var gMailOriginNames = map[EMailOrigin]string{
	MailOriginSystem:  "System",
	MailOriginShop:    "Shop",
	MailOriginRanking: "Ranking",
	MailOriginGm:      "Gm",
}

func (this EMailOrigin) String() string {
	if s, ok := gMailOriginNames[this]; ok {
		return s
	}
	return "EMailOrigin(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMailOrigin) Set(name string) error {
	if e, ok := gMailOriginValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMailOrigin: undefined enum name")
}

func (this EMailOrigin) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMailOrigin) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMailOrigin(val int32) bool {
	return val >= int32(MailOriginSystem) && val < int32(MailOriginMax)
}

// EMailState is enumeration
type EMailState uint8

const (
	MailStateCreated  EMailState = 0
	MailStateRewarded EMailState = 1
	MailStateDeleted  EMailState = 2
)
const MailStateMax EMailState = 3

var gMailStateValues = map[string]EMailState{
	"Created":  MailStateCreated,
	"Rewarded": MailStateRewarded,
	"Deleted":  MailStateDeleted,
}

var gMailStateNames = map[EMailState]string{
	MailStateCreated:  "Created",
	MailStateRewarded: "Rewarded",
	MailStateDeleted:  "Deleted",
}

func (this EMailState) String() string {
	if s, ok := gMailStateNames[this]; ok {
		return s
	}
	return "EMailState(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMailState) Set(name string) error {
	if e, ok := gMailStateValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMailState: undefined enum name")
}

func (this EMailState) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMailState) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMailState(val int32) bool {
	return val >= int32(MailStateCreated) && val < int32(MailStateMax)
}

// EMateGearSlotType is enumeration
type EMateGearSlotType uint8

const (
	MateGearSlotTypeWeapon EMateGearSlotType = 0
	MateGearSlotTypeChest  EMateGearSlotType = 1
	MateGearSlotTypeLeg    EMateGearSlotType = 2
	MateGearSlotTypeAcc    EMateGearSlotType = 3
)
const MateGearSlotTypeMax EMateGearSlotType = 4

var gMateGearSlotTypeValues = map[string]EMateGearSlotType{
	"Weapon": MateGearSlotTypeWeapon,
	"Chest":  MateGearSlotTypeChest,
	"Leg":    MateGearSlotTypeLeg,
	"Acc":    MateGearSlotTypeAcc,
}

var gMateGearSlotTypeNames = map[EMateGearSlotType]string{
	MateGearSlotTypeWeapon: "Weapon",
	MateGearSlotTypeChest:  "Chest",
	MateGearSlotTypeLeg:    "Leg",
	MateGearSlotTypeAcc:    "Acc",
}

func (this EMateGearSlotType) String() string {
	if s, ok := gMateGearSlotTypeNames[this]; ok {
		return s
	}
	return "EMateGearSlotType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMateGearSlotType) Set(name string) error {
	if e, ok := gMateGearSlotTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMateGearSlotType: undefined enum name")
}

func (this EMateGearSlotType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMateGearSlotType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMateGearSlotType(val int32) bool {
	return val >= int32(MateGearSlotTypeWeapon) && val < int32(MateGearSlotTypeMax)
}

// EMateRoleType is enumeration
type EMateRoleType uint8

const (
	MateRoleTypeKnight   EMateRoleType = 0
	MateRoleTypeArcher   EMateRoleType = 1
	MateRoleTypeMage     EMateRoleType = 2
	MateRoleTypeHealer   EMateRoleType = 3
	MateRoleTypeWarrior  EMateRoleType = 4
	MateRoleTypeAssassin EMateRoleType = 5
)
const MateRoleTypeMax EMateRoleType = 6

var gMateRoleTypeValues = map[string]EMateRoleType{
	"Knight":   MateRoleTypeKnight,
	"Archer":   MateRoleTypeArcher,
	"Mage":     MateRoleTypeMage,
	"Healer":   MateRoleTypeHealer,
	"Warrior":  MateRoleTypeWarrior,
	"Assassin": MateRoleTypeAssassin,
}

var gMateRoleTypeNames = map[EMateRoleType]string{
	MateRoleTypeKnight:   "Knight",
	MateRoleTypeArcher:   "Archer",
	MateRoleTypeMage:     "Mage",
	MateRoleTypeHealer:   "Healer",
	MateRoleTypeWarrior:  "Warrior",
	MateRoleTypeAssassin: "Assassin",
}

func (this EMateRoleType) String() string {
	if s, ok := gMateRoleTypeNames[this]; ok {
		return s
	}
	return "EMateRoleType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMateRoleType) Set(name string) error {
	if e, ok := gMateRoleTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMateRoleType: undefined enum name")
}

func (this EMateRoleType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMateRoleType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMateRoleType(val int32) bool {
	return val >= int32(MateRoleTypeKnight) && val < int32(MateRoleTypeMax)
}

// EMateSkillCategoryType is enumeration
type EMateSkillCategoryType uint8

const (
	MateSkillCategoryTypeMagic    EMateSkillCategoryType = 0
	MateSkillCategoryTypePhysical EMateSkillCategoryType = 1
	MateSkillCategoryTypeSupport  EMateSkillCategoryType = 2
)
const MateSkillCategoryTypeMax EMateSkillCategoryType = 3

var gMateSkillCategoryTypeValues = map[string]EMateSkillCategoryType{
	"Magic":    MateSkillCategoryTypeMagic,
	"Physical": MateSkillCategoryTypePhysical,
	"Support":  MateSkillCategoryTypeSupport,
}

var gMateSkillCategoryTypeNames = map[EMateSkillCategoryType]string{
	MateSkillCategoryTypeMagic:    "Magic",
	MateSkillCategoryTypePhysical: "Physical",
	MateSkillCategoryTypeSupport:  "Support",
}

func (this EMateSkillCategoryType) String() string {
	if s, ok := gMateSkillCategoryTypeNames[this]; ok {
		return s
	}
	return "EMateSkillCategoryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMateSkillCategoryType) Set(name string) error {
	if e, ok := gMateSkillCategoryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMateSkillCategoryType: undefined enum name")
}

func (this EMateSkillCategoryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMateSkillCategoryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMateSkillCategoryType(val int32) bool {
	return val >= int32(MateSkillCategoryTypeMagic) && val < int32(MateSkillCategoryTypeMax)
}

// EMateSkillSlotType is enumeration
type EMateSkillSlotType uint8

const (
	MateSkillSlotTypeNormal  EMateSkillSlotType = 0
	MateSkillSlotTypeSpecial EMateSkillSlotType = 1
)
const MateSkillSlotTypeMax EMateSkillSlotType = 2

var gMateSkillSlotTypeValues = map[string]EMateSkillSlotType{
	"Normal":  MateSkillSlotTypeNormal,
	"Special": MateSkillSlotTypeSpecial,
}

var gMateSkillSlotTypeNames = map[EMateSkillSlotType]string{
	MateSkillSlotTypeNormal:  "Normal",
	MateSkillSlotTypeSpecial: "Special",
}

func (this EMateSkillSlotType) String() string {
	if s, ok := gMateSkillSlotTypeNames[this]; ok {
		return s
	}
	return "EMateSkillSlotType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMateSkillSlotType) Set(name string) error {
	if e, ok := gMateSkillSlotTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMateSkillSlotType: undefined enum name")
}

func (this EMateSkillSlotType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMateSkillSlotType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMateSkillSlotType(val int32) bool {
	return val >= int32(MateSkillSlotTypeNormal) && val < int32(MateSkillSlotTypeMax)
}

// EMatePotenType is enumeration
type EMatePotenType uint8

const (
	MatePotenTypeF   EMatePotenType = 0
	MatePotenTypeD   EMatePotenType = 1
	MatePotenTypeC   EMatePotenType = 2
	MatePotenTypeB   EMatePotenType = 3
	MatePotenTypeA   EMatePotenType = 4
	MatePotenTypeS   EMatePotenType = 5
	MatePotenTypeSS  EMatePotenType = 6
	MatePotenTypeSSS EMatePotenType = 7
)
const MatePotenTypeMax EMatePotenType = 8

var gMatePotenTypeValues = map[string]EMatePotenType{
	"F":   MatePotenTypeF,
	"D":   MatePotenTypeD,
	"C":   MatePotenTypeC,
	"B":   MatePotenTypeB,
	"A":   MatePotenTypeA,
	"S":   MatePotenTypeS,
	"SS":  MatePotenTypeSS,
	"SSS": MatePotenTypeSSS,
}

var gMatePotenTypeNames = map[EMatePotenType]string{
	MatePotenTypeF:   "F",
	MatePotenTypeD:   "D",
	MatePotenTypeC:   "C",
	MatePotenTypeB:   "B",
	MatePotenTypeA:   "A",
	MatePotenTypeS:   "S",
	MatePotenTypeSS:  "SS",
	MatePotenTypeSSS: "SSS",
}

func (this EMatePotenType) String() string {
	if s, ok := gMatePotenTypeNames[this]; ok {
		return s
	}
	return "EMatePotenType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMatePotenType) Set(name string) error {
	if e, ok := gMatePotenTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMatePotenType: undefined enum name")
}

func (this EMatePotenType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMatePotenType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMatePotenType(val int32) bool {
	return val >= int32(MatePotenTypeF) && val < int32(MatePotenTypeMax)
}

// EMonNotFoundGrade is enumeration
type EMonNotFoundGrade uint8

const (
	MonNotFoundGradeCommon    EMonNotFoundGrade = 0
	MonNotFoundGradeEpic      EMonNotFoundGrade = 1
	MonNotFoundGradeLegendary EMonNotFoundGrade = 2
)
const MonNotFoundGradeMax EMonNotFoundGrade = 3

var gMonNotFoundGradeValues = map[string]EMonNotFoundGrade{
	"Common":    MonNotFoundGradeCommon,
	"Epic":      MonNotFoundGradeEpic,
	"Legendary": MonNotFoundGradeLegendary,
}

var gMonNotFoundGradeNames = map[EMonNotFoundGrade]string{
	MonNotFoundGradeCommon:    "Common",
	MonNotFoundGradeEpic:      "Epic",
	MonNotFoundGradeLegendary: "Legendary",
}

func (this EMonNotFoundGrade) String() string {
	if s, ok := gMonNotFoundGradeNames[this]; ok {
		return s
	}
	return "EMonNotFoundGrade(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMonNotFoundGrade) Set(name string) error {
	if e, ok := gMonNotFoundGradeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMonNotFoundGrade: undefined enum name")
}

func (this EMonNotFoundGrade) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMonNotFoundGrade) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMonNotFoundGrade(val int32) bool {
	return val >= int32(MonNotFoundGradeCommon) && val < int32(MonNotFoundGradeMax)
}

// EMonRaceType is enumeration
type EMonRaceType uint8

const (
	MonRaceTypeNone    EMonRaceType = 0
	MonRaceTypeHuman   EMonRaceType = 1
	MonRaceTypeBeast   EMonRaceType = 2
	MonRaceTypeNature  EMonRaceType = 3
	MonRaceTypeSpirit  EMonRaceType = 4
	MonRaceTypeUndead  EMonRaceType = 5
	MonRaceTypeDemon   EMonRaceType = 6
	MonRaceTypeMachine EMonRaceType = 7
	MonRaceTypeDragon  EMonRaceType = 8
	MonRaceTypeMazoku  EMonRaceType = 9
	MonRaceTypeSinzoku EMonRaceType = 10
	MonRaceTypeTenzin  EMonRaceType = 11
	MonRaceTypeMasin   EMonRaceType = 12
)
const MonRaceTypeMax EMonRaceType = 13

var gMonRaceTypeValues = map[string]EMonRaceType{
	"None":    MonRaceTypeNone,
	"Human":   MonRaceTypeHuman,
	"Beast":   MonRaceTypeBeast,
	"Nature":  MonRaceTypeNature,
	"Spirit":  MonRaceTypeSpirit,
	"Undead":  MonRaceTypeUndead,
	"Demon":   MonRaceTypeDemon,
	"Machine": MonRaceTypeMachine,
	"Dragon":  MonRaceTypeDragon,
	"Mazoku":  MonRaceTypeMazoku,
	"Sinzoku": MonRaceTypeSinzoku,
	"Tenzin":  MonRaceTypeTenzin,
	"Masin":   MonRaceTypeMasin,
}

var gMonRaceTypeNames = map[EMonRaceType]string{
	MonRaceTypeNone:    "None",
	MonRaceTypeHuman:   "Human",
	MonRaceTypeBeast:   "Beast",
	MonRaceTypeNature:  "Nature",
	MonRaceTypeSpirit:  "Spirit",
	MonRaceTypeUndead:  "Undead",
	MonRaceTypeDemon:   "Demon",
	MonRaceTypeMachine: "Machine",
	MonRaceTypeDragon:  "Dragon",
	MonRaceTypeMazoku:  "Mazoku",
	MonRaceTypeSinzoku: "Sinzoku",
	MonRaceTypeTenzin:  "Tenzin",
	MonRaceTypeMasin:   "Masin",
}

func (this EMonRaceType) String() string {
	if s, ok := gMonRaceTypeNames[this]; ok {
		return s
	}
	return "EMonRaceType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMonRaceType) Set(name string) error {
	if e, ok := gMonRaceTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMonRaceType: undefined enum name")
}

func (this EMonRaceType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMonRaceType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMonRaceType(val int32) bool {
	return val >= int32(MonRaceTypeNone) && val < int32(MonRaceTypeMax)
}

// EMonRarity is enumeration
type EMonRarity uint8

const (
	MonRarityCommon EMonRarity = 0
	MonRarityRare   EMonRarity = 1
	MonRarityUnique EMonRarity = 2
	MonRarityBoss   EMonRarity = 3
)
const MonRarityMax EMonRarity = 4

var gMonRarityValues = map[string]EMonRarity{
	"Common": MonRarityCommon,
	"Rare":   MonRarityRare,
	"Unique": MonRarityUnique,
	"Boss":   MonRarityBoss,
}

var gMonRarityNames = map[EMonRarity]string{
	MonRarityCommon: "Common",
	MonRarityRare:   "Rare",
	MonRarityUnique: "Unique",
	MonRarityBoss:   "Boss",
}

func (this EMonRarity) String() string {
	if s, ok := gMonRarityNames[this]; ok {
		return s
	}
	return "EMonRarity(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMonRarity) Set(name string) error {
	if e, ok := gMonRarityValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMonRarity: undefined enum name")
}

func (this EMonRarity) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMonRarity) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMonRarity(val int32) bool {
	return val >= int32(MonRarityCommon) && val < int32(MonRarityMax)
}

// EMonWeaknessType is enumeration
type EMonWeaknessType uint8

const (
	MonWeaknessTypeNone     EMonWeaknessType = 0
	MonWeaknessTypeMagic    EMonWeaknessType = 1
	MonWeaknessTypePhysical EMonWeaknessType = 2
)
const MonWeaknessTypeMax EMonWeaknessType = 3

var gMonWeaknessTypeValues = map[string]EMonWeaknessType{
	"None":     MonWeaknessTypeNone,
	"Magic":    MonWeaknessTypeMagic,
	"Physical": MonWeaknessTypePhysical,
}

var gMonWeaknessTypeNames = map[EMonWeaknessType]string{
	MonWeaknessTypeNone:     "None",
	MonWeaknessTypeMagic:    "Magic",
	MonWeaknessTypePhysical: "Physical",
}

func (this EMonWeaknessType) String() string {
	if s, ok := gMonWeaknessTypeNames[this]; ok {
		return s
	}
	return "EMonWeaknessType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMonWeaknessType) Set(name string) error {
	if e, ok := gMonWeaknessTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMonWeaknessType: undefined enum name")
}

func (this EMonWeaknessType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMonWeaknessType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMonWeaknessType(val int32) bool {
	return val >= int32(MonWeaknessTypeNone) && val < int32(MonWeaknessTypeMax)
}

// EPassType is enumeration
type EPassType uint8

const (
	PassTypeGetItem        EPassType = 0
	PassTypeSpendItem      EPassType = 1
	PassTypeHeroLv         EPassType = 2
	PassTypeDarkLv         EPassType = 3
	PassTypeSummonWeaponLv EPassType = 4
	PassTypeSummonArmorLv  EPassType = 5
	PassTypeSummonSkillLv  EPassType = 6
	PassTypeSummonRelicLv  EPassType = 7
)
const PassTypeMax EPassType = 8

var gPassTypeValues = map[string]EPassType{
	"GetItem":        PassTypeGetItem,
	"SpendItem":      PassTypeSpendItem,
	"HeroLv":         PassTypeHeroLv,
	"DarkLv":         PassTypeDarkLv,
	"SummonWeaponLv": PassTypeSummonWeaponLv,
	"SummonArmorLv":  PassTypeSummonArmorLv,
	"SummonSkillLv":  PassTypeSummonSkillLv,
	"SummonRelicLv":  PassTypeSummonRelicLv,
}

var gPassTypeNames = map[EPassType]string{
	PassTypeGetItem:        "GetItem",
	PassTypeSpendItem:      "SpendItem",
	PassTypeHeroLv:         "HeroLv",
	PassTypeDarkLv:         "DarkLv",
	PassTypeSummonWeaponLv: "SummonWeaponLv",
	PassTypeSummonArmorLv:  "SummonArmorLv",
	PassTypeSummonSkillLv:  "SummonSkillLv",
	PassTypeSummonRelicLv:  "SummonRelicLv",
}

func (this EPassType) String() string {
	if s, ok := gPassTypeNames[this]; ok {
		return s
	}
	return "EPassType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPassType) Set(name string) error {
	if e, ok := gPassTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPassType: undefined enum name")
}

func (this EPassType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPassType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPassType(val int32) bool {
	return val >= int32(PassTypeGetItem) && val < int32(PassTypeMax)
}

// EPassUiStyle is enumeration
type EPassUiStyle uint8

const (
	PassUiStyleSeason EPassUiStyle = 0
	PassUiStyleLv     EPassUiStyle = 1
	PassUiStyleEvent  EPassUiStyle = 2
)
const PassUiStyleMax EPassUiStyle = 3

var gPassUiStyleValues = map[string]EPassUiStyle{
	"Season": PassUiStyleSeason,
	"Lv":     PassUiStyleLv,
	"Event":  PassUiStyleEvent,
}

var gPassUiStyleNames = map[EPassUiStyle]string{
	PassUiStyleSeason: "Season",
	PassUiStyleLv:     "Lv",
	PassUiStyleEvent:  "Event",
}

func (this EPassUiStyle) String() string {
	if s, ok := gPassUiStyleNames[this]; ok {
		return s
	}
	return "EPassUiStyle(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPassUiStyle) Set(name string) error {
	if e, ok := gPassUiStyleValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPassUiStyle: undefined enum name")
}

func (this EPassUiStyle) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPassUiStyle) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPassUiStyle(val int32) bool {
	return val >= int32(PassUiStyleSeason) && val < int32(PassUiStyleMax)
}

// EPawnAction is enumeration
type EPawnAction uint8

const (
	PawnActionMove        EPawnAction = 0
	PawnActionUseSkill    EPawnAction = 1
	PawnActionSkillTarget EPawnAction = 2
	PawnActionTakenDamage EPawnAction = 3
)
const PawnActionMax EPawnAction = 4

var gPawnActionValues = map[string]EPawnAction{
	"Move":        PawnActionMove,
	"UseSkill":    PawnActionUseSkill,
	"SkillTarget": PawnActionSkillTarget,
	"TakenDamage": PawnActionTakenDamage,
}

var gPawnActionNames = map[EPawnAction]string{
	PawnActionMove:        "Move",
	PawnActionUseSkill:    "UseSkill",
	PawnActionSkillTarget: "SkillTarget",
	PawnActionTakenDamage: "TakenDamage",
}

func (this EPawnAction) String() string {
	if s, ok := gPawnActionNames[this]; ok {
		return s
	}
	return "EPawnAction(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPawnAction) Set(name string) error {
	if e, ok := gPawnActionValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPawnAction: undefined enum name")
}

func (this EPawnAction) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPawnAction) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPawnAction(val int32) bool {
	return val >= int32(PawnActionMove) && val < int32(PawnActionMax)
}

// EPayType is enumeration
type EPayType uint8

const (
	PayTypeAd   EPayType = 0
	PayTypeItem EPayType = 1
	PayTypeCash EPayType = 2
	PayTypeFree EPayType = 3
)
const PayTypeMax EPayType = 4

var gPayTypeValues = map[string]EPayType{
	"Ad":   PayTypeAd,
	"Item": PayTypeItem,
	"Cash": PayTypeCash,
	"Free": PayTypeFree,
}

var gPayTypeNames = map[EPayType]string{
	PayTypeAd:   "Ad",
	PayTypeItem: "Item",
	PayTypeCash: "Cash",
	PayTypeFree: "Free",
}

func (this EPayType) String() string {
	if s, ok := gPayTypeNames[this]; ok {
		return s
	}
	return "EPayType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPayType) Set(name string) error {
	if e, ok := gPayTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPayType: undefined enum name")
}

func (this EPayType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPayType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPayType(val int32) bool {
	return val >= int32(PayTypeAd) && val < int32(PayTypeMax)
}

// EPvpAttackMultKind is enumeration
type EPvpAttackMultKind uint8

const (
	PvpAttackMultKindGirl EPvpAttackMultKind = 0
	PvpAttackMultKindLord EPvpAttackMultKind = 1
	PvpAttackMultKindMate EPvpAttackMultKind = 2
)
const PvpAttackMultKindMax EPvpAttackMultKind = 3

var gPvpAttackMultKindValues = map[string]EPvpAttackMultKind{
	"Girl": PvpAttackMultKindGirl,
	"Lord": PvpAttackMultKindLord,
	"Mate": PvpAttackMultKindMate,
}

var gPvpAttackMultKindNames = map[EPvpAttackMultKind]string{
	PvpAttackMultKindGirl: "Girl",
	PvpAttackMultKindLord: "Lord",
	PvpAttackMultKindMate: "Mate",
}

func (this EPvpAttackMultKind) String() string {
	if s, ok := gPvpAttackMultKindNames[this]; ok {
		return s
	}
	return "EPvpAttackMultKind(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPvpAttackMultKind) Set(name string) error {
	if e, ok := gPvpAttackMultKindValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPvpAttackMultKind: undefined enum name")
}

func (this EPvpAttackMultKind) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPvpAttackMultKind) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPvpAttackMultKind(val int32) bool {
	return val >= int32(PvpAttackMultKindGirl) && val < int32(PvpAttackMultKindMax)
}

// EIapStore is enumeration
type EIapStore uint8

const (
	IapStoreNone        EIapStore = 0
	IapStoreApple       EIapStore = 1
	IapStoreGoogle      EIapStore = 2
	IapStoreOneStore    EIapStore = 3
	IapStoreGalaxyStore EIapStore = 4
)
const IapStoreMax EIapStore = 5

var gIapStoreValues = map[string]EIapStore{
	"None":        IapStoreNone,
	"Apple":       IapStoreApple,
	"Google":      IapStoreGoogle,
	"OneStore":    IapStoreOneStore,
	"GalaxyStore": IapStoreGalaxyStore,
}

var gIapStoreNames = map[EIapStore]string{
	IapStoreNone:        "None",
	IapStoreApple:       "Apple",
	IapStoreGoogle:      "Google",
	IapStoreOneStore:    "OneStore",
	IapStoreGalaxyStore: "GalaxyStore",
}

func (this EIapStore) String() string {
	if s, ok := gIapStoreNames[this]; ok {
		return s
	}
	return "EIapStore(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EIapStore) Set(name string) error {
	if e, ok := gIapStoreValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EIapStore: undefined enum name")
}

func (this EIapStore) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EIapStore) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidIapStore(val int32) bool {
	return val >= int32(IapStoreNone) && val < int32(IapStoreMax)
}

// EInventoryCategory is enumeration
type EInventoryCategory uint8

const (
	InventoryCategoryNone       EInventoryCategory = 0
	InventoryCategoryItem       EInventoryCategory = 1
	InventoryCategoryCollection EInventoryCategory = 2
)
const InventoryCategoryMax EInventoryCategory = 3

var gInventoryCategoryValues = map[string]EInventoryCategory{
	"None":       InventoryCategoryNone,
	"Item":       InventoryCategoryItem,
	"Collection": InventoryCategoryCollection,
}

var gInventoryCategoryNames = map[EInventoryCategory]string{
	InventoryCategoryNone:       "None",
	InventoryCategoryItem:       "Item",
	InventoryCategoryCollection: "Collection",
}

func (this EInventoryCategory) String() string {
	if s, ok := gInventoryCategoryNames[this]; ok {
		return s
	}
	return "EInventoryCategory(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EInventoryCategory) Set(name string) error {
	if e, ok := gInventoryCategoryValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EInventoryCategory: undefined enum name")
}

func (this EInventoryCategory) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EInventoryCategory) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidInventoryCategory(val int32) bool {
	return val >= int32(InventoryCategoryNone) && val < int32(InventoryCategoryMax)
}

// EPushdEventType is enumeration
type EPushdEventType uint8

const (
	PushdEventTypeSystemMsg      EPushdEventType = 0
	PushdEventTypeChatMsg        EPushdEventType = 1
	PushdEventTypeFetchCanceled  EPushdEventType = 2
	PushdEventTypeFetchTimeout   EPushdEventType = 3
	PushdEventTypeRefreshChannel EPushdEventType = 4
)
const PushdEventTypeMax EPushdEventType = 5

var gPushdEventTypeValues = map[string]EPushdEventType{
	"SystemMsg":      PushdEventTypeSystemMsg,
	"ChatMsg":        PushdEventTypeChatMsg,
	"FetchCanceled":  PushdEventTypeFetchCanceled,
	"FetchTimeout":   PushdEventTypeFetchTimeout,
	"RefreshChannel": PushdEventTypeRefreshChannel,
}

var gPushdEventTypeNames = map[EPushdEventType]string{
	PushdEventTypeSystemMsg:      "SystemMsg",
	PushdEventTypeChatMsg:        "ChatMsg",
	PushdEventTypeFetchCanceled:  "FetchCanceled",
	PushdEventTypeFetchTimeout:   "FetchTimeout",
	PushdEventTypeRefreshChannel: "RefreshChannel",
}

func (this EPushdEventType) String() string {
	if s, ok := gPushdEventTypeNames[this]; ok {
		return s
	}
	return "EPushdEventType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EPushdEventType) Set(name string) error {
	if e, ok := gPushdEventTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EPushdEventType: undefined enum name")
}

func (this EPushdEventType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EPushdEventType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidPushdEventType(val int32) bool {
	return val >= int32(PushdEventTypeSystemMsg) && val < int32(PushdEventTypeMax)
}

// EQuestDomain is enumeration
type EQuestDomain uint8

const (
	QuestDomainGlobal  EQuestDomain = 0
	QuestDomainDgAnt   EQuestDomain = 1
	QuestDomainDgEvent EQuestDomain = 2
	QuestDomainDgMain  EQuestDomain = 3
	QuestDomainAdv     EQuestDomain = 4
	QuestDomainHunt    EQuestDomain = 5
)
const QuestDomainMax EQuestDomain = 6

var gQuestDomainValues = map[string]EQuestDomain{
	"Global":  QuestDomainGlobal,
	"DgAnt":   QuestDomainDgAnt,
	"DgEvent": QuestDomainDgEvent,
	"DgMain":  QuestDomainDgMain,
	"Adv":     QuestDomainAdv,
	"Hunt":    QuestDomainHunt,
}

var gQuestDomainNames = map[EQuestDomain]string{
	QuestDomainGlobal:  "Global",
	QuestDomainDgAnt:   "DgAnt",
	QuestDomainDgEvent: "DgEvent",
	QuestDomainDgMain:  "DgMain",
	QuestDomainAdv:     "Adv",
	QuestDomainHunt:    "Hunt",
}

func (this EQuestDomain) String() string {
	if s, ok := gQuestDomainNames[this]; ok {
		return s
	}
	return "EQuestDomain(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EQuestDomain) Set(name string) error {
	if e, ok := gQuestDomainValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EQuestDomain: undefined enum name")
}

func (this EQuestDomain) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EQuestDomain) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidQuestDomain(val int32) bool {
	return val >= int32(QuestDomainGlobal) && val < int32(QuestDomainMax)
}

// EQuestState is enumeration
type EQuestState uint8

const (
	QuestStateInProgress EQuestState = 0
	QuestStateComplete   EQuestState = 1
	QuestStateRewarded   EQuestState = 2
)
const QuestStateMax EQuestState = 3

var gQuestStateValues = map[string]EQuestState{
	"InProgress": QuestStateInProgress,
	"Complete":   QuestStateComplete,
	"Rewarded":   QuestStateRewarded,
}

var gQuestStateNames = map[EQuestState]string{
	QuestStateInProgress: "InProgress",
	QuestStateComplete:   "Complete",
	QuestStateRewarded:   "Rewarded",
}

func (this EQuestState) String() string {
	if s, ok := gQuestStateNames[this]; ok {
		return s
	}
	return "EQuestState(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EQuestState) Set(name string) error {
	if e, ok := gQuestStateValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EQuestState: undefined enum name")
}

func (this EQuestState) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EQuestState) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidQuestState(val int32) bool {
	return val >= int32(QuestStateInProgress) && val < int32(QuestStateMax)
}

// EQuestType is enumeration
type EQuestType uint8

const (
	QuestTypeHeroLv                     EQuestType = 0
	QuestTypeDarkLv                     EQuestType = 1
	QuestTypeCreateTalent               EQuestType = 2
	QuestTypeKillAreaBoss               EQuestType = 3
	QuestTypeCompleteQuestPack          EQuestType = 4
	QuestTypeOpenAllJa                  EQuestType = 5
	QuestTypeAccEnchantJa               EQuestType = 6
	QuestTypeSummonWeapon               EQuestType = 7
	QuestTypeSummonArmor                EQuestType = 8
	QuestTypeSummonSkill                EQuestType = 9
	QuestTypeSpendItem                  EQuestType = 10
	QuestTypeKillMonVariationPackNo     EQuestType = 11
	QuestTypeKillMonVariationPackNoAdv  EQuestType = 12
	QuestTypeKillMonVariationPackNoHunt EQuestType = 13
	QuestTypeKillMonGrade               EQuestType = 14
	QuestTypeKillMonGradeAdv            EQuestType = 15
	QuestTypeKillMonGradeHunt           EQuestType = 16
	QuestTypeKillMonType                EQuestType = 17
	QuestTypeKillMonTypeAdv             EQuestType = 18
	QuestTypeKillMonTypeHunt            EQuestType = 19
	QuestTypeStageClear                 EQuestType = 20
	QuestTypeEnchantEquipWeapon         EQuestType = 21
	QuestTypeEnchantEquipArmor          EQuestType = 22
	QuestTypeEnchantSkill               EQuestType = 23
	QuestTypeDgMainClear                EQuestType = 24
	QuestTypeSelectJob                  EQuestType = 25
	QuestTypeConfirmTalentGrade         EQuestType = 26
	QuestTypeDgAntTraining              EQuestType = 27
	QuestTypeDgAntCamping               EQuestType = 28
	QuestTypeDgAntClear                 EQuestType = 29
	QuestTypeStatGachaLv                EQuestType = 30
	QuestTypeStatGachaAttrGrade         EQuestType = 31
	QuestTypeEquipSkillGrade            EQuestType = 32
	QuestTypeGetTimeReward              EQuestType = 33
	QuestTypeCombatPower                EQuestType = 34
	QuestTypeMateLearnSkill             EQuestType = 35
	QuestTypeMateEnchantSkill           EQuestType = 36
	QuestTypeMateEquipSkill             EQuestType = 37
	QuestTypeWeaponMasteryStep          EQuestType = 38
	QuestTypeSkillAuto                  EQuestType = 39
	QuestTypeStanceChange               EQuestType = 40
	QuestTypeDgEventClear               EQuestType = 41
	QuestTypeTalentAutoGrade            EQuestType = 42
	QuestTypeMateSkillAuto              EQuestType = 43
	QuestTypeHeroMove                   EQuestType = 44
	QuestTypeHuntEnter                  EQuestType = 45
	QuestTypeHuntComplete               EQuestType = 46
	QuestTypeMatePlacement              EQuestType = 47
	QuestTypeSpendCash                  EQuestType = 48
	QuestTypeGetItem                    EQuestType = 49
	QuestTypeSpendCashLike              EQuestType = 50
	QuestTypeGuildRaidKill              EQuestType = 51
	QuestTypeGuildDonate                EQuestType = 52
	QuestTypeGuildBulkNego              EQuestType = 53
	QuestTypeGuildJoin                  EQuestType = 54
	QuestTypeInviteFriend               EQuestType = 55
	QuestTypeInvitedFriendLv            EQuestType = 56
	QuestTypeMateStageClear             EQuestType = 57
	QuestTypeArenaEnter                 EQuestType = 58
)
const QuestTypeMax EQuestType = 59

var gQuestTypeValues = map[string]EQuestType{
	"HeroLv":                     QuestTypeHeroLv,
	"DarkLv":                     QuestTypeDarkLv,
	"CreateTalent":               QuestTypeCreateTalent,
	"KillAreaBoss":               QuestTypeKillAreaBoss,
	"CompleteQuestPack":          QuestTypeCompleteQuestPack,
	"OpenAllJa":                  QuestTypeOpenAllJa,
	"AccEnchantJa":               QuestTypeAccEnchantJa,
	"SummonWeapon":               QuestTypeSummonWeapon,
	"SummonArmor":                QuestTypeSummonArmor,
	"SummonSkill":                QuestTypeSummonSkill,
	"SpendItem":                  QuestTypeSpendItem,
	"KillMonVariationPackNo":     QuestTypeKillMonVariationPackNo,
	"KillMonVariationPackNoAdv":  QuestTypeKillMonVariationPackNoAdv,
	"KillMonVariationPackNoHunt": QuestTypeKillMonVariationPackNoHunt,
	"KillMonGrade":               QuestTypeKillMonGrade,
	"KillMonGradeAdv":            QuestTypeKillMonGradeAdv,
	"KillMonGradeHunt":           QuestTypeKillMonGradeHunt,
	"KillMonType":                QuestTypeKillMonType,
	"KillMonTypeAdv":             QuestTypeKillMonTypeAdv,
	"KillMonTypeHunt":            QuestTypeKillMonTypeHunt,
	"StageClear":                 QuestTypeStageClear,
	"EnchantEquipWeapon":         QuestTypeEnchantEquipWeapon,
	"EnchantEquipArmor":          QuestTypeEnchantEquipArmor,
	"EnchantSkill":               QuestTypeEnchantSkill,
	"DgMainClear":                QuestTypeDgMainClear,
	"SelectJob":                  QuestTypeSelectJob,
	"ConfirmTalentGrade":         QuestTypeConfirmTalentGrade,
	"DgAntTraining":              QuestTypeDgAntTraining,
	"DgAntCamping":               QuestTypeDgAntCamping,
	"DgAntClear":                 QuestTypeDgAntClear,
	"StatGachaLv":                QuestTypeStatGachaLv,
	"StatGachaAttrGrade":         QuestTypeStatGachaAttrGrade,
	"EquipSkillGrade":            QuestTypeEquipSkillGrade,
	"GetTimeReward":              QuestTypeGetTimeReward,
	"CombatPower":                QuestTypeCombatPower,
	"MateLearnSkill":             QuestTypeMateLearnSkill,
	"MateEnchantSkill":           QuestTypeMateEnchantSkill,
	"MateEquipSkill":             QuestTypeMateEquipSkill,
	"WeaponMasteryStep":          QuestTypeWeaponMasteryStep,
	"SkillAuto":                  QuestTypeSkillAuto,
	"StanceChange":               QuestTypeStanceChange,
	"DgEventClear":               QuestTypeDgEventClear,
	"TalentAutoGrade":            QuestTypeTalentAutoGrade,
	"MateSkillAuto":              QuestTypeMateSkillAuto,
	"HeroMove":                   QuestTypeHeroMove,
	"HuntEnter":                  QuestTypeHuntEnter,
	"HuntComplete":               QuestTypeHuntComplete,
	"MatePlacement":              QuestTypeMatePlacement,
	"SpendCash":                  QuestTypeSpendCash,
	"GetItem":                    QuestTypeGetItem,
	"SpendCashLike":              QuestTypeSpendCashLike,
	"GuildRaidKill":              QuestTypeGuildRaidKill,
	"GuildDonate":                QuestTypeGuildDonate,
	"GuildBulkNego":              QuestTypeGuildBulkNego,
	"GuildJoin":                  QuestTypeGuildJoin,
	"InviteFriend":               QuestTypeInviteFriend,
	"InvitedFriendLv":            QuestTypeInvitedFriendLv,
	"MateStageClear":             QuestTypeMateStageClear,
	"ArenaEnter":                 QuestTypeArenaEnter,
}

var gQuestTypeNames = map[EQuestType]string{
	QuestTypeHeroLv:                     "HeroLv",
	QuestTypeDarkLv:                     "DarkLv",
	QuestTypeCreateTalent:               "CreateTalent",
	QuestTypeKillAreaBoss:               "KillAreaBoss",
	QuestTypeCompleteQuestPack:          "CompleteQuestPack",
	QuestTypeOpenAllJa:                  "OpenAllJa",
	QuestTypeAccEnchantJa:               "AccEnchantJa",
	QuestTypeSummonWeapon:               "SummonWeapon",
	QuestTypeSummonArmor:                "SummonArmor",
	QuestTypeSummonSkill:                "SummonSkill",
	QuestTypeSpendItem:                  "SpendItem",
	QuestTypeKillMonVariationPackNo:     "KillMonVariationPackNo",
	QuestTypeKillMonVariationPackNoAdv:  "KillMonVariationPackNoAdv",
	QuestTypeKillMonVariationPackNoHunt: "KillMonVariationPackNoHunt",
	QuestTypeKillMonGrade:               "KillMonGrade",
	QuestTypeKillMonGradeAdv:            "KillMonGradeAdv",
	QuestTypeKillMonGradeHunt:           "KillMonGradeHunt",
	QuestTypeKillMonType:                "KillMonType",
	QuestTypeKillMonTypeAdv:             "KillMonTypeAdv",
	QuestTypeKillMonTypeHunt:            "KillMonTypeHunt",
	QuestTypeStageClear:                 "StageClear",
	QuestTypeEnchantEquipWeapon:         "EnchantEquipWeapon",
	QuestTypeEnchantEquipArmor:          "EnchantEquipArmor",
	QuestTypeEnchantSkill:               "EnchantSkill",
	QuestTypeDgMainClear:                "DgMainClear",
	QuestTypeSelectJob:                  "SelectJob",
	QuestTypeConfirmTalentGrade:         "ConfirmTalentGrade",
	QuestTypeDgAntTraining:              "DgAntTraining",
	QuestTypeDgAntCamping:               "DgAntCamping",
	QuestTypeDgAntClear:                 "DgAntClear",
	QuestTypeStatGachaLv:                "StatGachaLv",
	QuestTypeStatGachaAttrGrade:         "StatGachaAttrGrade",
	QuestTypeEquipSkillGrade:            "EquipSkillGrade",
	QuestTypeGetTimeReward:              "GetTimeReward",
	QuestTypeCombatPower:                "CombatPower",
	QuestTypeMateLearnSkill:             "MateLearnSkill",
	QuestTypeMateEnchantSkill:           "MateEnchantSkill",
	QuestTypeMateEquipSkill:             "MateEquipSkill",
	QuestTypeWeaponMasteryStep:          "WeaponMasteryStep",
	QuestTypeSkillAuto:                  "SkillAuto",
	QuestTypeStanceChange:               "StanceChange",
	QuestTypeDgEventClear:               "DgEventClear",
	QuestTypeTalentAutoGrade:            "TalentAutoGrade",
	QuestTypeMateSkillAuto:              "MateSkillAuto",
	QuestTypeHeroMove:                   "HeroMove",
	QuestTypeHuntEnter:                  "HuntEnter",
	QuestTypeHuntComplete:               "HuntComplete",
	QuestTypeMatePlacement:              "MatePlacement",
	QuestTypeSpendCash:                  "SpendCash",
	QuestTypeGetItem:                    "GetItem",
	QuestTypeSpendCashLike:              "SpendCashLike",
	QuestTypeGuildRaidKill:              "GuildRaidKill",
	QuestTypeGuildDonate:                "GuildDonate",
	QuestTypeGuildBulkNego:              "GuildBulkNego",
	QuestTypeGuildJoin:                  "GuildJoin",
	QuestTypeInviteFriend:               "InviteFriend",
	QuestTypeInvitedFriendLv:            "InvitedFriendLv",
	QuestTypeMateStageClear:             "MateStageClear",
	QuestTypeArenaEnter:                 "ArenaEnter",
}

func (this EQuestType) String() string {
	if s, ok := gQuestTypeNames[this]; ok {
		return s
	}
	return "EQuestType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EQuestType) Set(name string) error {
	if e, ok := gQuestTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EQuestType: undefined enum name")
}

func (this EQuestType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EQuestType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidQuestType(val int32) bool {
	return val >= int32(QuestTypeHeroLv) && val < int32(QuestTypeMax)
}

// ERankingCategorySkinType is enumeration
type ERankingCategorySkinType uint8

const (
	RankingCategorySkinTypeNormal ERankingCategorySkinType = 0
	RankingCategorySkinTypeEvent  ERankingCategorySkinType = 1
)
const RankingCategorySkinTypeMax ERankingCategorySkinType = 2

var gRankingCategorySkinTypeValues = map[string]ERankingCategorySkinType{
	"Normal": RankingCategorySkinTypeNormal,
	"Event":  RankingCategorySkinTypeEvent,
}

var gRankingCategorySkinTypeNames = map[ERankingCategorySkinType]string{
	RankingCategorySkinTypeNormal: "Normal",
	RankingCategorySkinTypeEvent:  "Event",
}

func (this ERankingCategorySkinType) String() string {
	if s, ok := gRankingCategorySkinTypeNames[this]; ok {
		return s
	}
	return "ERankingCategorySkinType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ERankingCategorySkinType) Set(name string) error {
	if e, ok := gRankingCategorySkinTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ERankingCategorySkinType: undefined enum name")
}

func (this ERankingCategorySkinType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ERankingCategorySkinType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidRankingCategorySkinType(val int32) bool {
	return val >= int32(RankingCategorySkinTypeNormal) && val < int32(RankingCategorySkinTypeMax)
}

// ERankingType is enumeration
type ERankingType uint8

const (
	RankingTypeStage                         ERankingType = 0
	RankingTypeAntMagic                      ERankingType = 1
	RankingTypeAntPhysical                   ERankingType = 2
	RankingTypeFestivalSummonSkill           ERankingType = 3
	RankingTypeFestivalStage                 ERankingType = 4
	RankingTypeFestivalSummonWeapon          ERankingType = 5
	RankingTypeFestivalSummonArmor           ERankingType = 6
	RankingTypeFestivalLumi                  ERankingType = 7
	RankingTypeFestivalDgTraining            ERankingType = 8
	RankingTypeFestivalWeaponMasteryMagic    ERankingType = 9
	RankingTypeFestivalWeaponMasteryPhysical ERankingType = 10
	RankingTypeEventPass1                    ERankingType = 11
	RankingTypeEventPass2                    ERankingType = 12
	RankingTypeEventDg1                      ERankingType = 13
	RankingTypeEventDg2                      ERankingType = 14
	RankingTypeDgMain1                       ERankingType = 15
	RankingTypeDgMain2                       ERankingType = 16
	RankingTypeGuildReyja                    ERankingType = 17
	RankingTypeGuildMemberReyja              ERankingType = 18
	RankingTypeGuildRaid                     ERankingType = 19
	RankingTypeArenaGirlDaily                ERankingType = 20
	RankingTypeArenaGirlWeekly               ERankingType = 21
	RankingTypeArenaLordDaily                ERankingType = 22
	RankingTypeArenaLordWeekly               ERankingType = 23
	RankingTypeGuildRaidUser                 ERankingType = 24
	RankingTypeMateStage                     ERankingType = 25
	RankingTypeFestivalSummonRelic           ERankingType = 26
)
const RankingTypeMax ERankingType = 27

var gRankingTypeValues = map[string]ERankingType{
	"Stage":                         RankingTypeStage,
	"AntMagic":                      RankingTypeAntMagic,
	"AntPhysical":                   RankingTypeAntPhysical,
	"FestivalSummonSkill":           RankingTypeFestivalSummonSkill,
	"FestivalStage":                 RankingTypeFestivalStage,
	"FestivalSummonWeapon":          RankingTypeFestivalSummonWeapon,
	"FestivalSummonArmor":           RankingTypeFestivalSummonArmor,
	"FestivalLumi":                  RankingTypeFestivalLumi,
	"FestivalDgTraining":            RankingTypeFestivalDgTraining,
	"FestivalWeaponMasteryMagic":    RankingTypeFestivalWeaponMasteryMagic,
	"FestivalWeaponMasteryPhysical": RankingTypeFestivalWeaponMasteryPhysical,
	"EventPass1":                    RankingTypeEventPass1,
	"EventPass2":                    RankingTypeEventPass2,
	"EventDg1":                      RankingTypeEventDg1,
	"EventDg2":                      RankingTypeEventDg2,
	"DgMain1":                       RankingTypeDgMain1,
	"DgMain2":                       RankingTypeDgMain2,
	"GuildReyja":                    RankingTypeGuildReyja,
	"GuildMemberReyja":              RankingTypeGuildMemberReyja,
	"GuildRaid":                     RankingTypeGuildRaid,
	"ArenaGirlDaily":                RankingTypeArenaGirlDaily,
	"ArenaGirlWeekly":               RankingTypeArenaGirlWeekly,
	"ArenaLordDaily":                RankingTypeArenaLordDaily,
	"ArenaLordWeekly":               RankingTypeArenaLordWeekly,
	"GuildRaidUser":                 RankingTypeGuildRaidUser,
	"MateStage":                     RankingTypeMateStage,
	"FestivalSummonRelic":           RankingTypeFestivalSummonRelic,
}

var gRankingTypeNames = map[ERankingType]string{
	RankingTypeStage:                         "Stage",
	RankingTypeAntMagic:                      "AntMagic",
	RankingTypeAntPhysical:                   "AntPhysical",
	RankingTypeFestivalSummonSkill:           "FestivalSummonSkill",
	RankingTypeFestivalStage:                 "FestivalStage",
	RankingTypeFestivalSummonWeapon:          "FestivalSummonWeapon",
	RankingTypeFestivalSummonArmor:           "FestivalSummonArmor",
	RankingTypeFestivalLumi:                  "FestivalLumi",
	RankingTypeFestivalDgTraining:            "FestivalDgTraining",
	RankingTypeFestivalWeaponMasteryMagic:    "FestivalWeaponMasteryMagic",
	RankingTypeFestivalWeaponMasteryPhysical: "FestivalWeaponMasteryPhysical",
	RankingTypeEventPass1:                    "EventPass1",
	RankingTypeEventPass2:                    "EventPass2",
	RankingTypeEventDg1:                      "EventDg1",
	RankingTypeEventDg2:                      "EventDg2",
	RankingTypeDgMain1:                       "DgMain1",
	RankingTypeDgMain2:                       "DgMain2",
	RankingTypeGuildReyja:                    "GuildReyja",
	RankingTypeGuildMemberReyja:              "GuildMemberReyja",
	RankingTypeGuildRaid:                     "GuildRaid",
	RankingTypeArenaGirlDaily:                "ArenaGirlDaily",
	RankingTypeArenaGirlWeekly:               "ArenaGirlWeekly",
	RankingTypeArenaLordDaily:                "ArenaLordDaily",
	RankingTypeArenaLordWeekly:               "ArenaLordWeekly",
	RankingTypeGuildRaidUser:                 "GuildRaidUser",
	RankingTypeMateStage:                     "MateStage",
	RankingTypeFestivalSummonRelic:           "FestivalSummonRelic",
}

func (this ERankingType) String() string {
	if s, ok := gRankingTypeNames[this]; ok {
		return s
	}
	return "ERankingType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ERankingType) Set(name string) error {
	if e, ok := gRankingTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ERankingType: undefined enum name")
}

func (this ERankingType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ERankingType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidRankingType(val int32) bool {
	return val >= int32(RankingTypeStage) && val < int32(RankingTypeMax)
}

// EReactCase is enumeration
type EReactCase uint8

const (
	ReactCaseNone        EReactCase = 0
	ReactCaseHit         EReactCase = 1
	ReactCaseCastNormal  EReactCase = 2
	ReactCaseDead        EReactCase = 3
	ReactCaseHpRatioLess EReactCase = 4
	ReactCaseMpRatioLess EReactCase = 5
	ReactCaseNormalCri   EReactCase = 6
	ReactCaseActiveCri   EReactCase = 7
)
const ReactCaseMax EReactCase = 8

var gReactCaseValues = map[string]EReactCase{
	"None":        ReactCaseNone,
	"Hit":         ReactCaseHit,
	"CastNormal":  ReactCaseCastNormal,
	"Dead":        ReactCaseDead,
	"HpRatioLess": ReactCaseHpRatioLess,
	"MpRatioLess": ReactCaseMpRatioLess,
	"NormalCri":   ReactCaseNormalCri,
	"ActiveCri":   ReactCaseActiveCri,
}

var gReactCaseNames = map[EReactCase]string{
	ReactCaseNone:        "None",
	ReactCaseHit:         "Hit",
	ReactCaseCastNormal:  "CastNormal",
	ReactCaseDead:        "Dead",
	ReactCaseHpRatioLess: "HpRatioLess",
	ReactCaseMpRatioLess: "MpRatioLess",
	ReactCaseNormalCri:   "NormalCri",
	ReactCaseActiveCri:   "ActiveCri",
}

func (this EReactCase) String() string {
	if s, ok := gReactCaseNames[this]; ok {
		return s
	}
	return "EReactCase(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EReactCase) Set(name string) error {
	if e, ok := gReactCaseValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EReactCase: undefined enum name")
}

func (this EReactCase) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EReactCase) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidReactCase(val int32) bool {
	return val >= int32(ReactCaseNone) && val < int32(ReactCaseMax)
}

// EResetContent is enumeration
type EResetContent uint8

const (
	ResetContentHunt                          EResetContent = 0
	ResetContentSummon                        EResetContent = 1
	ResetContentShopDaily                     EResetContent = 2
	ResetContentShopWeekly                    EResetContent = 3
	ResetContentShopMonthly                   EResetContent = 4
	ResetContentCheckInDaily                  EResetContent = 5
	ResetContentTicketDaily                   EResetContent = 6
	ResetContentTicketWeekly                  EResetContent = 7
	ResetContentTicketMonthly                 EResetContent = 8
	ResetContentAdvWeekly                     EResetContent = 9
	ResetContentDgWeekly                      EResetContent = 10
	ResetContentFestivalSummonSkill           EResetContent = 11
	ResetContentFestivalStage                 EResetContent = 12
	ResetContentFestivalSummonWeapon          EResetContent = 13
	ResetContentFestivalSummonArmor           EResetContent = 14
	ResetContentFestivalLumi                  EResetContent = 15
	ResetContentFestivalDgTraining            EResetContent = 16
	ResetContentFestivalWeaponMasteryMagic    EResetContent = 17
	ResetContentFestivalWeaponMasteryPhysical EResetContent = 18
	ResetContentEvent1                        EResetContent = 19
	ResetContentEvent2                        EResetContent = 20
	ResetContentGuildDaily                    EResetContent = 21
	ResetContentGuildContribWeekly            EResetContent = 22
	ResetContentArenaDaily                    EResetContent = 23
	ResetContentArenaWeekly                   EResetContent = 24
	ResetContentBattlefieldDaily              EResetContent = 25
	ResetContentGuildRaid                     EResetContent = 26
	ResetContentFestivalSummonRelic           EResetContent = 27
	ResetContentAdvDaily                      EResetContent = 28
)
const ResetContentMax EResetContent = 29

var gResetContentValues = map[string]EResetContent{
	"Hunt":                          ResetContentHunt,
	"Summon":                        ResetContentSummon,
	"ShopDaily":                     ResetContentShopDaily,
	"ShopWeekly":                    ResetContentShopWeekly,
	"ShopMonthly":                   ResetContentShopMonthly,
	"CheckInDaily":                  ResetContentCheckInDaily,
	"TicketDaily":                   ResetContentTicketDaily,
	"TicketWeekly":                  ResetContentTicketWeekly,
	"TicketMonthly":                 ResetContentTicketMonthly,
	"AdvWeekly":                     ResetContentAdvWeekly,
	"DgWeekly":                      ResetContentDgWeekly,
	"FestivalSummonSkill":           ResetContentFestivalSummonSkill,
	"FestivalStage":                 ResetContentFestivalStage,
	"FestivalSummonWeapon":          ResetContentFestivalSummonWeapon,
	"FestivalSummonArmor":           ResetContentFestivalSummonArmor,
	"FestivalLumi":                  ResetContentFestivalLumi,
	"FestivalDgTraining":            ResetContentFestivalDgTraining,
	"FestivalWeaponMasteryMagic":    ResetContentFestivalWeaponMasteryMagic,
	"FestivalWeaponMasteryPhysical": ResetContentFestivalWeaponMasteryPhysical,
	"Event1":                        ResetContentEvent1,
	"Event2":                        ResetContentEvent2,
	"GuildDaily":                    ResetContentGuildDaily,
	"GuildContribWeekly":            ResetContentGuildContribWeekly,
	"ArenaDaily":                    ResetContentArenaDaily,
	"ArenaWeekly":                   ResetContentArenaWeekly,
	"BattlefieldDaily":              ResetContentBattlefieldDaily,
	"GuildRaid":                     ResetContentGuildRaid,
	"FestivalSummonRelic":           ResetContentFestivalSummonRelic,
	"AdvDaily":                      ResetContentAdvDaily,
}

var gResetContentNames = map[EResetContent]string{
	ResetContentHunt:                          "Hunt",
	ResetContentSummon:                        "Summon",
	ResetContentShopDaily:                     "ShopDaily",
	ResetContentShopWeekly:                    "ShopWeekly",
	ResetContentShopMonthly:                   "ShopMonthly",
	ResetContentCheckInDaily:                  "CheckInDaily",
	ResetContentTicketDaily:                   "TicketDaily",
	ResetContentTicketWeekly:                  "TicketWeekly",
	ResetContentTicketMonthly:                 "TicketMonthly",
	ResetContentAdvWeekly:                     "AdvWeekly",
	ResetContentDgWeekly:                      "DgWeekly",
	ResetContentFestivalSummonSkill:           "FestivalSummonSkill",
	ResetContentFestivalStage:                 "FestivalStage",
	ResetContentFestivalSummonWeapon:          "FestivalSummonWeapon",
	ResetContentFestivalSummonArmor:           "FestivalSummonArmor",
	ResetContentFestivalLumi:                  "FestivalLumi",
	ResetContentFestivalDgTraining:            "FestivalDgTraining",
	ResetContentFestivalWeaponMasteryMagic:    "FestivalWeaponMasteryMagic",
	ResetContentFestivalWeaponMasteryPhysical: "FestivalWeaponMasteryPhysical",
	ResetContentEvent1:                        "Event1",
	ResetContentEvent2:                        "Event2",
	ResetContentGuildDaily:                    "GuildDaily",
	ResetContentGuildContribWeekly:            "GuildContribWeekly",
	ResetContentArenaDaily:                    "ArenaDaily",
	ResetContentArenaWeekly:                   "ArenaWeekly",
	ResetContentBattlefieldDaily:              "BattlefieldDaily",
	ResetContentGuildRaid:                     "GuildRaid",
	ResetContentFestivalSummonRelic:           "FestivalSummonRelic",
	ResetContentAdvDaily:                      "AdvDaily",
}

func (this EResetContent) String() string {
	if s, ok := gResetContentNames[this]; ok {
		return s
	}
	return "EResetContent(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EResetContent) Set(name string) error {
	if e, ok := gResetContentValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EResetContent: undefined enum name")
}

func (this EResetContent) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EResetContent) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidResetContent(val int32) bool {
	return val >= int32(ResetContentHunt) && val < int32(ResetContentMax)
}

// EResetCycle is enumeration
type EResetCycle uint8

const (
	ResetCycleOnce    EResetCycle = 0
	ResetCycleDaily   EResetCycle = 1
	ResetCycleWeekly  EResetCycle = 2
	ResetCycleMonthly EResetCycle = 3
)
const ResetCycleMax EResetCycle = 4

var gResetCycleValues = map[string]EResetCycle{
	"Once":    ResetCycleOnce,
	"Daily":   ResetCycleDaily,
	"Weekly":  ResetCycleWeekly,
	"Monthly": ResetCycleMonthly,
}

var gResetCycleNames = map[EResetCycle]string{
	ResetCycleOnce:    "Once",
	ResetCycleDaily:   "Daily",
	ResetCycleWeekly:  "Weekly",
	ResetCycleMonthly: "Monthly",
}

func (this EResetCycle) String() string {
	if s, ok := gResetCycleNames[this]; ok {
		return s
	}
	return "EResetCycle(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EResetCycle) Set(name string) error {
	if e, ok := gResetCycleValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EResetCycle: undefined enum name")
}

func (this EResetCycle) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EResetCycle) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidResetCycle(val int32) bool {
	return val >= int32(ResetCycleOnce) && val < int32(ResetCycleMax)
}

// ERouletteAnimType is enumeration
type ERouletteAnimType uint8

const (
	RouletteAnimTypeIdle         ERouletteAnimType = 0
	RouletteAnimTypeIdleNoItem   ERouletteAnimType = 1
	RouletteAnimTypeTouch        ERouletteAnimType = 2
	RouletteAnimTypeTouchLucky   ERouletteAnimType = 3
	RouletteAnimTypeTouchNoItem  ERouletteAnimType = 4
	RouletteAnimTypeIdleSpinning ERouletteAnimType = 5
	RouletteAnimTypeStopping     ERouletteAnimType = 6
)
const RouletteAnimTypeMax ERouletteAnimType = 7

var gRouletteAnimTypeValues = map[string]ERouletteAnimType{
	"Idle":         RouletteAnimTypeIdle,
	"IdleNoItem":   RouletteAnimTypeIdleNoItem,
	"Touch":        RouletteAnimTypeTouch,
	"TouchLucky":   RouletteAnimTypeTouchLucky,
	"TouchNoItem":  RouletteAnimTypeTouchNoItem,
	"IdleSpinning": RouletteAnimTypeIdleSpinning,
	"Stopping":     RouletteAnimTypeStopping,
}

var gRouletteAnimTypeNames = map[ERouletteAnimType]string{
	RouletteAnimTypeIdle:         "Idle",
	RouletteAnimTypeIdleNoItem:   "IdleNoItem",
	RouletteAnimTypeTouch:        "Touch",
	RouletteAnimTypeTouchLucky:   "TouchLucky",
	RouletteAnimTypeTouchNoItem:  "TouchNoItem",
	RouletteAnimTypeIdleSpinning: "IdleSpinning",
	RouletteAnimTypeStopping:     "Stopping",
}

func (this ERouletteAnimType) String() string {
	if s, ok := gRouletteAnimTypeNames[this]; ok {
		return s
	}
	return "ERouletteAnimType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ERouletteAnimType) Set(name string) error {
	if e, ok := gRouletteAnimTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ERouletteAnimType: undefined enum name")
}

func (this ERouletteAnimType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ERouletteAnimType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidRouletteAnimType(val int32) bool {
	return val >= int32(RouletteAnimTypeIdle) && val < int32(RouletteAnimTypeMax)
}

// ERouletteType is enumeration
type ERouletteType uint8

const (
	RouletteTypeMenuLuck           ERouletteType = 0
	RouletteTypeEventDiamond       ERouletteType = 1
	RouletteTypeManekineko         ERouletteType = 2
	RouletteTypeEventCollaboration ERouletteType = 3
)
const RouletteTypeMax ERouletteType = 4

var gRouletteTypeValues = map[string]ERouletteType{
	"MenuLuck":           RouletteTypeMenuLuck,
	"EventDiamond":       RouletteTypeEventDiamond,
	"Manekineko":         RouletteTypeManekineko,
	"EventCollaboration": RouletteTypeEventCollaboration,
}

var gRouletteTypeNames = map[ERouletteType]string{
	RouletteTypeMenuLuck:           "MenuLuck",
	RouletteTypeEventDiamond:       "EventDiamond",
	RouletteTypeManekineko:         "Manekineko",
	RouletteTypeEventCollaboration: "EventCollaboration",
}

func (this ERouletteType) String() string {
	if s, ok := gRouletteTypeNames[this]; ok {
		return s
	}
	return "ERouletteType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ERouletteType) Set(name string) error {
	if e, ok := gRouletteTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ERouletteType: undefined enum name")
}

func (this ERouletteType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ERouletteType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidRouletteType(val int32) bool {
	return val >= int32(RouletteTypeMenuLuck) && val < int32(RouletteTypeMax)
}

// EShopPurpose is enumeration
type EShopPurpose uint8

const (
	ShopPurposeMain       EShopPurpose = 0
	ShopPurposePass       EShopPurpose = 1
	ShopPurposeFestival   EShopPurpose = 2
	ShopPurposeEvent1     EShopPurpose = 3
	ShopPurposeEvent2     EShopPurpose = 4
	ShopPurposeDayMission EShopPurpose = 5
	ShopPurposeHotDeal    EShopPurpose = 6
	ShopPurposeDgAnt      EShopPurpose = 7
	ShopPurposeHidden     EShopPurpose = 8
	ShopPurposeGuild      EShopPurpose = 9
)
const ShopPurposeMax EShopPurpose = 10

var gShopPurposeValues = map[string]EShopPurpose{
	"Main":       ShopPurposeMain,
	"Pass":       ShopPurposePass,
	"Festival":   ShopPurposeFestival,
	"Event1":     ShopPurposeEvent1,
	"Event2":     ShopPurposeEvent2,
	"DayMission": ShopPurposeDayMission,
	"HotDeal":    ShopPurposeHotDeal,
	"DgAnt":      ShopPurposeDgAnt,
	"Hidden":     ShopPurposeHidden,
	"Guild":      ShopPurposeGuild,
}

var gShopPurposeNames = map[EShopPurpose]string{
	ShopPurposeMain:       "Main",
	ShopPurposePass:       "Pass",
	ShopPurposeFestival:   "Festival",
	ShopPurposeEvent1:     "Event1",
	ShopPurposeEvent2:     "Event2",
	ShopPurposeDayMission: "DayMission",
	ShopPurposeHotDeal:    "HotDeal",
	ShopPurposeDgAnt:      "DgAnt",
	ShopPurposeHidden:     "Hidden",
	ShopPurposeGuild:      "Guild",
}

func (this EShopPurpose) String() string {
	if s, ok := gShopPurposeNames[this]; ok {
		return s
	}
	return "EShopPurpose(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EShopPurpose) Set(name string) error {
	if e, ok := gShopPurposeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EShopPurpose: undefined enum name")
}

func (this EShopPurpose) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EShopPurpose) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidShopPurpose(val int32) bool {
	return val >= int32(ShopPurposeMain) && val < int32(ShopPurposeMax)
}

// EShopPopupType is enumeration
type EShopPopupType uint8

const (
	ShopPopupTypePackage     EShopPopupType = 0
	ShopPopupTypeBulk        EShopPopupType = 1
	ShopPopupTypeSnap        EShopPopupType = 2
	ShopPopupTypeSnapPackage EShopPopupType = 3
)
const ShopPopupTypeMax EShopPopupType = 4

var gShopPopupTypeValues = map[string]EShopPopupType{
	"Package":     ShopPopupTypePackage,
	"Bulk":        ShopPopupTypeBulk,
	"Snap":        ShopPopupTypeSnap,
	"SnapPackage": ShopPopupTypeSnapPackage,
}

var gShopPopupTypeNames = map[EShopPopupType]string{
	ShopPopupTypePackage:     "Package",
	ShopPopupTypeBulk:        "Bulk",
	ShopPopupTypeSnap:        "Snap",
	ShopPopupTypeSnapPackage: "SnapPackage",
}

func (this EShopPopupType) String() string {
	if s, ok := gShopPopupTypeNames[this]; ok {
		return s
	}
	return "EShopPopupType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EShopPopupType) Set(name string) error {
	if e, ok := gShopPopupTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EShopPopupType: undefined enum name")
}

func (this EShopPopupType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EShopPopupType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidShopPopupType(val int32) bool {
	return val >= int32(ShopPopupTypePackage) && val < int32(ShopPopupTypeMax)
}

// ESkillEffect is enumeration
type ESkillEffect uint8

const (
	SkillEffectDamage       ESkillEffect = 0
	SkillEffectHeal         ESkillEffect = 1
	SkillEffectRush         ESkillEffect = 2
	SkillEffectSummon       ESkillEffect = 3
	SkillEffectPulling      ESkillEffect = 4
	SkillEffectSwitchStance ESkillEffect = 5
)
const SkillEffectMax ESkillEffect = 6

var gSkillEffectValues = map[string]ESkillEffect{
	"Damage":       SkillEffectDamage,
	"Heal":         SkillEffectHeal,
	"Rush":         SkillEffectRush,
	"Summon":       SkillEffectSummon,
	"Pulling":      SkillEffectPulling,
	"SwitchStance": SkillEffectSwitchStance,
}

var gSkillEffectNames = map[ESkillEffect]string{
	SkillEffectDamage:       "Damage",
	SkillEffectHeal:         "Heal",
	SkillEffectRush:         "Rush",
	SkillEffectSummon:       "Summon",
	SkillEffectPulling:      "Pulling",
	SkillEffectSwitchStance: "SwitchStance",
}

func (this ESkillEffect) String() string {
	if s, ok := gSkillEffectNames[this]; ok {
		return s
	}
	return "ESkillEffect(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillEffect) Set(name string) error {
	if e, ok := gSkillEffectValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillEffect: undefined enum name")
}

func (this ESkillEffect) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillEffect) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillEffect(val int32) bool {
	return val >= int32(SkillEffectDamage) && val < int32(SkillEffectMax)
}

// ESkillEffectAreaOrigin is enumeration
type ESkillEffectAreaOrigin uint8

const (
	SkillEffectAreaOriginNone                 ESkillEffectAreaOrigin = 0
	SkillEffectAreaOriginSelf                 ESkillEffectAreaOrigin = 1
	SkillEffectAreaOriginTarget               ESkillEffectAreaOrigin = 2
	SkillEffectAreaOriginWorld                ESkillEffectAreaOrigin = 3
	SkillEffectAreaOriginMyTeamAll            ESkillEffectAreaOrigin = 4
	SkillEffectAreaOriginEnemyAll             ESkillEffectAreaOrigin = 5
	SkillEffectAreaOriginEnemyTargetCount     ESkillEffectAreaOrigin = 6
	SkillEffectAreaOriginEnemyTargetCountDesc ESkillEffectAreaOrigin = 7
	SkillEffectAreaOriginEnemyRandom          ESkillEffectAreaOrigin = 8
)
const SkillEffectAreaOriginMax ESkillEffectAreaOrigin = 9

var gSkillEffectAreaOriginValues = map[string]ESkillEffectAreaOrigin{
	"None":                 SkillEffectAreaOriginNone,
	"Self":                 SkillEffectAreaOriginSelf,
	"Target":               SkillEffectAreaOriginTarget,
	"World":                SkillEffectAreaOriginWorld,
	"MyTeamAll":            SkillEffectAreaOriginMyTeamAll,
	"EnemyAll":             SkillEffectAreaOriginEnemyAll,
	"EnemyTargetCount":     SkillEffectAreaOriginEnemyTargetCount,
	"EnemyTargetCountDesc": SkillEffectAreaOriginEnemyTargetCountDesc,
	"EnemyRandom":          SkillEffectAreaOriginEnemyRandom,
}

var gSkillEffectAreaOriginNames = map[ESkillEffectAreaOrigin]string{
	SkillEffectAreaOriginNone:                 "None",
	SkillEffectAreaOriginSelf:                 "Self",
	SkillEffectAreaOriginTarget:               "Target",
	SkillEffectAreaOriginWorld:                "World",
	SkillEffectAreaOriginMyTeamAll:            "MyTeamAll",
	SkillEffectAreaOriginEnemyAll:             "EnemyAll",
	SkillEffectAreaOriginEnemyTargetCount:     "EnemyTargetCount",
	SkillEffectAreaOriginEnemyTargetCountDesc: "EnemyTargetCountDesc",
	SkillEffectAreaOriginEnemyRandom:          "EnemyRandom",
}

func (this ESkillEffectAreaOrigin) String() string {
	if s, ok := gSkillEffectAreaOriginNames[this]; ok {
		return s
	}
	return "ESkillEffectAreaOrigin(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillEffectAreaOrigin) Set(name string) error {
	if e, ok := gSkillEffectAreaOriginValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillEffectAreaOrigin: undefined enum name")
}

func (this ESkillEffectAreaOrigin) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillEffectAreaOrigin) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillEffectAreaOrigin(val int32) bool {
	return val >= int32(SkillEffectAreaOriginNone) && val < int32(SkillEffectAreaOriginMax)
}

// ESkillEffectAreaShape is enumeration
type ESkillEffectAreaShape uint8

const (
	SkillEffectAreaShapeCircle    ESkillEffectAreaShape = 0
	SkillEffectAreaShapeRectangle ESkillEffectAreaShape = 1
	SkillEffectAreaShapeForecourt ESkillEffectAreaShape = 2
)
const SkillEffectAreaShapeMax ESkillEffectAreaShape = 3

var gSkillEffectAreaShapeValues = map[string]ESkillEffectAreaShape{
	"Circle":    SkillEffectAreaShapeCircle,
	"Rectangle": SkillEffectAreaShapeRectangle,
	"Forecourt": SkillEffectAreaShapeForecourt,
}

var gSkillEffectAreaShapeNames = map[ESkillEffectAreaShape]string{
	SkillEffectAreaShapeCircle:    "Circle",
	SkillEffectAreaShapeRectangle: "Rectangle",
	SkillEffectAreaShapeForecourt: "Forecourt",
}

func (this ESkillEffectAreaShape) String() string {
	if s, ok := gSkillEffectAreaShapeNames[this]; ok {
		return s
	}
	return "ESkillEffectAreaShape(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillEffectAreaShape) Set(name string) error {
	if e, ok := gSkillEffectAreaShapeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillEffectAreaShape: undefined enum name")
}

func (this ESkillEffectAreaShape) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillEffectAreaShape) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillEffectAreaShape(val int32) bool {
	return val >= int32(SkillEffectAreaShapeCircle) && val < int32(SkillEffectAreaShapeMax)
}

// ESkillCategoryType is enumeration
type ESkillCategoryType uint8

const (
	SkillCategoryTypePublic   ESkillCategoryType = 0
	SkillCategoryTypeMagic    ESkillCategoryType = 1
	SkillCategoryTypePhysical ESkillCategoryType = 2
)
const SkillCategoryTypeMax ESkillCategoryType = 3

var gSkillCategoryTypeValues = map[string]ESkillCategoryType{
	"Public":   SkillCategoryTypePublic,
	"Magic":    SkillCategoryTypeMagic,
	"Physical": SkillCategoryTypePhysical,
}

var gSkillCategoryTypeNames = map[ESkillCategoryType]string{
	SkillCategoryTypePublic:   "Public",
	SkillCategoryTypeMagic:    "Magic",
	SkillCategoryTypePhysical: "Physical",
}

func (this ESkillCategoryType) String() string {
	if s, ok := gSkillCategoryTypeNames[this]; ok {
		return s
	}
	return "ESkillCategoryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillCategoryType) Set(name string) error {
	if e, ok := gSkillCategoryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillCategoryType: undefined enum name")
}

func (this ESkillCategoryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillCategoryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillCategoryType(val int32) bool {
	return val >= int32(SkillCategoryTypePublic) && val < int32(SkillCategoryTypeMax)
}

// ESkillOwner is enumeration
type ESkillOwner uint8

const (
	SkillOwnerHero ESkillOwner = 0
	SkillOwnerMate ESkillOwner = 1
)
const SkillOwnerMax ESkillOwner = 2

var gSkillOwnerValues = map[string]ESkillOwner{
	"Hero": SkillOwnerHero,
	"Mate": SkillOwnerMate,
}

var gSkillOwnerNames = map[ESkillOwner]string{
	SkillOwnerHero: "Hero",
	SkillOwnerMate: "Mate",
}

func (this ESkillOwner) String() string {
	if s, ok := gSkillOwnerNames[this]; ok {
		return s
	}
	return "ESkillOwner(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillOwner) Set(name string) error {
	if e, ok := gSkillOwnerValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillOwner: undefined enum name")
}

func (this ESkillOwner) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillOwner) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillOwner(val int32) bool {
	return val >= int32(SkillOwnerHero) && val < int32(SkillOwnerMax)
}

// ESkillType is enumeration
type ESkillType uint8

const (
	SkillTypeNormal  ESkillType = 0
	SkillTypeActive  ESkillType = 1
	SkillTypePassive ESkillType = 2
)
const SkillTypeMax ESkillType = 3

var gSkillTypeValues = map[string]ESkillType{
	"Normal":  SkillTypeNormal,
	"Active":  SkillTypeActive,
	"Passive": SkillTypePassive,
}

var gSkillTypeNames = map[ESkillType]string{
	SkillTypeNormal:  "Normal",
	SkillTypeActive:  "Active",
	SkillTypePassive: "Passive",
}

func (this ESkillType) String() string {
	if s, ok := gSkillTypeNames[this]; ok {
		return s
	}
	return "ESkillType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillType) Set(name string) error {
	if e, ok := gSkillTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillType: undefined enum name")
}

func (this ESkillType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillType(val int32) bool {
	return val >= int32(SkillTypeNormal) && val < int32(SkillTypeMax)
}

// EStageStateType is enumeration
type EStageStateType uint8

const (
	StageStateTypeAdvExplored      EStageStateType = 0
	StageStateTypeAdvUncharted     EStageStateType = 1
	StageStateTypeBoss             EStageStateType = 2
	StageStateTypeHuntNovice       EStageStateType = 3
	StageStateTypeHuntIntermediate EStageStateType = 4
	StageStateTypeHuntAdvanced     EStageStateType = 5
	StageStateTypeDungeon          EStageStateType = 6
)
const StageStateTypeMax EStageStateType = 7

var gStageStateTypeValues = map[string]EStageStateType{
	"AdvExplored":      StageStateTypeAdvExplored,
	"AdvUncharted":     StageStateTypeAdvUncharted,
	"Boss":             StageStateTypeBoss,
	"HuntNovice":       StageStateTypeHuntNovice,
	"HuntIntermediate": StageStateTypeHuntIntermediate,
	"HuntAdvanced":     StageStateTypeHuntAdvanced,
	"Dungeon":          StageStateTypeDungeon,
}

var gStageStateTypeNames = map[EStageStateType]string{
	StageStateTypeAdvExplored:      "AdvExplored",
	StageStateTypeAdvUncharted:     "AdvUncharted",
	StageStateTypeBoss:             "Boss",
	StageStateTypeHuntNovice:       "HuntNovice",
	StageStateTypeHuntIntermediate: "HuntIntermediate",
	StageStateTypeHuntAdvanced:     "HuntAdvanced",
	StageStateTypeDungeon:          "Dungeon",
}

func (this EStageStateType) String() string {
	if s, ok := gStageStateTypeNames[this]; ok {
		return s
	}
	return "EStageStateType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EStageStateType) Set(name string) error {
	if e, ok := gStageStateTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EStageStateType: undefined enum name")
}

func (this EStageStateType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EStageStateType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidStageStateType(val int32) bool {
	return val >= int32(StageStateTypeAdvExplored) && val < int32(StageStateTypeMax)
}

// ESkillTarget is enumeration
type ESkillTarget uint8

const (
	SkillTargetSelf                 ESkillTarget = 0
	SkillTargetMyTeamAll            ESkillTarget = 1
	SkillTargetEnemyAll             ESkillTarget = 2
	SkillTargetEnemyTargetCount     ESkillTarget = 3
	SkillTargetEnemyTargetCountDesc ESkillTarget = 4
	SkillTargetEnemyRandom          ESkillTarget = 5
)
const SkillTargetMax ESkillTarget = 6

var gSkillTargetValues = map[string]ESkillTarget{
	"Self":                 SkillTargetSelf,
	"MyTeamAll":            SkillTargetMyTeamAll,
	"EnemyAll":             SkillTargetEnemyAll,
	"EnemyTargetCount":     SkillTargetEnemyTargetCount,
	"EnemyTargetCountDesc": SkillTargetEnemyTargetCountDesc,
	"EnemyRandom":          SkillTargetEnemyRandom,
}

var gSkillTargetNames = map[ESkillTarget]string{
	SkillTargetSelf:                 "Self",
	SkillTargetMyTeamAll:            "MyTeamAll",
	SkillTargetEnemyAll:             "EnemyAll",
	SkillTargetEnemyTargetCount:     "EnemyTargetCount",
	SkillTargetEnemyTargetCountDesc: "EnemyTargetCountDesc",
	SkillTargetEnemyRandom:          "EnemyRandom",
}

func (this ESkillTarget) String() string {
	if s, ok := gSkillTargetNames[this]; ok {
		return s
	}
	return "ESkillTarget(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillTarget) Set(name string) error {
	if e, ok := gSkillTargetValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillTarget: undefined enum name")
}

func (this ESkillTarget) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillTarget) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillTarget(val int32) bool {
	return val >= int32(SkillTargetSelf) && val < int32(SkillTargetMax)
}

// ESkillTargetTeam is enumeration
type ESkillTargetTeam uint8

const (
	SkillTargetTeamFriendly ESkillTargetTeam = 0
	SkillTargetTeamEnemy    ESkillTargetTeam = 1
)
const SkillTargetTeamMax ESkillTargetTeam = 2

var gSkillTargetTeamValues = map[string]ESkillTargetTeam{
	"Friendly": SkillTargetTeamFriendly,
	"Enemy":    SkillTargetTeamEnemy,
}

var gSkillTargetTeamNames = map[ESkillTargetTeam]string{
	SkillTargetTeamFriendly: "Friendly",
	SkillTargetTeamEnemy:    "Enemy",
}

func (this ESkillTargetTeam) String() string {
	if s, ok := gSkillTargetTeamNames[this]; ok {
		return s
	}
	return "ESkillTargetTeam(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESkillTargetTeam) Set(name string) error {
	if e, ok := gSkillTargetTeamValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESkillTargetTeam: undefined enum name")
}

func (this ESkillTargetTeam) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESkillTargetTeam) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSkillTargetTeam(val int32) bool {
	return val >= int32(SkillTargetTeamFriendly) && val < int32(SkillTargetTeamMax)
}

// EStageCombatType is enumeration
type EStageCombatType uint8

const (
	StageCombatTypeNormal    EStageCombatType = 0
	StageCombatTypeStep      EStageCombatType = 1
	StageCombatTypeStepMate  EStageCombatType = 2
	StageCombatTypeRaid      EStageCombatType = 3
	StageCombatTypeRaidMate  EStageCombatType = 4
	StageCombatTypeGuildRaid EStageCombatType = 5
)
const StageCombatTypeMax EStageCombatType = 6

var gStageCombatTypeValues = map[string]EStageCombatType{
	"Normal":    StageCombatTypeNormal,
	"Step":      StageCombatTypeStep,
	"StepMate":  StageCombatTypeStepMate,
	"Raid":      StageCombatTypeRaid,
	"RaidMate":  StageCombatTypeRaidMate,
	"GuildRaid": StageCombatTypeGuildRaid,
}

var gStageCombatTypeNames = map[EStageCombatType]string{
	StageCombatTypeNormal:    "Normal",
	StageCombatTypeStep:      "Step",
	StageCombatTypeStepMate:  "StepMate",
	StageCombatTypeRaid:      "Raid",
	StageCombatTypeRaidMate:  "RaidMate",
	StageCombatTypeGuildRaid: "GuildRaid",
}

func (this EStageCombatType) String() string {
	if s, ok := gStageCombatTypeNames[this]; ok {
		return s
	}
	return "EStageCombatType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EStageCombatType) Set(name string) error {
	if e, ok := gStageCombatTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EStageCombatType: undefined enum name")
}

func (this EStageCombatType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EStageCombatType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidStageCombatType(val int32) bool {
	return val >= int32(StageCombatTypeNormal) && val < int32(StageCombatTypeMax)
}

// EStatGachaAttrGrade is enumeration
type EStatGachaAttrGrade uint8

const (
	StatGachaAttrGradeCommon    EStatGachaAttrGrade = 0
	StatGachaAttrGradeUncommon  EStatGachaAttrGrade = 1
	StatGachaAttrGradeRare      EStatGachaAttrGrade = 2
	StatGachaAttrGradeEpic      EStatGachaAttrGrade = 3
	StatGachaAttrGradeLegendary EStatGachaAttrGrade = 4
	StatGachaAttrGradeMythic    EStatGachaAttrGrade = 5
	StatGachaAttrGradeRelic     EStatGachaAttrGrade = 6
	StatGachaAttrGradeAncient   EStatGachaAttrGrade = 7
	StatGachaAttrGradeUltimate  EStatGachaAttrGrade = 8
)
const StatGachaAttrGradeMax EStatGachaAttrGrade = 9

var gStatGachaAttrGradeValues = map[string]EStatGachaAttrGrade{
	"Common":    StatGachaAttrGradeCommon,
	"Uncommon":  StatGachaAttrGradeUncommon,
	"Rare":      StatGachaAttrGradeRare,
	"Epic":      StatGachaAttrGradeEpic,
	"Legendary": StatGachaAttrGradeLegendary,
	"Mythic":    StatGachaAttrGradeMythic,
	"Relic":     StatGachaAttrGradeRelic,
	"Ancient":   StatGachaAttrGradeAncient,
	"Ultimate":  StatGachaAttrGradeUltimate,
}

var gStatGachaAttrGradeNames = map[EStatGachaAttrGrade]string{
	StatGachaAttrGradeCommon:    "Common",
	StatGachaAttrGradeUncommon:  "Uncommon",
	StatGachaAttrGradeRare:      "Rare",
	StatGachaAttrGradeEpic:      "Epic",
	StatGachaAttrGradeLegendary: "Legendary",
	StatGachaAttrGradeMythic:    "Mythic",
	StatGachaAttrGradeRelic:     "Relic",
	StatGachaAttrGradeAncient:   "Ancient",
	StatGachaAttrGradeUltimate:  "Ultimate",
}

func (this EStatGachaAttrGrade) String() string {
	if s, ok := gStatGachaAttrGradeNames[this]; ok {
		return s
	}
	return "EStatGachaAttrGrade(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EStatGachaAttrGrade) Set(name string) error {
	if e, ok := gStatGachaAttrGradeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EStatGachaAttrGrade: undefined enum name")
}

func (this EStatGachaAttrGrade) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EStatGachaAttrGrade) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidStatGachaAttrGrade(val int32) bool {
	return val >= int32(StatGachaAttrGradeCommon) && val < int32(StatGachaAttrGradeMax)
}

// EMonSpawnType is enumeration
type EMonSpawnType uint8

const (
	MonSpawnTypeBoss   EMonSpawnType = 0
	MonSpawnTypeNormal EMonSpawnType = 1
)
const MonSpawnTypeMax EMonSpawnType = 2

var gMonSpawnTypeValues = map[string]EMonSpawnType{
	"Boss":   MonSpawnTypeBoss,
	"Normal": MonSpawnTypeNormal,
}

var gMonSpawnTypeNames = map[EMonSpawnType]string{
	MonSpawnTypeBoss:   "Boss",
	MonSpawnTypeNormal: "Normal",
}

func (this EMonSpawnType) String() string {
	if s, ok := gMonSpawnTypeNames[this]; ok {
		return s
	}
	return "EMonSpawnType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EMonSpawnType) Set(name string) error {
	if e, ok := gMonSpawnTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EMonSpawnType: undefined enum name")
}

func (this EMonSpawnType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EMonSpawnType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidMonSpawnType(val int32) bool {
	return val >= int32(MonSpawnTypeBoss) && val < int32(MonSpawnTypeMax)
}

// EStatViewType is enumeration
type EStatViewType uint8

const (
	StatViewTypePrimary   EStatViewType = 0
	StatViewTypeSecondary EStatViewType = 1
)
const StatViewTypeMax EStatViewType = 2

var gStatViewTypeValues = map[string]EStatViewType{
	"Primary":   StatViewTypePrimary,
	"Secondary": StatViewTypeSecondary,
}

var gStatViewTypeNames = map[EStatViewType]string{
	StatViewTypePrimary:   "Primary",
	StatViewTypeSecondary: "Secondary",
}

func (this EStatViewType) String() string {
	if s, ok := gStatViewTypeNames[this]; ok {
		return s
	}
	return "EStatViewType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EStatViewType) Set(name string) error {
	if e, ok := gStatViewTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EStatViewType: undefined enum name")
}

func (this EStatViewType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EStatViewType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidStatViewType(val int32) bool {
	return val >= int32(StatViewTypePrimary) && val < int32(StatViewTypeMax)
}

// ESummonCategoryType is enumeration
type ESummonCategoryType uint8

const (
	SummonCategoryTypeSummonWeapon ESummonCategoryType = 0
	SummonCategoryTypeSummonArmor  ESummonCategoryType = 1
	SummonCategoryTypeSummonSkill  ESummonCategoryType = 2
	SummonCategoryTypeSummonMon    ESummonCategoryType = 3
	SummonCategoryTypeSummonRelic  ESummonCategoryType = 4
)
const SummonCategoryTypeMax ESummonCategoryType = 5

var gSummonCategoryTypeValues = map[string]ESummonCategoryType{
	"SummonWeapon": SummonCategoryTypeSummonWeapon,
	"SummonArmor":  SummonCategoryTypeSummonArmor,
	"SummonSkill":  SummonCategoryTypeSummonSkill,
	"SummonMon":    SummonCategoryTypeSummonMon,
	"SummonRelic":  SummonCategoryTypeSummonRelic,
}

var gSummonCategoryTypeNames = map[ESummonCategoryType]string{
	SummonCategoryTypeSummonWeapon: "SummonWeapon",
	SummonCategoryTypeSummonArmor:  "SummonArmor",
	SummonCategoryTypeSummonSkill:  "SummonSkill",
	SummonCategoryTypeSummonMon:    "SummonMon",
	SummonCategoryTypeSummonRelic:  "SummonRelic",
}

func (this ESummonCategoryType) String() string {
	if s, ok := gSummonCategoryTypeNames[this]; ok {
		return s
	}
	return "ESummonCategoryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESummonCategoryType) Set(name string) error {
	if e, ok := gSummonCategoryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESummonCategoryType: undefined enum name")
}

func (this ESummonCategoryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESummonCategoryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSummonCategoryType(val int32) bool {
	return val >= int32(SummonCategoryTypeSummonWeapon) && val < int32(SummonCategoryTypeMax)
}

// ESummonGradeType is enumeration
type ESummonGradeType uint8

const (
	SummonGradeTypeCrude     ESummonGradeType = 0
	SummonGradeTypeCommon    ESummonGradeType = 1
	SummonGradeTypeUncommon  ESummonGradeType = 2
	SummonGradeTypeRare      ESummonGradeType = 3
	SummonGradeTypeEpic      ESummonGradeType = 4
	SummonGradeTypeLegendary ESummonGradeType = 5
	SummonGradeTypeMythic    ESummonGradeType = 6
	SummonGradeTypeRelic     ESummonGradeType = 7
	SummonGradeTypeAncient   ESummonGradeType = 8
	SummonGradeTypeUltimate  ESummonGradeType = 9
	SummonGradeTypeEternal   ESummonGradeType = 10
	SummonGradeTypeDivine    ESummonGradeType = 11
)
const SummonGradeTypeMax ESummonGradeType = 12

var gSummonGradeTypeValues = map[string]ESummonGradeType{
	"Crude":     SummonGradeTypeCrude,
	"Common":    SummonGradeTypeCommon,
	"Uncommon":  SummonGradeTypeUncommon,
	"Rare":      SummonGradeTypeRare,
	"Epic":      SummonGradeTypeEpic,
	"Legendary": SummonGradeTypeLegendary,
	"Mythic":    SummonGradeTypeMythic,
	"Relic":     SummonGradeTypeRelic,
	"Ancient":   SummonGradeTypeAncient,
	"Ultimate":  SummonGradeTypeUltimate,
	"Eternal":   SummonGradeTypeEternal,
	"Divine":    SummonGradeTypeDivine,
}

var gSummonGradeTypeNames = map[ESummonGradeType]string{
	SummonGradeTypeCrude:     "Crude",
	SummonGradeTypeCommon:    "Common",
	SummonGradeTypeUncommon:  "Uncommon",
	SummonGradeTypeRare:      "Rare",
	SummonGradeTypeEpic:      "Epic",
	SummonGradeTypeLegendary: "Legendary",
	SummonGradeTypeMythic:    "Mythic",
	SummonGradeTypeRelic:     "Relic",
	SummonGradeTypeAncient:   "Ancient",
	SummonGradeTypeUltimate:  "Ultimate",
	SummonGradeTypeEternal:   "Eternal",
	SummonGradeTypeDivine:    "Divine",
}

func (this ESummonGradeType) String() string {
	if s, ok := gSummonGradeTypeNames[this]; ok {
		return s
	}
	return "ESummonGradeType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESummonGradeType) Set(name string) error {
	if e, ok := gSummonGradeTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESummonGradeType: undefined enum name")
}

func (this ESummonGradeType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESummonGradeType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSummonGradeType(val int32) bool {
	return val >= int32(SummonGradeTypeCrude) && val < int32(SummonGradeTypeMax)
}

// ESummonEventItemPackType is enumeration
type ESummonEventItemPackType uint8

const (
	SummonEventItemPackTypeReplace ESummonEventItemPackType = 0
	SummonEventItemPackTypeSelect  ESummonEventItemPackType = 1
)
const SummonEventItemPackTypeMax ESummonEventItemPackType = 2

var gSummonEventItemPackTypeValues = map[string]ESummonEventItemPackType{
	"Replace": SummonEventItemPackTypeReplace,
	"Select":  SummonEventItemPackTypeSelect,
}

var gSummonEventItemPackTypeNames = map[ESummonEventItemPackType]string{
	SummonEventItemPackTypeReplace: "Replace",
	SummonEventItemPackTypeSelect:  "Select",
}

func (this ESummonEventItemPackType) String() string {
	if s, ok := gSummonEventItemPackTypeNames[this]; ok {
		return s
	}
	return "ESummonEventItemPackType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESummonEventItemPackType) Set(name string) error {
	if e, ok := gSummonEventItemPackTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESummonEventItemPackType: undefined enum name")
}

func (this ESummonEventItemPackType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESummonEventItemPackType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSummonEventItemPackType(val int32) bool {
	return val >= int32(SummonEventItemPackTypeReplace) && val < int32(SummonEventItemPackTypeMax)
}

// ETalentConfirmType is enumeration
type ETalentConfirmType uint8

const (
	TalentConfirmTypeCancel ETalentConfirmType = 0
	TalentConfirmTypeReject ETalentConfirmType = 1
	TalentConfirmTypeAccept ETalentConfirmType = 2
)
const TalentConfirmTypeMax ETalentConfirmType = 3

var gTalentConfirmTypeValues = map[string]ETalentConfirmType{
	"Cancel": TalentConfirmTypeCancel,
	"Reject": TalentConfirmTypeReject,
	"Accept": TalentConfirmTypeAccept,
}

var gTalentConfirmTypeNames = map[ETalentConfirmType]string{
	TalentConfirmTypeCancel: "Cancel",
	TalentConfirmTypeReject: "Reject",
	TalentConfirmTypeAccept: "Accept",
}

func (this ETalentConfirmType) String() string {
	if s, ok := gTalentConfirmTypeNames[this]; ok {
		return s
	}
	return "ETalentConfirmType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ETalentConfirmType) Set(name string) error {
	if e, ok := gTalentConfirmTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ETalentConfirmType: undefined enum name")
}

func (this ETalentConfirmType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ETalentConfirmType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidTalentConfirmType(val int32) bool {
	return val >= int32(TalentConfirmTypeCancel) && val < int32(TalentConfirmTypeMax)
}

// ETalentGradeType is enumeration
type ETalentGradeType uint8

const (
	TalentGradeTypeCrude     ETalentGradeType = 0
	TalentGradeTypeCommon    ETalentGradeType = 1
	TalentGradeTypeUncommon  ETalentGradeType = 2
	TalentGradeTypeRare      ETalentGradeType = 3
	TalentGradeTypeEpic      ETalentGradeType = 4
	TalentGradeTypeLegendary ETalentGradeType = 5
	TalentGradeTypeMythic    ETalentGradeType = 6
	TalentGradeTypeRelic     ETalentGradeType = 7
	TalentGradeTypeAncient   ETalentGradeType = 8
	TalentGradeTypeUltimate  ETalentGradeType = 9
	TalentGradeTypeEternal   ETalentGradeType = 10
	TalentGradeTypeDivine    ETalentGradeType = 11
)
const TalentGradeTypeMax ETalentGradeType = 12

var gTalentGradeTypeValues = map[string]ETalentGradeType{
	"Crude":     TalentGradeTypeCrude,
	"Common":    TalentGradeTypeCommon,
	"Uncommon":  TalentGradeTypeUncommon,
	"Rare":      TalentGradeTypeRare,
	"Epic":      TalentGradeTypeEpic,
	"Legendary": TalentGradeTypeLegendary,
	"Mythic":    TalentGradeTypeMythic,
	"Relic":     TalentGradeTypeRelic,
	"Ancient":   TalentGradeTypeAncient,
	"Ultimate":  TalentGradeTypeUltimate,
	"Eternal":   TalentGradeTypeEternal,
	"Divine":    TalentGradeTypeDivine,
}

var gTalentGradeTypeNames = map[ETalentGradeType]string{
	TalentGradeTypeCrude:     "Crude",
	TalentGradeTypeCommon:    "Common",
	TalentGradeTypeUncommon:  "Uncommon",
	TalentGradeTypeRare:      "Rare",
	TalentGradeTypeEpic:      "Epic",
	TalentGradeTypeLegendary: "Legendary",
	TalentGradeTypeMythic:    "Mythic",
	TalentGradeTypeRelic:     "Relic",
	TalentGradeTypeAncient:   "Ancient",
	TalentGradeTypeUltimate:  "Ultimate",
	TalentGradeTypeEternal:   "Eternal",
	TalentGradeTypeDivine:    "Divine",
}

func (this ETalentGradeType) String() string {
	if s, ok := gTalentGradeTypeNames[this]; ok {
		return s
	}
	return "ETalentGradeType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ETalentGradeType) Set(name string) error {
	if e, ok := gTalentGradeTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ETalentGradeType: undefined enum name")
}

func (this ETalentGradeType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ETalentGradeType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidTalentGradeType(val int32) bool {
	return val >= int32(TalentGradeTypeCrude) && val < int32(TalentGradeTypeMax)
}

// ETimeRewardType is enumeration
type ETimeRewardType uint8

const (
	TimeRewardTypeOnline  ETimeRewardType = 0
	TimeRewardTypeOffline ETimeRewardType = 1
)
const TimeRewardTypeMax ETimeRewardType = 2

var gTimeRewardTypeValues = map[string]ETimeRewardType{
	"Online":  TimeRewardTypeOnline,
	"Offline": TimeRewardTypeOffline,
}

var gTimeRewardTypeNames = map[ETimeRewardType]string{
	TimeRewardTypeOnline:  "Online",
	TimeRewardTypeOffline: "Offline",
}

func (this ETimeRewardType) String() string {
	if s, ok := gTimeRewardTypeNames[this]; ok {
		return s
	}
	return "ETimeRewardType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ETimeRewardType) Set(name string) error {
	if e, ok := gTimeRewardTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ETimeRewardType: undefined enum name")
}

func (this ETimeRewardType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ETimeRewardType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidTimeRewardType(val int32) bool {
	return val >= int32(TimeRewardTypeOnline) && val < int32(TimeRewardTypeMax)
}

// EToggleContent is enumeration
type EToggleContent uint8

const (
	ToggleContentGuildReyja  EToggleContent = 0
	ToggleContentGuildBulk   EToggleContent = 1
	ToggleContentArena       EToggleContent = 2
	ToggleContentBattlefield EToggleContent = 3
	ToggleContentGuildRaid   EToggleContent = 4
	ToggleContentGameSpeed   EToggleContent = 5
	ToggleContentSkillOrder  EToggleContent = 6
	ToggleContentMateAdv     EToggleContent = 7
	ToggleContentAcademy     EToggleContent = 8
	ToggleContentMateGear    EToggleContent = 9
)
const ToggleContentMax EToggleContent = 10

var gToggleContentValues = map[string]EToggleContent{
	"GuildReyja":  ToggleContentGuildReyja,
	"GuildBulk":   ToggleContentGuildBulk,
	"Arena":       ToggleContentArena,
	"Battlefield": ToggleContentBattlefield,
	"GuildRaid":   ToggleContentGuildRaid,
	"GameSpeed":   ToggleContentGameSpeed,
	"SkillOrder":  ToggleContentSkillOrder,
	"MateAdv":     ToggleContentMateAdv,
	"Academy":     ToggleContentAcademy,
	"MateGear":    ToggleContentMateGear,
}

var gToggleContentNames = map[EToggleContent]string{
	ToggleContentGuildReyja:  "GuildReyja",
	ToggleContentGuildBulk:   "GuildBulk",
	ToggleContentArena:       "Arena",
	ToggleContentBattlefield: "Battlefield",
	ToggleContentGuildRaid:   "GuildRaid",
	ToggleContentGameSpeed:   "GameSpeed",
	ToggleContentSkillOrder:  "SkillOrder",
	ToggleContentMateAdv:     "MateAdv",
	ToggleContentAcademy:     "Academy",
	ToggleContentMateGear:    "MateGear",
}

func (this EToggleContent) String() string {
	if s, ok := gToggleContentNames[this]; ok {
		return s
	}
	return "EToggleContent(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EToggleContent) Set(name string) error {
	if e, ok := gToggleContentValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EToggleContent: undefined enum name")
}

func (this EToggleContent) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EToggleContent) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidToggleContent(val int32) bool {
	return val >= int32(ToggleContentGuildReyja) && val < int32(ToggleContentMax)
}

// ETopLevelWidgetKind is enumeration
type ETopLevelWidgetKind uint8

const (
	TopLevelWidgetKindNone               ETopLevelWidgetKind = 0
	TopLevelWidgetKindFindBossPopup      ETopLevelWidgetKind = 1
	TopLevelWidgetKindFindBoss           ETopLevelWidgetKind = 2
	TopLevelWidgetKindHunt               ETopLevelWidgetKind = 3
	TopLevelWidgetKindHuntMain           ETopLevelWidgetKind = 4
	TopLevelWidgetKindHuntSelect         ETopLevelWidgetKind = 5
	TopLevelWidgetKindGrowth             ETopLevelWidgetKind = 6
	TopLevelWidgetKindEquip              ETopLevelWidgetKind = 7
	TopLevelWidgetKindSummon             ETopLevelWidgetKind = 8
	TopLevelWidgetKindSummonResultWeapon ETopLevelWidgetKind = 9
	TopLevelWidgetKindSummonResultArmor  ETopLevelWidgetKind = 10
	TopLevelWidgetKindSummonResultSkill  ETopLevelWidgetKind = 11
	TopLevelWidgetKindSummonResultMon    ETopLevelWidgetKind = 12
	TopLevelWidgetKindWeaponMastery      ETopLevelWidgetKind = 13
	TopLevelWidgetKindSkill              ETopLevelWidgetKind = 14
	TopLevelWidgetKindMail               ETopLevelWidgetKind = 15
	TopLevelWidgetKindMate               ETopLevelWidgetKind = 16
	TopLevelWidgetKindDungeonAnt         ETopLevelWidgetKind = 17
	TopLevelWidgetKindDungeonAntEntrance ETopLevelWidgetKind = 18
	TopLevelWidgetKindDungeonAntEgg      ETopLevelWidgetKind = 19
	TopLevelWidgetKindShop               ETopLevelWidgetKind = 20
	TopLevelWidgetKindDailyReward        ETopLevelWidgetKind = 21
	TopLevelWidgetKindRoulette           ETopLevelWidgetKind = 22
	TopLevelWidgetKindFestival           ETopLevelWidgetKind = 23
	TopLevelWidgetKindEvent              ETopLevelWidgetKind = 24
	TopLevelWidgetKindEventSummon        ETopLevelWidgetKind = 25
	TopLevelWidgetKindTalia              ETopLevelWidgetKind = 26
	TopLevelWidgetKindPass               ETopLevelWidgetKind = 27
	TopLevelWidgetKindTaliaEntrance      ETopLevelWidgetKind = 28
	TopLevelWidgetKindLumi               ETopLevelWidgetKind = 29
	TopLevelWidgetKindQuest              ETopLevelWidgetKind = 30
	TopLevelWidgetKindGuild              ETopLevelWidgetKind = 31
	TopLevelWidgetKindGuildJoin          ETopLevelWidgetKind = 32
	TopLevelWidgetKindArena              ETopLevelWidgetKind = 33
	TopLevelWidgetKindBattlefield        ETopLevelWidgetKind = 34
	TopLevelWidgetKindRouletteDiamond    ETopLevelWidgetKind = 35
	TopLevelWidgetKindInventory          ETopLevelWidgetKind = 36
	TopLevelWidgetKindRouletteManeki     ETopLevelWidgetKind = 37
	TopLevelWidgetKindCollection         ETopLevelWidgetKind = 38
	TopLevelWidgetKindSummonGlobal       ETopLevelWidgetKind = 39
	TopLevelWidgetKindSummonResultRelic  ETopLevelWidgetKind = 40
	TopLevelWidgetKindMembership         ETopLevelWidgetKind = 41
	TopLevelWidgetKindInviteFriend       ETopLevelWidgetKind = 42
)
const TopLevelWidgetKindMax ETopLevelWidgetKind = 43

var gTopLevelWidgetKindValues = map[string]ETopLevelWidgetKind{
	"None":               TopLevelWidgetKindNone,
	"FindBossPopup":      TopLevelWidgetKindFindBossPopup,
	"FindBoss":           TopLevelWidgetKindFindBoss,
	"Hunt":               TopLevelWidgetKindHunt,
	"HuntMain":           TopLevelWidgetKindHuntMain,
	"HuntSelect":         TopLevelWidgetKindHuntSelect,
	"Growth":             TopLevelWidgetKindGrowth,
	"Equip":              TopLevelWidgetKindEquip,
	"Summon":             TopLevelWidgetKindSummon,
	"SummonResultWeapon": TopLevelWidgetKindSummonResultWeapon,
	"SummonResultArmor":  TopLevelWidgetKindSummonResultArmor,
	"SummonResultSkill":  TopLevelWidgetKindSummonResultSkill,
	"SummonResultMon":    TopLevelWidgetKindSummonResultMon,
	"WeaponMastery":      TopLevelWidgetKindWeaponMastery,
	"Skill":              TopLevelWidgetKindSkill,
	"Mail":               TopLevelWidgetKindMail,
	"Mate":               TopLevelWidgetKindMate,
	"DungeonAnt":         TopLevelWidgetKindDungeonAnt,
	"DungeonAntEntrance": TopLevelWidgetKindDungeonAntEntrance,
	"DungeonAntEgg":      TopLevelWidgetKindDungeonAntEgg,
	"Shop":               TopLevelWidgetKindShop,
	"DailyReward":        TopLevelWidgetKindDailyReward,
	"Roulette":           TopLevelWidgetKindRoulette,
	"Festival":           TopLevelWidgetKindFestival,
	"Event":              TopLevelWidgetKindEvent,
	"EventSummon":        TopLevelWidgetKindEventSummon,
	"Talia":              TopLevelWidgetKindTalia,
	"Pass":               TopLevelWidgetKindPass,
	"TaliaEntrance":      TopLevelWidgetKindTaliaEntrance,
	"Lumi":               TopLevelWidgetKindLumi,
	"Quest":              TopLevelWidgetKindQuest,
	"Guild":              TopLevelWidgetKindGuild,
	"GuildJoin":          TopLevelWidgetKindGuildJoin,
	"Arena":              TopLevelWidgetKindArena,
	"Battlefield":        TopLevelWidgetKindBattlefield,
	"RouletteDiamond":    TopLevelWidgetKindRouletteDiamond,
	"Inventory":          TopLevelWidgetKindInventory,
	"RouletteManeki":     TopLevelWidgetKindRouletteManeki,
	"Collection":         TopLevelWidgetKindCollection,
	"SummonGlobal":       TopLevelWidgetKindSummonGlobal,
	"SummonResultRelic":  TopLevelWidgetKindSummonResultRelic,
	"Membership":         TopLevelWidgetKindMembership,
	"InviteFriend":       TopLevelWidgetKindInviteFriend,
}

var gTopLevelWidgetKindNames = map[ETopLevelWidgetKind]string{
	TopLevelWidgetKindNone:               "None",
	TopLevelWidgetKindFindBossPopup:      "FindBossPopup",
	TopLevelWidgetKindFindBoss:           "FindBoss",
	TopLevelWidgetKindHunt:               "Hunt",
	TopLevelWidgetKindHuntMain:           "HuntMain",
	TopLevelWidgetKindHuntSelect:         "HuntSelect",
	TopLevelWidgetKindGrowth:             "Growth",
	TopLevelWidgetKindEquip:              "Equip",
	TopLevelWidgetKindSummon:             "Summon",
	TopLevelWidgetKindSummonResultWeapon: "SummonResultWeapon",
	TopLevelWidgetKindSummonResultArmor:  "SummonResultArmor",
	TopLevelWidgetKindSummonResultSkill:  "SummonResultSkill",
	TopLevelWidgetKindSummonResultMon:    "SummonResultMon",
	TopLevelWidgetKindWeaponMastery:      "WeaponMastery",
	TopLevelWidgetKindSkill:              "Skill",
	TopLevelWidgetKindMail:               "Mail",
	TopLevelWidgetKindMate:               "Mate",
	TopLevelWidgetKindDungeonAnt:         "DungeonAnt",
	TopLevelWidgetKindDungeonAntEntrance: "DungeonAntEntrance",
	TopLevelWidgetKindDungeonAntEgg:      "DungeonAntEgg",
	TopLevelWidgetKindShop:               "Shop",
	TopLevelWidgetKindDailyReward:        "DailyReward",
	TopLevelWidgetKindRoulette:           "Roulette",
	TopLevelWidgetKindFestival:           "Festival",
	TopLevelWidgetKindEvent:              "Event",
	TopLevelWidgetKindEventSummon:        "EventSummon",
	TopLevelWidgetKindTalia:              "Talia",
	TopLevelWidgetKindPass:               "Pass",
	TopLevelWidgetKindTaliaEntrance:      "TaliaEntrance",
	TopLevelWidgetKindLumi:               "Lumi",
	TopLevelWidgetKindQuest:              "Quest",
	TopLevelWidgetKindGuild:              "Guild",
	TopLevelWidgetKindGuildJoin:          "GuildJoin",
	TopLevelWidgetKindArena:              "Arena",
	TopLevelWidgetKindBattlefield:        "Battlefield",
	TopLevelWidgetKindRouletteDiamond:    "RouletteDiamond",
	TopLevelWidgetKindInventory:          "Inventory",
	TopLevelWidgetKindRouletteManeki:     "RouletteManeki",
	TopLevelWidgetKindCollection:         "Collection",
	TopLevelWidgetKindSummonGlobal:       "SummonGlobal",
	TopLevelWidgetKindSummonResultRelic:  "SummonResultRelic",
	TopLevelWidgetKindMembership:         "Membership",
	TopLevelWidgetKindInviteFriend:       "InviteFriend",
}

func (this ETopLevelWidgetKind) String() string {
	if s, ok := gTopLevelWidgetKindNames[this]; ok {
		return s
	}
	return "ETopLevelWidgetKind(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ETopLevelWidgetKind) Set(name string) error {
	if e, ok := gTopLevelWidgetKindValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ETopLevelWidgetKind: undefined enum name")
}

func (this ETopLevelWidgetKind) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ETopLevelWidgetKind) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidTopLevelWidgetKind(val int32) bool {
	return val >= int32(TopLevelWidgetKindNone) && val < int32(TopLevelWidgetKindMax)
}

// ETrackingType is enumeration
type ETrackingType uint8

const (
	TrackingTypeGetItem                        ETrackingType = 0
	TrackingTypeHeroLv                         ETrackingType = 1
	TrackingTypeDarkLv                         ETrackingType = 2
	TrackingTypeCreateTalent                   ETrackingType = 3
	TrackingTypeKillAreaBoss                   ETrackingType = 4
	TrackingTypeCompleteQuestPack              ETrackingType = 5
	TrackingTypeOpenAllJa                      ETrackingType = 6
	TrackingTypeAccEnchantJa                   ETrackingType = 7
	TrackingTypeSummonWeapon                   ETrackingType = 8
	TrackingTypeSummonArmor                    ETrackingType = 9
	TrackingTypeSummonSkill                    ETrackingType = 10
	TrackingTypeSpendItem                      ETrackingType = 11
	TrackingTypeKillMonVariationPackNo         ETrackingType = 12
	TrackingTypeKillMonVariationPackNoAdv      ETrackingType = 13
	TrackingTypeKillMonVariationPackNoHunt     ETrackingType = 14
	TrackingTypeKillMonGrade                   ETrackingType = 15
	TrackingTypeKillMonGradeAdv                ETrackingType = 16
	TrackingTypeKillMonGradeHunt               ETrackingType = 17
	TrackingTypeKillMonType                    ETrackingType = 18
	TrackingTypeKillMonTypeAdv                 ETrackingType = 19
	TrackingTypeKillMonTypeHunt                ETrackingType = 20
	TrackingTypeStageClear                     ETrackingType = 21
	TrackingTypeEnchantEquipWeapon             ETrackingType = 22
	TrackingTypeEnchantEquipArmor              ETrackingType = 23
	TrackingTypeEnchantSkill                   ETrackingType = 24
	TrackingTypeDgMainClear                    ETrackingType = 25
	TrackingTypeSelectJob                      ETrackingType = 26
	TrackingTypeConfirmTalentGrade             ETrackingType = 27
	TrackingTypeDgAntTraining                  ETrackingType = 28
	TrackingTypeDgAntCamping                   ETrackingType = 29
	TrackingTypeDgAntClear                     ETrackingType = 30
	TrackingTypeStatGachaLv                    ETrackingType = 31
	TrackingTypeStatGachaAttrGrade             ETrackingType = 32
	TrackingTypeEquipSkillGrade                ETrackingType = 33
	TrackingTypeGetTimeReward                  ETrackingType = 34
	TrackingTypeCombatPower                    ETrackingType = 35
	TrackingTypeMateLearnSkill                 ETrackingType = 36
	TrackingTypeMateEnchantSkill               ETrackingType = 37
	TrackingTypeMateEquipSkill                 ETrackingType = 38
	TrackingTypeWeaponMasteryStep              ETrackingType = 39
	TrackingTypeSpendItemLumi                  ETrackingType = 40
	TrackingTypeSpendItemDgTraining            ETrackingType = 41
	TrackingTypeSpendItemWeaponMasteryMagic    ETrackingType = 42
	TrackingTypeSpendItemWeaponMasteryPhysical ETrackingType = 43
	TrackingTypeSkillAuto                      ETrackingType = 44
	TrackingTypeStanceChange                   ETrackingType = 45
	TrackingTypeDgEventClear                   ETrackingType = 46
	TrackingTypeTalentAutoGrade                ETrackingType = 47
	TrackingTypeMateSkillAuto                  ETrackingType = 48
	TrackingTypeHeroMove                       ETrackingType = 49
	TrackingTypeHuntEnter                      ETrackingType = 50
	TrackingTypeHuntComplete                   ETrackingType = 51
	TrackingTypeMatePlacement                  ETrackingType = 52
	TrackingTypeSpendCash                      ETrackingType = 53
	TrackingTypeSpendCashLike                  ETrackingType = 54
	TrackingTypeGuildRaidKill                  ETrackingType = 55
	TrackingTypeGuildDonate                    ETrackingType = 56
	TrackingTypeGuildBulkNego                  ETrackingType = 57
	TrackingTypeGuildJoin                      ETrackingType = 58
	TrackingTypeSummonRelic                    ETrackingType = 59
	TrackingTypeMateStageClear                 ETrackingType = 60
	TrackingTypeShopBuy                        ETrackingType = 61
	TrackingTypeInviteFriend                   ETrackingType = 62
	TrackingTypeInvitedFriendLv                ETrackingType = 63
	TrackingTypeSummonWeaponLv                 ETrackingType = 64
	TrackingTypeSummonArmorLv                  ETrackingType = 65
	TrackingTypeSummonSkillLv                  ETrackingType = 66
	TrackingTypeSummonRelicLv                  ETrackingType = 67
	TrackingTypeArenaEnter                     ETrackingType = 68
)
const TrackingTypeMax ETrackingType = 69

var gTrackingTypeValues = map[string]ETrackingType{
	"GetItem":                        TrackingTypeGetItem,
	"HeroLv":                         TrackingTypeHeroLv,
	"DarkLv":                         TrackingTypeDarkLv,
	"CreateTalent":                   TrackingTypeCreateTalent,
	"KillAreaBoss":                   TrackingTypeKillAreaBoss,
	"CompleteQuestPack":              TrackingTypeCompleteQuestPack,
	"OpenAllJa":                      TrackingTypeOpenAllJa,
	"AccEnchantJa":                   TrackingTypeAccEnchantJa,
	"SummonWeapon":                   TrackingTypeSummonWeapon,
	"SummonArmor":                    TrackingTypeSummonArmor,
	"SummonSkill":                    TrackingTypeSummonSkill,
	"SpendItem":                      TrackingTypeSpendItem,
	"KillMonVariationPackNo":         TrackingTypeKillMonVariationPackNo,
	"KillMonVariationPackNoAdv":      TrackingTypeKillMonVariationPackNoAdv,
	"KillMonVariationPackNoHunt":     TrackingTypeKillMonVariationPackNoHunt,
	"KillMonGrade":                   TrackingTypeKillMonGrade,
	"KillMonGradeAdv":                TrackingTypeKillMonGradeAdv,
	"KillMonGradeHunt":               TrackingTypeKillMonGradeHunt,
	"KillMonType":                    TrackingTypeKillMonType,
	"KillMonTypeAdv":                 TrackingTypeKillMonTypeAdv,
	"KillMonTypeHunt":                TrackingTypeKillMonTypeHunt,
	"StageClear":                     TrackingTypeStageClear,
	"EnchantEquipWeapon":             TrackingTypeEnchantEquipWeapon,
	"EnchantEquipArmor":              TrackingTypeEnchantEquipArmor,
	"EnchantSkill":                   TrackingTypeEnchantSkill,
	"DgMainClear":                    TrackingTypeDgMainClear,
	"SelectJob":                      TrackingTypeSelectJob,
	"ConfirmTalentGrade":             TrackingTypeConfirmTalentGrade,
	"DgAntTraining":                  TrackingTypeDgAntTraining,
	"DgAntCamping":                   TrackingTypeDgAntCamping,
	"DgAntClear":                     TrackingTypeDgAntClear,
	"StatGachaLv":                    TrackingTypeStatGachaLv,
	"StatGachaAttrGrade":             TrackingTypeStatGachaAttrGrade,
	"EquipSkillGrade":                TrackingTypeEquipSkillGrade,
	"GetTimeReward":                  TrackingTypeGetTimeReward,
	"CombatPower":                    TrackingTypeCombatPower,
	"MateLearnSkill":                 TrackingTypeMateLearnSkill,
	"MateEnchantSkill":               TrackingTypeMateEnchantSkill,
	"MateEquipSkill":                 TrackingTypeMateEquipSkill,
	"WeaponMasteryStep":              TrackingTypeWeaponMasteryStep,
	"SpendItemLumi":                  TrackingTypeSpendItemLumi,
	"SpendItemDgTraining":            TrackingTypeSpendItemDgTraining,
	"SpendItemWeaponMasteryMagic":    TrackingTypeSpendItemWeaponMasteryMagic,
	"SpendItemWeaponMasteryPhysical": TrackingTypeSpendItemWeaponMasteryPhysical,
	"SkillAuto":                      TrackingTypeSkillAuto,
	"StanceChange":                   TrackingTypeStanceChange,
	"DgEventClear":                   TrackingTypeDgEventClear,
	"TalentAutoGrade":                TrackingTypeTalentAutoGrade,
	"MateSkillAuto":                  TrackingTypeMateSkillAuto,
	"HeroMove":                       TrackingTypeHeroMove,
	"HuntEnter":                      TrackingTypeHuntEnter,
	"HuntComplete":                   TrackingTypeHuntComplete,
	"MatePlacement":                  TrackingTypeMatePlacement,
	"SpendCash":                      TrackingTypeSpendCash,
	"SpendCashLike":                  TrackingTypeSpendCashLike,
	"GuildRaidKill":                  TrackingTypeGuildRaidKill,
	"GuildDonate":                    TrackingTypeGuildDonate,
	"GuildBulkNego":                  TrackingTypeGuildBulkNego,
	"GuildJoin":                      TrackingTypeGuildJoin,
	"SummonRelic":                    TrackingTypeSummonRelic,
	"MateStageClear":                 TrackingTypeMateStageClear,
	"ShopBuy":                        TrackingTypeShopBuy,
	"InviteFriend":                   TrackingTypeInviteFriend,
	"InvitedFriendLv":                TrackingTypeInvitedFriendLv,
	"SummonWeaponLv":                 TrackingTypeSummonWeaponLv,
	"SummonArmorLv":                  TrackingTypeSummonArmorLv,
	"SummonSkillLv":                  TrackingTypeSummonSkillLv,
	"SummonRelicLv":                  TrackingTypeSummonRelicLv,
	"ArenaEnter":                     TrackingTypeArenaEnter,
}

var gTrackingTypeNames = map[ETrackingType]string{
	TrackingTypeGetItem:                        "GetItem",
	TrackingTypeHeroLv:                         "HeroLv",
	TrackingTypeDarkLv:                         "DarkLv",
	TrackingTypeCreateTalent:                   "CreateTalent",
	TrackingTypeKillAreaBoss:                   "KillAreaBoss",
	TrackingTypeCompleteQuestPack:              "CompleteQuestPack",
	TrackingTypeOpenAllJa:                      "OpenAllJa",
	TrackingTypeAccEnchantJa:                   "AccEnchantJa",
	TrackingTypeSummonWeapon:                   "SummonWeapon",
	TrackingTypeSummonArmor:                    "SummonArmor",
	TrackingTypeSummonSkill:                    "SummonSkill",
	TrackingTypeSpendItem:                      "SpendItem",
	TrackingTypeKillMonVariationPackNo:         "KillMonVariationPackNo",
	TrackingTypeKillMonVariationPackNoAdv:      "KillMonVariationPackNoAdv",
	TrackingTypeKillMonVariationPackNoHunt:     "KillMonVariationPackNoHunt",
	TrackingTypeKillMonGrade:                   "KillMonGrade",
	TrackingTypeKillMonGradeAdv:                "KillMonGradeAdv",
	TrackingTypeKillMonGradeHunt:               "KillMonGradeHunt",
	TrackingTypeKillMonType:                    "KillMonType",
	TrackingTypeKillMonTypeAdv:                 "KillMonTypeAdv",
	TrackingTypeKillMonTypeHunt:                "KillMonTypeHunt",
	TrackingTypeStageClear:                     "StageClear",
	TrackingTypeEnchantEquipWeapon:             "EnchantEquipWeapon",
	TrackingTypeEnchantEquipArmor:              "EnchantEquipArmor",
	TrackingTypeEnchantSkill:                   "EnchantSkill",
	TrackingTypeDgMainClear:                    "DgMainClear",
	TrackingTypeSelectJob:                      "SelectJob",
	TrackingTypeConfirmTalentGrade:             "ConfirmTalentGrade",
	TrackingTypeDgAntTraining:                  "DgAntTraining",
	TrackingTypeDgAntCamping:                   "DgAntCamping",
	TrackingTypeDgAntClear:                     "DgAntClear",
	TrackingTypeStatGachaLv:                    "StatGachaLv",
	TrackingTypeStatGachaAttrGrade:             "StatGachaAttrGrade",
	TrackingTypeEquipSkillGrade:                "EquipSkillGrade",
	TrackingTypeGetTimeReward:                  "GetTimeReward",
	TrackingTypeCombatPower:                    "CombatPower",
	TrackingTypeMateLearnSkill:                 "MateLearnSkill",
	TrackingTypeMateEnchantSkill:               "MateEnchantSkill",
	TrackingTypeMateEquipSkill:                 "MateEquipSkill",
	TrackingTypeWeaponMasteryStep:              "WeaponMasteryStep",
	TrackingTypeSpendItemLumi:                  "SpendItemLumi",
	TrackingTypeSpendItemDgTraining:            "SpendItemDgTraining",
	TrackingTypeSpendItemWeaponMasteryMagic:    "SpendItemWeaponMasteryMagic",
	TrackingTypeSpendItemWeaponMasteryPhysical: "SpendItemWeaponMasteryPhysical",
	TrackingTypeSkillAuto:                      "SkillAuto",
	TrackingTypeStanceChange:                   "StanceChange",
	TrackingTypeDgEventClear:                   "DgEventClear",
	TrackingTypeTalentAutoGrade:                "TalentAutoGrade",
	TrackingTypeMateSkillAuto:                  "MateSkillAuto",
	TrackingTypeHeroMove:                       "HeroMove",
	TrackingTypeHuntEnter:                      "HuntEnter",
	TrackingTypeHuntComplete:                   "HuntComplete",
	TrackingTypeMatePlacement:                  "MatePlacement",
	TrackingTypeSpendCash:                      "SpendCash",
	TrackingTypeSpendCashLike:                  "SpendCashLike",
	TrackingTypeGuildRaidKill:                  "GuildRaidKill",
	TrackingTypeGuildDonate:                    "GuildDonate",
	TrackingTypeGuildBulkNego:                  "GuildBulkNego",
	TrackingTypeGuildJoin:                      "GuildJoin",
	TrackingTypeSummonRelic:                    "SummonRelic",
	TrackingTypeMateStageClear:                 "MateStageClear",
	TrackingTypeShopBuy:                        "ShopBuy",
	TrackingTypeInviteFriend:                   "InviteFriend",
	TrackingTypeInvitedFriendLv:                "InvitedFriendLv",
	TrackingTypeSummonWeaponLv:                 "SummonWeaponLv",
	TrackingTypeSummonArmorLv:                  "SummonArmorLv",
	TrackingTypeSummonSkillLv:                  "SummonSkillLv",
	TrackingTypeSummonRelicLv:                  "SummonRelicLv",
	TrackingTypeArenaEnter:                     "ArenaEnter",
}

func (this ETrackingType) String() string {
	if s, ok := gTrackingTypeNames[this]; ok {
		return s
	}
	return "ETrackingType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ETrackingType) Set(name string) error {
	if e, ok := gTrackingTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ETrackingType: undefined enum name")
}

func (this ETrackingType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ETrackingType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidTrackingType(val int32) bool {
	return val >= int32(TrackingTypeGetItem) && val < int32(TrackingTypeMax)
}

// EUiInfoType is enumeration
type EUiInfoType uint8

const (
	UiInfoTypeNone    EUiInfoType = 0
	UiInfoTypeWeapon  EUiInfoType = 1
	UiInfoTypeCos     EUiInfoType = 2
	UiInfoTypeMate    EUiInfoType = 3
	UiInfoTypeItemBox EUiInfoType = 4
)
const UiInfoTypeMax EUiInfoType = 5

var gUiInfoTypeValues = map[string]EUiInfoType{
	"None":    UiInfoTypeNone,
	"Weapon":  UiInfoTypeWeapon,
	"Cos":     UiInfoTypeCos,
	"Mate":    UiInfoTypeMate,
	"ItemBox": UiInfoTypeItemBox,
}

var gUiInfoTypeNames = map[EUiInfoType]string{
	UiInfoTypeNone:    "None",
	UiInfoTypeWeapon:  "Weapon",
	UiInfoTypeCos:     "Cos",
	UiInfoTypeMate:    "Mate",
	UiInfoTypeItemBox: "ItemBox",
}

func (this EUiInfoType) String() string {
	if s, ok := gUiInfoTypeNames[this]; ok {
		return s
	}
	return "EUiInfoType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EUiInfoType) Set(name string) error {
	if e, ok := gUiInfoTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EUiInfoType: undefined enum name")
}

func (this EUiInfoType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EUiInfoType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidUiInfoType(val int32) bool {
	return val >= int32(UiInfoTypeNone) && val < int32(UiInfoTypeMax)
}

// EUiTrigger is enumeration
type EUiTrigger uint8

const (
	UiTriggerEquipBtn EUiTrigger = 0
)
const UiTriggerMax EUiTrigger = 1

var gUiTriggerValues = map[string]EUiTrigger{
	"EquipBtn": UiTriggerEquipBtn,
}

var gUiTriggerNames = map[EUiTrigger]string{
	UiTriggerEquipBtn: "EquipBtn",
}

func (this EUiTrigger) String() string {
	if s, ok := gUiTriggerNames[this]; ok {
		return s
	}
	return "EUiTrigger(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EUiTrigger) Set(name string) error {
	if e, ok := gUiTriggerValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EUiTrigger: undefined enum name")
}

func (this EUiTrigger) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EUiTrigger) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidUiTrigger(val int32) bool {
	return val >= int32(UiTriggerEquipBtn) && val < int32(UiTriggerMax)
}

// EUnlockType is enumeration
type EUnlockType uint8

const (
	UnlockTypeHeroLv             EUnlockType = 0
	UnlockTypeDarkLv             EUnlockType = 1
	UnlockTypeStageClear         EUnlockType = 2
	UnlockTypeAnyItem            EUnlockType = 3
	UnlockTypeMasekiAlchemyGrade EUnlockType = 4
	UnlockTypeGuideQuestClear    EUnlockType = 5
	UnlockTypeGuildLv            EUnlockType = 6
)
const UnlockTypeMax EUnlockType = 7

var gUnlockTypeValues = map[string]EUnlockType{
	"HeroLv":             UnlockTypeHeroLv,
	"DarkLv":             UnlockTypeDarkLv,
	"StageClear":         UnlockTypeStageClear,
	"AnyItem":            UnlockTypeAnyItem,
	"MasekiAlchemyGrade": UnlockTypeMasekiAlchemyGrade,
	"GuideQuestClear":    UnlockTypeGuideQuestClear,
	"GuildLv":            UnlockTypeGuildLv,
}

var gUnlockTypeNames = map[EUnlockType]string{
	UnlockTypeHeroLv:             "HeroLv",
	UnlockTypeDarkLv:             "DarkLv",
	UnlockTypeStageClear:         "StageClear",
	UnlockTypeAnyItem:            "AnyItem",
	UnlockTypeMasekiAlchemyGrade: "MasekiAlchemyGrade",
	UnlockTypeGuideQuestClear:    "GuideQuestClear",
	UnlockTypeGuildLv:            "GuildLv",
}

func (this EUnlockType) String() string {
	if s, ok := gUnlockTypeNames[this]; ok {
		return s
	}
	return "EUnlockType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EUnlockType) Set(name string) error {
	if e, ok := gUnlockTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EUnlockType: undefined enum name")
}

func (this EUnlockType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EUnlockType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidUnlockType(val int32) bool {
	return val >= int32(UnlockTypeHeroLv) && val < int32(UnlockTypeMax)
}

// EWaveCombat is enumeration
type EWaveCombat uint8

const (
	WaveCombatNormal           EWaveCombat = 0
	WaveCombatTimeAttackUnique EWaveCombat = 1
	WaveCombatTimeAttackBoss   EWaveCombat = 2
)
const WaveCombatMax EWaveCombat = 3

var gWaveCombatValues = map[string]EWaveCombat{
	"Normal":           WaveCombatNormal,
	"TimeAttackUnique": WaveCombatTimeAttackUnique,
	"TimeAttackBoss":   WaveCombatTimeAttackBoss,
}

var gWaveCombatNames = map[EWaveCombat]string{
	WaveCombatNormal:           "Normal",
	WaveCombatTimeAttackUnique: "TimeAttackUnique",
	WaveCombatTimeAttackBoss:   "TimeAttackBoss",
}

func (this EWaveCombat) String() string {
	if s, ok := gWaveCombatNames[this]; ok {
		return s
	}
	return "EWaveCombat(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EWaveCombat) Set(name string) error {
	if e, ok := gWaveCombatValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EWaveCombat: undefined enum name")
}

func (this EWaveCombat) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EWaveCombat) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidWaveCombat(val int32) bool {
	return val >= int32(WaveCombatNormal) && val < int32(WaveCombatMax)
}

// EWaveType is enumeration
type EWaveType uint8

const (
	WaveTypeNormal    EWaveType = 0
	WaveTypeStageBoss EWaveType = 1
	WaveTypeAreaBoss  EWaveType = 2
)
const WaveTypeMax EWaveType = 3

var gWaveTypeValues = map[string]EWaveType{
	"Normal":    WaveTypeNormal,
	"StageBoss": WaveTypeStageBoss,
	"AreaBoss":  WaveTypeAreaBoss,
}

var gWaveTypeNames = map[EWaveType]string{
	WaveTypeNormal:    "Normal",
	WaveTypeStageBoss: "StageBoss",
	WaveTypeAreaBoss:  "AreaBoss",
}

func (this EWaveType) String() string {
	if s, ok := gWaveTypeNames[this]; ok {
		return s
	}
	return "EWaveType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EWaveType) Set(name string) error {
	if e, ok := gWaveTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EWaveType: undefined enum name")
}

func (this EWaveType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EWaveType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidWaveType(val int32) bool {
	return val >= int32(WaveTypeNormal) && val < int32(WaveTypeMax)
}

// EWayToStage is enumeration
type EWayToStage uint8

const (
	WayToStageAdv  EWayToStage = 0
	WayToStageFind EWayToStage = 1
)
const WayToStageMax EWayToStage = 2

var gWayToStageValues = map[string]EWayToStage{
	"Adv":  WayToStageAdv,
	"Find": WayToStageFind,
}

var gWayToStageNames = map[EWayToStage]string{
	WayToStageAdv:  "Adv",
	WayToStageFind: "Find",
}

func (this EWayToStage) String() string {
	if s, ok := gWayToStageNames[this]; ok {
		return s
	}
	return "EWayToStage(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EWayToStage) Set(name string) error {
	if e, ok := gWayToStageValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EWayToStage: undefined enum name")
}

func (this EWayToStage) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EWayToStage) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidWayToStage(val int32) bool {
	return val >= int32(WayToStageAdv) && val < int32(WayToStageMax)
}

// EWeaponMasteryType is enumeration
type EWeaponMasteryType uint8

const (
	WeaponMasteryTypeMagic    EWeaponMasteryType = 0
	WeaponMasteryTypePhysical EWeaponMasteryType = 1
)
const WeaponMasteryTypeMax EWeaponMasteryType = 2

var gWeaponMasteryTypeValues = map[string]EWeaponMasteryType{
	"Magic":    WeaponMasteryTypeMagic,
	"Physical": WeaponMasteryTypePhysical,
}

var gWeaponMasteryTypeNames = map[EWeaponMasteryType]string{
	WeaponMasteryTypeMagic:    "Magic",
	WeaponMasteryTypePhysical: "Physical",
}

func (this EWeaponMasteryType) String() string {
	if s, ok := gWeaponMasteryTypeNames[this]; ok {
		return s
	}
	return "EWeaponMasteryType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EWeaponMasteryType) Set(name string) error {
	if e, ok := gWeaponMasteryTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EWeaponMasteryType: undefined enum name")
}

func (this EWeaponMasteryType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EWeaponMasteryType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidWeaponMasteryType(val int32) bool {
	return val >= int32(WeaponMasteryTypeMagic) && val < int32(WeaponMasteryTypeMax)
}

// ESystemMsgType is enumeration
type ESystemMsgType uint8

const (
	SystemMsgTypeGm                ESystemMsgType = 0
	SystemMsgTypeItem              ESystemMsgType = 1
	SystemMsgTypeLostBattleField   ESystemMsgType = 2
	SystemMsgTypeAssumeGuildMaster ESystemMsgType = 3
)
const SystemMsgTypeMax ESystemMsgType = 4

var gSystemMsgTypeValues = map[string]ESystemMsgType{
	"Gm":                SystemMsgTypeGm,
	"Item":              SystemMsgTypeItem,
	"LostBattleField":   SystemMsgTypeLostBattleField,
	"AssumeGuildMaster": SystemMsgTypeAssumeGuildMaster,
}

var gSystemMsgTypeNames = map[ESystemMsgType]string{
	SystemMsgTypeGm:                "Gm",
	SystemMsgTypeItem:              "Item",
	SystemMsgTypeLostBattleField:   "LostBattleField",
	SystemMsgTypeAssumeGuildMaster: "AssumeGuildMaster",
}

func (this ESystemMsgType) String() string {
	if s, ok := gSystemMsgTypeNames[this]; ok {
		return s
	}
	return "ESystemMsgType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *ESystemMsgType) Set(name string) error {
	if e, ok := gSystemMsgTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("ESystemMsgType: undefined enum name")
}

func (this ESystemMsgType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *ESystemMsgType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidSystemMsgType(val int32) bool {
	return val >= int32(SystemMsgTypeGm) && val < int32(SystemMsgTypeMax)
}

// EStanceType is enumeration
type EStanceType uint8

const (
	StanceTypeNone EStanceType = 0
	StanceTypeGirl EStanceType = 1
	StanceTypeLord EStanceType = 2
)
const StanceTypeMax EStanceType = 3

var gStanceTypeValues = map[string]EStanceType{
	"None": StanceTypeNone,
	"Girl": StanceTypeGirl,
	"Lord": StanceTypeLord,
}

var gStanceTypeNames = map[EStanceType]string{
	StanceTypeNone: "None",
	StanceTypeGirl: "Girl",
	StanceTypeLord: "Lord",
}

func (this EStanceType) String() string {
	if s, ok := gStanceTypeNames[this]; ok {
		return s
	}
	return "EStanceType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EStanceType) Set(name string) error {
	if e, ok := gStanceTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EStanceType: undefined enum name")
}

func (this EStanceType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EStanceType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidStanceType(val int32) bool {
	return val >= int32(StanceTypeNone) && val < int32(StanceTypeMax)
}

// EScriptCharacterKind is enumeration
type EScriptCharacterKind uint8

const (
	ScriptCharacterKindAny     EScriptCharacterKind = 0
	ScriptCharacterKindGirl    EScriptCharacterKind = 1
	ScriptCharacterKindLord    EScriptCharacterKind = 2
	ScriptCharacterKindMate    EScriptCharacterKind = 3
	ScriptCharacterKindMonster EScriptCharacterKind = 4
)
const ScriptCharacterKindMax EScriptCharacterKind = 5

var gScriptCharacterKindValues = map[string]EScriptCharacterKind{
	"Any":     ScriptCharacterKindAny,
	"Girl":    ScriptCharacterKindGirl,
	"Lord":    ScriptCharacterKindLord,
	"Mate":    ScriptCharacterKindMate,
	"Monster": ScriptCharacterKindMonster,
}

var gScriptCharacterKindNames = map[EScriptCharacterKind]string{
	ScriptCharacterKindAny:     "Any",
	ScriptCharacterKindGirl:    "Girl",
	ScriptCharacterKindLord:    "Lord",
	ScriptCharacterKindMate:    "Mate",
	ScriptCharacterKindMonster: "Monster",
}

func (this EScriptCharacterKind) String() string {
	if s, ok := gScriptCharacterKindNames[this]; ok {
		return s
	}
	return "EScriptCharacterKind(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EScriptCharacterKind) Set(name string) error {
	if e, ok := gScriptCharacterKindValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EScriptCharacterKind: undefined enum name")
}

func (this EScriptCharacterKind) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EScriptCharacterKind) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidScriptCharacterKind(val int32) bool {
	return val >= int32(ScriptCharacterKindAny) && val < int32(ScriptCharacterKindMax)
}

// EScriptStageKind is enumeration
type EScriptStageKind uint8

const (
	ScriptStageKindAny     EScriptStageKind = 0
	ScriptStageKindHeroAdv EScriptStageKind = 1
	ScriptStageKindMateAdv EScriptStageKind = 2
)
const ScriptStageKindMax EScriptStageKind = 3

var gScriptStageKindValues = map[string]EScriptStageKind{
	"Any":     ScriptStageKindAny,
	"HeroAdv": ScriptStageKindHeroAdv,
	"MateAdv": ScriptStageKindMateAdv,
}

var gScriptStageKindNames = map[EScriptStageKind]string{
	ScriptStageKindAny:     "Any",
	ScriptStageKindHeroAdv: "HeroAdv",
	ScriptStageKindMateAdv: "MateAdv",
}

func (this EScriptStageKind) String() string {
	if s, ok := gScriptStageKindNames[this]; ok {
		return s
	}
	return "EScriptStageKind(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EScriptStageKind) Set(name string) error {
	if e, ok := gScriptStageKindValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EScriptStageKind: undefined enum name")
}

func (this EScriptStageKind) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EScriptStageKind) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidScriptStageKind(val int32) bool {
	return val >= int32(ScriptStageKindAny) && val < int32(ScriptStageKindMax)
}
