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

// EFacilityType is enumeration
type EFacilityType uint8

const (
	FacilityTypeFarmland EFacilityType = 0
)
const FacilityTypeMax EFacilityType = 1

var gFacilityTypeValues = map[string]EFacilityType{
	"Farmland": FacilityTypeFarmland,
}

var gFacilityTypeNames = map[EFacilityType]string{
	FacilityTypeFarmland: "Farmland",
}

func (this EFacilityType) String() string {
	if s, ok := gFacilityTypeNames[this]; ok {
		return s
	}
	return "EFacilityType(" + strconv.FormatInt(int64(this), 10) + ")"
}

func (this *EFacilityType) Set(name string) error {
	if e, ok := gFacilityTypeValues[name]; ok {
		*this = e
		return nil
	}
	return fmt.Errorf("EFacilityType: undefined enum name")
}

func (this EFacilityType) MarshalJSON() ([]byte, error) {
	return json.Marshal(this.String())
}

func (this *EFacilityType) UnmarshalJSON(data []byte) error {
	var name string
	if err := json.Unmarshal(data, &name); err != nil {
		return err
	}
	return this.Set(name)
}

func IsValidFacilityType(val int32) bool {
	return val >= int32(FacilityTypeFarmland) && val < int32(FacilityTypeMax)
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

// EItemGrade is enumeration
type EItemGrade uint8

const (
	ItemGradeCommon    EItemGrade = 0
	ItemGradeUncommon  EItemGrade = 1
	ItemGradeRare      EItemGrade = 2
	ItemGradeEpic      EItemGrade = 3
	ItemGradeLegendary EItemGrade = 4
	ItemGradeMythic    EItemGrade = 5
	ItemGradeRelic     EItemGrade = 6
	ItemGradeAncient   EItemGrade = 7
	ItemGradeUltimate  EItemGrade = 8
	ItemGradeEternal   EItemGrade = 9
	ItemGradeDivine    EItemGrade = 10
)
const ItemGradeMax EItemGrade = 11

var gItemGradeValues = map[string]EItemGrade{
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
	return val >= int32(ItemGradeCommon) && val < int32(ItemGradeMax)
}

// EItemType is enumeration
type EItemType uint8

const (
	ItemTypeNone            EItemType = 0
	ItemTypeMoney           EItemType = 1
	ItemTypeFacility        EItemType = 2
	ItemTypeMaterial        EItemType = 3
	ItemTypeTicket          EItemType = 4
	ItemTypeExp             EItemType = 5
	ItemTypeItemBox         EItemType = 6
	ItemTypeMaseki          EItemType = 7
	ItemTypePermContract    EItemType = 8
	ItemTypeDailyContract   EItemType = 9
	ItemTypeWeeklyContract  EItemType = 10
	ItemTypeMonthlyContract EItemType = 11
	ItemTypeSeasonPass      EItemType = 12
)
const ItemTypeMax EItemType = 13

var gItemTypeValues = map[string]EItemType{
	"None":            ItemTypeNone,
	"Money":           ItemTypeMoney,
	"Facility":        ItemTypeFacility,
	"Material":        ItemTypeMaterial,
	"Ticket":          ItemTypeTicket,
	"Exp":             ItemTypeExp,
	"ItemBox":         ItemTypeItemBox,
	"Maseki":          ItemTypeMaseki,
	"PermContract":    ItemTypePermContract,
	"DailyContract":   ItemTypeDailyContract,
	"WeeklyContract":  ItemTypeWeeklyContract,
	"MonthlyContract": ItemTypeMonthlyContract,
	"SeasonPass":      ItemTypeSeasonPass,
}

var gItemTypeNames = map[EItemType]string{
	ItemTypeNone:            "None",
	ItemTypeMoney:           "Money",
	ItemTypeFacility:        "Facility",
	ItemTypeMaterial:        "Material",
	ItemTypeTicket:          "Ticket",
	ItemTypeExp:             "Exp",
	ItemTypeItemBox:         "ItemBox",
	ItemTypeMaseki:          "Maseki",
	ItemTypePermContract:    "PermContract",
	ItemTypeDailyContract:   "DailyContract",
	ItemTypeWeeklyContract:  "WeeklyContract",
	ItemTypeMonthlyContract: "MonthlyContract",
	ItemTypeSeasonPass:      "SeasonPass",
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
	InventoryCategoryFacility   EInventoryCategory = 1
	InventoryCategoryItem       EInventoryCategory = 2
	InventoryCategoryCollection EInventoryCategory = 3
)
const InventoryCategoryMax EInventoryCategory = 4

var gInventoryCategoryValues = map[string]EInventoryCategory{
	"None":       InventoryCategoryNone,
	"Facility":   InventoryCategoryFacility,
	"Item":       InventoryCategoryItem,
	"Collection": InventoryCategoryCollection,
}

var gInventoryCategoryNames = map[EInventoryCategory]string{
	InventoryCategoryNone:       "None",
	InventoryCategoryFacility:   "Facility",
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
	QuestDomainGlobal EQuestDomain = 0
)
const QuestDomainMax EQuestDomain = 1

var gQuestDomainValues = map[string]EQuestDomain{
	"Global": QuestDomainGlobal,
}

var gQuestDomainNames = map[EQuestDomain]string{
	QuestDomainGlobal: "Global",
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
