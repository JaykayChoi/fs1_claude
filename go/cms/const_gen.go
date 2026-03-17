package cms

// Int32
const (
	ChatSendCooltimeMsec              int32 = 500
	DevAccountMinLength               int32 = 2
	DevAccountMaxLength               int32 = 10
	DevPasswordMinLength              int32 = 2
	DevPasswordMaxLength              int32 = 8
	NicknameMinLength                 int32 = 2
	NicknameMaxLength                 int32 = 12
	AdvDifficultyMax                  int32 = 300
	BossSummonCost                    int32 = 10
	SummonBtnSeqMax                   int32 = 4
	ResetCycleHour                    int32 = 0
	ResetCycleWeekday                 int32 = 1
	ResetCycleDay                     int32 = 1
	TimeAttackUniqueLimitSec          int32 = 30
	TimeAttackBossLimitSec            int32 = 30
	HuntCondCnt                       int32 = 3
	ItemCombineMachiCost              int32 = 2
	BreakBuffId                       int32 = 2
	BreakImmuneBuffId                 int32 = 22222222
	ScriptBubbleBuffId                int32 = 95
	ScriptBubbleFirstCool             int32 = 1
	ScriptBubbleRunningCool           int32 = 17
	GirlNormalSkillId                 int32 = 1
	LordNormalSkillId                 int32 = 4
	SkillBundleMax                    int32 = 5
	SkillSlotMax                      int32 = 6
	MateSlotMax                       int32 = 2
	MateSkillSlotMax                  int32 = 5
	MateCosMax                        int32 = 32
	MatePlacementMax                  int32 = 15
	MateSpCoolSecMax                  int32 = 60
	TalentSlotMax                     int32 = 9
	TalentBaseStatCnt                 int32 = 5
	TalentRandStatCnt                 int32 = 5
	TalentCreateCost                  int32 = 1
	TalentLevelDeltaMin               int32 = -2
	TalentLevelDeltaMax               int32 = 1
	TalentCreateCooltimeSec           int32 = 2
	TalentAutoCondCnt                 int32 = 3
	PresetMax                         int32 = 10
	PresetLordOffset                  int32 = 100
	PresetNameMinLength               int32 = 1
	PresetNameMaxLength               int32 = 10
	PlayerPreferenceMaxLen            int32 = 10000
	RankingRefreshIntervalSec         int32 = 5
	MailboxSize                       int32 = 50
	AllowedEnchantRandItemCnt         int32 = 100000
	DgAnt04CampingMaxHour             int32 = 8
	DgAnt04CampingMaxMateSlot         int32 = 5
	DgAnt06AttrMaxLv                  int32 = 400
	TimeRewardIntervalSec             int32 = 600
	TimeRewardAdBonusSec              int32 = 7200
	MateCampingRecoveryFactor         int32 = 2147483647
	MateCampingMinRecoverySec         int32 = 0
	DgAnt02TrainingBoostSec           int32 = 1800
	DgReyjaRewardMaxAddCnt            int32 = 1000
	DgAnt06MaxConcentration           int32 = 3
	RepeatableAccRewardsMax           int32 = 4
	BurstChatIntervalSec              int32 = 10
	BurstChatLimit                    int32 = 5
	MasekiSlotMax                     int32 = 7
	MasekiUiMaxAmountPerSlot          int32 = 100
	LumiSlotMax                       int32 = 5
	DailyQuestPackNo                  int32 = 1
	GuildDailyQuestPackNo             int32 = 3
	RedeemCodeMinLength               int32 = 1
	RedeemCodeMaxLength               int32 = 16
	GuildMaxApplicants                int32 = 50
	GuildContribPerDonation           int32 = 100
	GuildCreateCost                   int32 = 1000
	GuildMaxRecommend                 int32 = 10
	DgAntTrainingInstantFinishMaxCost int32 = 1000
	EmailCodeMaxTryCnt                int32 = 3
	GuildRaidClearRewardCntMax        int32 = 6
	GuildRaidTryCntPerDayMax          int32 = 2
	BattlefieldOpeningHour            int32 = 1
	BattlefieldMaxPlaceHourPerMate    int32 = 8
	BattlefieldMaxPlaceSpotCount      int32 = 4
)

// Float32
const (
	GameSpeedX2            float32 = 1.5
	GameSpeedX3            float32 = 2.0
	AttackSpeedDefault     float32 = 1.0
	AttackSpeedMax         float32 = 15.0
	AttackSpeedCoefficient float32 = 1.0
	MoveSpeedDefault       float32 = 672.0
	MoveSpeedMax           float32 = 1000.0
	SkillDodgeConst        float32 = 5.0
	SkillDefanceConst      float32 = 8000.0
	AttackAccuracyConst    float32 = 0.0
	FxdepthForeground      float32 = 210.0
	DarkPowerStatRatio     float32 = 0.003
	BaseStatAccuracyRatio  float32 = 1.0
	BattlefieldTimeLimit   float32 = 60.0
	AccuracyConstPvp       float32 = 0.3
	AccuracyConstPve       float32 = 0.8
)

// Int64
const (
	DateTimeZeroUs int64 = -62135596800
)
