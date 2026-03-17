package co

import (
	"fs1/cms"
)

type FKvPair struct {
	Key   string
	Value string
}

type FLoginClient struct {
	C2LVersion int32
	L2CVersion int32
	DeviceId   string
	Platform   string
	AppVersion string
	Lang       cms.EClientLanguage
	Region     string
}

type FAccountSummary struct {
	AccountId       cms.FAccountId
	UserId          cms.FUserId
	Nickname        string
	StageDifficulty int32
	HeroLv          int32
}

type FToggleContent struct {
	Content cms.EToggleContent
	Enabled bool
}

type FClientCacheJson struct {
	Name    cms.EClientCacheJson
	JsonStr string
}

type FDgScore struct {
	HighestScore      float64
	HighestLv         int32
	Rank              int32
	ResetCounter      int32
	HasPendingRewards bool
}

type FItem struct {
	Id     cms.FItemId
	No     cms.FItemNo
	Amount cms.FI64Id
	Lv     int32
	Opt    string
}

type FStackDropItem struct {
	No     cms.FItemNo
	Amount cms.FI64Id
}

type FExchangedSummonItem struct {
	Slot int32
}

type FLvItem struct {
	No cms.FItemNo
	Lv int32
}

type FOptItem struct {
	No  cms.FItemNo
	Opt string
}

type FMonDropInfo struct {
	Items []FItem
}

type FHeroStat struct {
	StatType cms.EHeroStatType
	StatVal  float64
}

type FLumiSlot struct {
	Locked     bool
	Stat       FHeroStat
	MaxStatVal float64
	Grade      cms.EStatGachaAttrGrade
}

type FLumiPreset struct {
	Preset int32
	Name   string
	Slots  []FLumiSlot
}

type FLumiLv struct {
	Exp        int32
	RewardedLv int32
}

type FMasekiPos struct {
	Preset    int32
	SlotIndex int32
}

type FIapReceipt struct {
	IapStore      cms.EIapStore
	TransactionId string
	Receipt       FIapReceipt
}

type FReward struct {
	OkItems []FItem
	NgItems []cms.FItemNo
	Lv      int32
}

type FRewardEx struct {
	OkItemStatus []FItem
	NgItems      []cms.FItemNo
	Lv           int32
}

type FUniqueItemOptTc struct {
	StartUs cms.FI64Id
	EndUs   cms.FI64Id
}

type FUniqueItemOptMs struct {
	DecomposeLocked bool
	EnchantLocked   bool
	Native          []FHeroStat
	Bonus           []FHeroStat
	Enchant         []FHeroStat
}

type FLocalText struct {
	Locale  string
	Content string
}

type FTalentAutoCfgProperty struct {
	Preset int32
	Use    bool
	Cond1  []cms.EHeroStatType
	Cond2  []cms.EHeroStatType
	Cond3  []cms.EHeroStatType
}

type FCpSub struct {
	Preset    int32
	SubType   cms.ECpSubType
	SubPreset int32
}

type FCpContent struct {
	ContentType cms.ECpContent
	Preset      int32
}

type FCombatPreset struct {
	Preset     int32
	Name       string
	SubPresets []int32 `validate:"len=14"`
}

type FRegServer struct {
	ServerId   cms.FServerId
	ClusterId  cms.FClusterId
	ServerFlag int8
	ServerAge  int32
}

type FPlayServer struct {
	ServerId  cms.FServerId
	ClusterId cms.FClusterId
}

type FPlayerStageRank struct {
	UserId     cms.FUserId
	Nickname   string
	Lv         int32
	Rank       int32
	Difficulty int32
	WinTimeUs  cms.FI64Id
}

type FPlayerRank struct {
	UserId    cms.FUserId
	Nickname  string
	Lv        int32
	Rank      int32
	Score     float64
	WinTimeUs cms.FI64Id
}

type FPvpAttackMults struct {
	Girl []float64
	Lord []float64
	Mate []float64
}

type FChatChannel struct {
	ChanId   cms.FChannelId
	ChanName string
}

type FChatMsg struct {
	ChanId   cms.FChannelId
	UserId   cms.FUserId
	UserName string
	Payload  string
}

type FPushdEvent struct {
	Type cms.EPushdEventType
	Msg  FChatMsg
}

type FWeaponMasterySlot struct {
	MasterySlot     int32
	Step            int32
	Lv              int32
	PaidInstallment int32
}

type FPlayTrack struct {
	Key   string
	Value int32
}

type FTrackDiff struct {
}

type FSystemItemMsg struct {
	UserName   string
	ItemNo     cms.FItemNo
	ItemAmount cms.FI64Id
	ServerId   cms.FServerId
}

type FAssumeGuildMasterMsg struct {
	OldMasterId   cms.FUserId
	OldMasterName string
}

type FL10NMsg struct {
	Content []FLocalText
}

type FComebackConfig struct {
	NormalDiamondRate float64
	EventEnabled      bool
	EventDiamondRate  float64
	InactiveDays      int32
	EventStartUs      cms.FI64Id
	EventEndUs        cms.FI64Id
}

type FComebackServer struct {
	UserId        cms.FUserId
	ServerId      cms.FServerId
	BanStatus     cms.EUserBanStatus
	Nickname      string
	Level         int32
	LastLoginUs   cms.FI64Id
	PaidCash      int32
	RebateDiamond int32
}

type FUser struct {
	UserId      cms.FUserId
	ServerId    cms.FServerId
	ClusterId   cms.FClusterId
	Level       int32
	LastLoginUs cms.FI64Id
	BanStatus   cms.EUserBanStatus
}

type FFriend struct {
	UserId cms.FUserId
	Lv     int32
}

type FUserGuild struct {
	GuildId                       cms.FGuildId
	GuildDonationCount            int32
	GuildDonationResetCounter     int32
	GuildBulkCashback             int32
	GuildBulkCashbackResetCounter int32
}

type FGuildMember struct {
	UserId        cms.FUserId
	Nickname      string
	Lv            int32
	IsOnline      bool
	LastLogoutUs  cms.FI64Id
	BulkNegoPrice int32
	BulkBuyPrice  int32
}

type FGuild struct {
	GuildId               cms.FGuildId
	ServerId              cms.FServerId
	Name                  string
	Exp                   int32
	Level                 int32
	MasterUserId          cms.FUserId
	JoinPolicy            cms.EGuildJoinPolicy
	ViceUserIds           []cms.FUserId
	BulkPrice             int32
	BulkDailyResetCounter int32
	Members               []FGuildMember
	Applicants            []FGuildMember
}

type FGuildMemberContrib struct {
	UserId cms.FUserId
	Total  int32
	Weekly int32
}

type FGuildMemberScore struct {
	UserId cms.FUserId
	Score  float64
}

type FLookupBasic struct {
	Nickname        string
	ServerId        cms.FServerId
	ServerFlag      int8
	Lv              int32
	GirlCombatPower float64
	LordCombatPower float64
	GuildId         cms.FGuildId
	LastLogoutUs    cms.FI64Id
}

type FLookupMate struct {
	Lv     int32 `validate:"gt=0"`
	DuelLv int32 `validate:"gt=0"`
}

type FVersionRedirection struct {
	Review      string
	Required    string
	Recommended string
}

type FVersionInfo struct {
	Ios FVersionRedirection
	Aos FVersionRedirection
	Etc FVersionRedirection
}
