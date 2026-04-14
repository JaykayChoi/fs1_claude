package cms

// Int32
const (
	ChatSendCooltimeMsec      int32 = 500
	DevAccountMinLength       int32 = 2
	DevAccountMaxLength       int32 = 10
	DevPasswordMinLength      int32 = 2
	DevPasswordMaxLength      int32 = 8
	NicknameMinLength         int32 = 2
	NicknameMaxLength         int32 = 12
	ResetCycleHour            int32 = 0
	ResetCycleWeekday         int32 = 1
	ResetCycleDay             int32 = 1
	PlayerPreferenceMaxLen    int32 = 10000
	RankingRefreshIntervalSec int32 = 5
	MailboxSize               int32 = 50
	BurstChatIntervalSec      int32 = 10
	BurstChatLimit            int32 = 5
	RedeemCodeMinLength       int32 = 1
	RedeemCodeMaxLength       int32 = 16
	GuildMaxApplicants        int32 = 50
	GuildContribPerDonation   int32 = 100
	GuildCreateCost           int32 = 1000
	GuildMaxRecommend         int32 = 10
	EmailCodeMaxTryCnt        int32 = 3
	DefaultPosX               int32 = 0
	DefaultPosY               int32 = 0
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

// Item
const (
	ItemNoGold FItemNo = 1
)
