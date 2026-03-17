package serr

import "fmt"

const (
	HandleNone  EHandleType = 0
	HandleToast EHandleType = 1
	HandleClose EHandleType = 2
	HandleLobby EHandleType = 3
)
const HandleMax EHandleType = 4

var gStrsHandle = [...]string{
	"None",
	"Toast",
	"Close",
	"Lobby",
}

func (this EHandleType) String() string {
	if this >= 0 && this < HandleMax {
		return gStrsHandle[this]
	}

	return fmt.Sprintf("EHandleType(%d)", this)
}

const (
	CodeNoError                        ECodeType = 0
	CodeGeneral                        ECodeType = 1
	CodePanic                          ECodeType = 2
	CodeInvalidParam                   ECodeType = 3
	CodeAccountPasswordMismatch        ECodeType = 4
	CodeProtocolVersionMismatch        ECodeType = 5
	CodeInvalidAppVersion              ECodeType = 6
	CodePrelaunchGmAccess              ECodeType = 7
	CodeBannedAccount                  ECodeType = 8
	CodeSuspendedAccount               ECodeType = 9
	CodeDeletedAccount                 ECodeType = 10
	CodeCheatForbidden                 ECodeType = 11
	CodeDungeonTimeout                 ECodeType = 12
	CodeInvalidIdToken                 ECodeType = 13
	CodeInvalidAccessToken             ECodeType = 14
	CodeInvalidState                   ECodeType = 15
	CodeEmailCodeMismatch              ECodeType = 16
	CodeEmailCodeMismatchIgnored       ECodeType = 17
	CodeNoLinkedEmailAccount           ECodeType = 18
	CodeTargetEmailAlreadyLinked       ECodeType = 19
	CodeInvalidParamIgnored            ECodeType = 20
	CodeAlreadyInStage                 ECodeType = 21
	CodeAlreadyFoundMonster            ECodeType = 22
	CodeAlreadySelected                ECodeType = 23
	CodeAlreadyStarted                 ECodeType = 24
	CodeNotStarted                     ECodeType = 25
	CodeNotFinished                    ECodeType = 26
	CodeNoRewardToGet                  ECodeType = 27
	CodeUnavailable                    ECodeType = 28
	CodeMaxStep                        ECodeType = 29
	CodeContentReset                   ECodeType = 30
	CodeContentTimeout                 ECodeType = 31
	CodeMaxLv                          ECodeType = 32
	CodeInsufficientExp                ECodeType = 33
	CodeAlreadyDone                    ECodeType = 34
	CodeInvalidOpponent                ECodeType = 35
	CodeMailboxFull                    ECodeType = 36
	CodeMaxEnchantLv                   ECodeType = 37
	CodeNotEnoughLv                    ECodeType = 38
	CodeUnfoundMonster                 ECodeType = 39
	CodeUnreachableAdvStage            ECodeType = 40
	CodeDuplicateNickname              ECodeType = 41
	CodeAlreadyHaveNickname            ECodeType = 42
	CodeInvalidName                    ECodeType = 43
	CodeInvalidNickname                ECodeType = 44
	CodeInvalidPresetNameLength        ECodeType = 45
	CodeInsufficientItem               ECodeType = 46
	CodeItemNotFound                   ECodeType = 47
	CodeItemLimitExceeded              ECodeType = 48
	CodeUniqueItemExists               ECodeType = 49
	CodeInsufficientTicket             ECodeType = 50
	CodeTicketWaitTime                 ECodeType = 51
	CodeInsufficientHuntCost           ECodeType = 52
	CodeHuntTimeout                    ECodeType = 53
	CodeHuntMaxCount                   ECodeType = 54
	CodeInsufficientDarkEnergy         ECodeType = 55
	CodeInsufficientDarkLvUpCost       ECodeType = 56
	CodeItemCombineNoRecipe            ECodeType = 57
	CodePackageNoAntInvest             ECodeType = 58
	CodeMaxDarkLv                      ECodeType = 59
	CodeUnconfirmedTalentExists        ECodeType = 60
	CodeUnconfirmedTalentRewardExists  ECodeType = 61
	CodeNeitherTalentNorRewardsExit    ECodeType = 62
	CodeNoTalentAutoSetting            ECodeType = 63
	CodeTalentCreateCooltime           ECodeType = 64
	CodeHuntResetTime                  ECodeType = 65
	CodeAlreadyEquipped                ECodeType = 66
	CodeAlreadyUnequipped              ECodeType = 67
	CodeAlreadyLocked                  ECodeType = 68
	CodeAlreadyUnlocked                ECodeType = 69
	CodeUnlockFirst                    ECodeType = 70
	CodeNoNeedToUnlock                 ECodeType = 71
	CodeNothingToLearn                 ECodeType = 72
	CodeSummonDuplicateAction          ECodeType = 73
	CodeSummonDailyLimit               ECodeType = 74
	CodeSummonResetTime                ECodeType = 75
	CodeCheckInResetTime               ECodeType = 76
	CodeCheckInNoDailyReward           ECodeType = 77
	CodeCheckInNoOnlineReward          ECodeType = 78
	CodeCheckInNoOfflineReward         ECodeType = 79
	CodeShopDuplicateAction            ECodeType = 80
	CodeShopResetTime                  ECodeType = 81
	CodeShopNotInPeriod                ECodeType = 82
	CodeShopForbidden                  ECodeType = 83
	CodeJobQuestInactive               ECodeType = 84
	CodeJobQuestInvalidState           ECodeType = 85
	CodeJobQuestIncomplete             ECodeType = 86
	CodeJobQuestInvalidStep            ECodeType = 87
	CodeJobAlreadyPromoted             ECodeType = 88
	CodeJobDisqualifiedToReset         ECodeType = 89
	CodeJobAwakLocked                  ECodeType = 90
	CodeJobAwakNoSlotToOpen            ECodeType = 91
	CodeJobAwakIsClosedSlot            ECodeType = 92
	CodeJobAwakHasClosedSlot           ECodeType = 93
	CodeEventUiExpired                 ECodeType = 94
	CodeSubEventExpired                ECodeType = 95
	CodePassExpired                    ECodeType = 96
	CodeEventSummonFirstToUnlock       ECodeType = 97
	CodeAlreadyRegisteredServer        ECodeType = 98
	CodeRegisterServerFirst            ECodeType = 99
	CodeAlreadyRegisteredRanking       ECodeType = 100
	CodeDisqualifiedForRanking         ECodeType = 101
	CodePlayerNotFound                 ECodeType = 102
	CodeNoAvailablePreference          ECodeType = 103
	CodePreferenceUploadFailed         ECodeType = 104
	CodeNicknameForbidden              ECodeType = 105
	CodePushdError                     ECodeType = 106
	CodeIapReceiptError                ECodeType = 107
	CodeChatMsgMaxLength               ECodeType = 108
	CodeResetByCycle                   ECodeType = 109
	CodeAlreadyRewarded                ECodeType = 110
	CodeQuestIncomplete                ECodeType = 111
	CodeUnusablePeriod                 ECodeType = 112
	CodeUnusableCode                   ECodeType = 113
	CodeDgZeroDamageError              ECodeType = 114
	CodeGuildAlreadyJoinedAnotherGuild ECodeType = 115
	CodeGuildApplicantLimitExceeded    ECodeType = 116
	CodeGuildApplicantNotFound         ECodeType = 117
	CodeGuildCannotDonateMore          ECodeType = 118
	CodeGuildHasMembers                ECodeType = 119
	CodeGuildMasterCannotJoin          ECodeType = 120
	CodeGuildMasterCannotLeave         ECodeType = 121
	CodeGuildMemberLimitExceeded       ECodeType = 122
	CodeGuildNameAlreadyExists         ECodeType = 123
	CodeGuildNotFound                  ECodeType = 124
	CodeGuildNotMaster                 ECodeType = 125
	CodeGuildNotMember                 ECodeType = 126
	CodeGuildViceUserLimitExceeded     ECodeType = 127
	CodeGuildBulkAlreadyNego           ECodeType = 128
	CodeGuildJoinDayRestricted         ECodeType = 129
	CodeGuildBulkNegoNotYet            ECodeType = 130
	CodeGuildBulkAlreadyBought         ECodeType = 131
	CodeNoChange                       ECodeType = 132
	CodeBattlefieldOutOfSync           ECodeType = 133
	CodeBattlefieldClosed              ECodeType = 134
	CodeBattlefieldCannotPlaceMore     ECodeType = 135
	CodeBattlefieldInProtection        ECodeType = 136
	CodeBattlefieldInCombatLock        ECodeType = 137
	CodeBattlefieldCombatLockExpired   ECodeType = 138
	CodeBattlefieldAlreadyInAttack     ECodeType = 139
	CodeBattlefieldAlreadyPlacedMate   ECodeType = 140
	CodeArenaRankingProcessing         ECodeType = 141
	CodeCannotInviteEachOther          ECodeType = 142
	CodeCannotInviteSameAccount        ECodeType = 143
	CodeInvitorFull                    ECodeType = 144
)
const CodeMax ECodeType = 145

var gStrsCode = [...]string{
	"NoError",
	"General",
	"Panic",
	"InvalidParam",
	"AccountPasswordMismatch",
	"ProtocolVersionMismatch",
	"InvalidAppVersion",
	"PrelaunchGmAccess",
	"BannedAccount",
	"SuspendedAccount",
	"DeletedAccount",
	"CheatForbidden",
	"DungeonTimeout",
	"InvalidIdToken",
	"InvalidAccessToken",
	"InvalidState",
	"EmailCodeMismatch",
	"EmailCodeMismatchIgnored",
	"NoLinkedEmailAccount",
	"TargetEmailAlreadyLinked",
	"InvalidParamIgnored",
	"AlreadyInStage",
	"AlreadyFoundMonster",
	"AlreadySelected",
	"AlreadyStarted",
	"NotStarted",
	"NotFinished",
	"NoRewardToGet",
	"Unavailable",
	"MaxStep",
	"ContentReset",
	"ContentTimeout",
	"MaxLv",
	"InsufficientExp",
	"AlreadyDone",
	"InvalidOpponent",
	"MailboxFull",
	"MaxEnchantLv",
	"NotEnoughLv",
	"UnfoundMonster",
	"UnreachableAdvStage",
	"DuplicateNickname",
	"AlreadyHaveNickname",
	"InvalidName",
	"InvalidNickname",
	"InvalidPresetNameLength",
	"InsufficientItem",
	"ItemNotFound",
	"ItemLimitExceeded",
	"UniqueItemExists",
	"InsufficientTicket",
	"TicketWaitTime",
	"InsufficientHuntCost",
	"HuntTimeout",
	"HuntMaxCount",
	"InsufficientDarkEnergy",
	"InsufficientDarkLvUpCost",
	"ItemCombineNoRecipe",
	"PackageNoAntInvest",
	"MaxDarkLv",
	"UnconfirmedTalentExists",
	"UnconfirmedTalentRewardExists",
	"NeitherTalentNorRewardsExit",
	"NoTalentAutoSetting",
	"TalentCreateCooltime",
	"HuntResetTime",
	"AlreadyEquipped",
	"AlreadyUnequipped",
	"AlreadyLocked",
	"AlreadyUnlocked",
	"UnlockFirst",
	"NoNeedToUnlock",
	"NothingToLearn",
	"SummonDuplicateAction",
	"SummonDailyLimit",
	"SummonResetTime",
	"CheckInResetTime",
	"CheckInNoDailyReward",
	"CheckInNoOnlineReward",
	"CheckInNoOfflineReward",
	"ShopDuplicateAction",
	"ShopResetTime",
	"ShopNotInPeriod",
	"ShopForbidden",
	"JobQuestInactive",
	"JobQuestInvalidState",
	"JobQuestIncomplete",
	"JobQuestInvalidStep",
	"JobAlreadyPromoted",
	"JobDisqualifiedToReset",
	"JobAwakLocked",
	"JobAwakNoSlotToOpen",
	"JobAwakIsClosedSlot",
	"JobAwakHasClosedSlot",
	"EventUiExpired",
	"SubEventExpired",
	"PassExpired",
	"EventSummonFirstToUnlock",
	"AlreadyRegisteredServer",
	"RegisterServerFirst",
	"AlreadyRegisteredRanking",
	"DisqualifiedForRanking",
	"PlayerNotFound",
	"NoAvailablePreference",
	"PreferenceUploadFailed",
	"NicknameForbidden",
	"PushdError",
	"IapReceiptError",
	"ChatMsgMaxLength",
	"ResetByCycle",
	"AlreadyRewarded",
	"QuestIncomplete",
	"UnusablePeriod",
	"UnusableCode",
	"DgZeroDamageError",
	"GuildAlreadyJoinedAnotherGuild",
	"GuildApplicantLimitExceeded",
	"GuildApplicantNotFound",
	"GuildCannotDonateMore",
	"GuildHasMembers",
	"GuildMasterCannotJoin",
	"GuildMasterCannotLeave",
	"GuildMemberLimitExceeded",
	"GuildNameAlreadyExists",
	"GuildNotFound",
	"GuildNotMaster",
	"GuildNotMember",
	"GuildViceUserLimitExceeded",
	"GuildBulkAlreadyNego",
	"GuildJoinDayRestricted",
	"GuildBulkNegoNotYet",
	"GuildBulkAlreadyBought",
	"NoChange",
	"BattlefieldOutOfSync",
	"BattlefieldClosed",
	"BattlefieldCannotPlaceMore",
	"BattlefieldInProtection",
	"BattlefieldInCombatLock",
	"BattlefieldCombatLockExpired",
	"BattlefieldAlreadyInAttack",
	"BattlefieldAlreadyPlacedMate",
	"ArenaRankingProcessing",
	"CannotInviteEachOther",
	"CannotInviteSameAccount",
	"InvitorFull",
}

func (this ECodeType) String() string {
	if this >= 0 && this < CodeMax {
		return gStrsCode[this]
	}

	return fmt.Sprintf("ECodeType(%d)", this)
}

var gErrorList = []*FError{
	{
		CodeNoError,
		HandleNone,
		nil,
	},
	{
		CodeGeneral,
		HandleClose,
		nil,
	},
	{
		CodePanic,
		HandleClose,
		nil,
	},
	{
		CodeInvalidParam,
		HandleClose,
		nil,
	},
	{
		CodeAccountPasswordMismatch,
		HandleLobby,
		nil,
	},
	{
		CodeProtocolVersionMismatch,
		HandleClose,
		nil,
	},
	{
		CodeInvalidAppVersion,
		HandleClose,
		nil,
	},
	{
		CodePrelaunchGmAccess,
		HandleClose,
		nil,
	},
	{
		CodeBannedAccount,
		HandleClose,
		nil,
	},
	{
		CodeSuspendedAccount,
		HandleClose,
		nil,
	},
	{
		CodeDeletedAccount,
		HandleClose,
		nil,
	},
	{
		CodeCheatForbidden,
		HandleClose,
		nil,
	},
	{
		CodeDungeonTimeout,
		HandleToast,
		nil,
	},
	{
		CodeInvalidIdToken,
		HandleClose,
		nil,
	},
	{
		CodeInvalidAccessToken,
		HandleClose,
		nil,
	},
	{
		CodeInvalidState,
		HandleClose,
		nil,
	},
	{
		CodeEmailCodeMismatch,
		HandleClose,
		nil,
	},
	{
		CodeEmailCodeMismatchIgnored,
		HandleToast,
		nil,
	},
	{
		CodeNoLinkedEmailAccount,
		HandleToast,
		nil,
	},
	{
		CodeTargetEmailAlreadyLinked,
		HandleToast,
		nil,
	},
	{
		CodeInvalidParamIgnored,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyInStage,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyFoundMonster,
		HandleToast,
		nil,
	},
	{
		CodeAlreadySelected,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyStarted,
		HandleToast,
		nil,
	},
	{
		CodeNotStarted,
		HandleToast,
		nil,
	},
	{
		CodeNotFinished,
		HandleToast,
		nil,
	},
	{
		CodeNoRewardToGet,
		HandleToast,
		nil,
	},
	{
		CodeUnavailable,
		HandleToast,
		nil,
	},
	{
		CodeMaxStep,
		HandleToast,
		nil,
	},
	{
		CodeContentReset,
		HandleToast,
		nil,
	},
	{
		CodeContentTimeout,
		HandleToast,
		nil,
	},
	{
		CodeMaxLv,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientExp,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyDone,
		HandleToast,
		nil,
	},
	{
		CodeInvalidOpponent,
		HandleToast,
		nil,
	},
	{
		CodeMailboxFull,
		HandleToast,
		nil,
	},
	{
		CodeMaxEnchantLv,
		HandleToast,
		nil,
	},
	{
		CodeNotEnoughLv,
		HandleToast,
		nil,
	},
	{
		CodeUnfoundMonster,
		HandleToast,
		nil,
	},
	{
		CodeUnreachableAdvStage,
		HandleToast,
		nil,
	},
	{
		CodeDuplicateNickname,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyHaveNickname,
		HandleToast,
		nil,
	},
	{
		CodeInvalidName,
		HandleToast,
		nil,
	},
	{
		CodeInvalidNickname,
		HandleToast,
		nil,
	},
	{
		CodeInvalidPresetNameLength,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientItem,
		HandleToast,
		nil,
	},
	{
		CodeItemNotFound,
		HandleToast,
		nil,
	},
	{
		CodeItemLimitExceeded,
		HandleToast,
		nil,
	},
	{
		CodeUniqueItemExists,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientTicket,
		HandleToast,
		nil,
	},
	{
		CodeTicketWaitTime,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientHuntCost,
		HandleToast,
		nil,
	},
	{
		CodeHuntTimeout,
		HandleToast,
		nil,
	},
	{
		CodeHuntMaxCount,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientDarkEnergy,
		HandleToast,
		nil,
	},
	{
		CodeInsufficientDarkLvUpCost,
		HandleToast,
		nil,
	},
	{
		CodeItemCombineNoRecipe,
		HandleToast,
		nil,
	},
	{
		CodePackageNoAntInvest,
		HandleToast,
		nil,
	},
	{
		CodeMaxDarkLv,
		HandleToast,
		nil,
	},
	{
		CodeUnconfirmedTalentExists,
		HandleToast,
		nil,
	},
	{
		CodeUnconfirmedTalentRewardExists,
		HandleToast,
		nil,
	},
	{
		CodeNeitherTalentNorRewardsExit,
		HandleToast,
		nil,
	},
	{
		CodeNoTalentAutoSetting,
		HandleToast,
		nil,
	},
	{
		CodeTalentCreateCooltime,
		HandleToast,
		nil,
	},
	{
		CodeHuntResetTime,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyEquipped,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyUnequipped,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyLocked,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyUnlocked,
		HandleToast,
		nil,
	},
	{
		CodeUnlockFirst,
		HandleToast,
		nil,
	},
	{
		CodeNoNeedToUnlock,
		HandleToast,
		nil,
	},
	{
		CodeNothingToLearn,
		HandleToast,
		nil,
	},
	{
		CodeSummonDuplicateAction,
		HandleToast,
		nil,
	},
	{
		CodeSummonDailyLimit,
		HandleToast,
		nil,
	},
	{
		CodeSummonResetTime,
		HandleToast,
		nil,
	},
	{
		CodeCheckInResetTime,
		HandleToast,
		nil,
	},
	{
		CodeCheckInNoDailyReward,
		HandleToast,
		nil,
	},
	{
		CodeCheckInNoOnlineReward,
		HandleToast,
		nil,
	},
	{
		CodeCheckInNoOfflineReward,
		HandleToast,
		nil,
	},
	{
		CodeShopDuplicateAction,
		HandleToast,
		nil,
	},
	{
		CodeShopResetTime,
		HandleToast,
		nil,
	},
	{
		CodeShopNotInPeriod,
		HandleToast,
		nil,
	},
	{
		CodeShopForbidden,
		HandleToast,
		nil,
	},
	{
		CodeJobQuestInactive,
		HandleToast,
		nil,
	},
	{
		CodeJobQuestInvalidState,
		HandleToast,
		nil,
	},
	{
		CodeJobQuestIncomplete,
		HandleToast,
		nil,
	},
	{
		CodeJobQuestInvalidStep,
		HandleToast,
		nil,
	},
	{
		CodeJobAlreadyPromoted,
		HandleToast,
		nil,
	},
	{
		CodeJobDisqualifiedToReset,
		HandleToast,
		nil,
	},
	{
		CodeJobAwakLocked,
		HandleToast,
		nil,
	},
	{
		CodeJobAwakNoSlotToOpen,
		HandleToast,
		nil,
	},
	{
		CodeJobAwakIsClosedSlot,
		HandleToast,
		nil,
	},
	{
		CodeJobAwakHasClosedSlot,
		HandleToast,
		nil,
	},
	{
		CodeEventUiExpired,
		HandleToast,
		nil,
	},
	{
		CodeSubEventExpired,
		HandleToast,
		nil,
	},
	{
		CodePassExpired,
		HandleToast,
		nil,
	},
	{
		CodeEventSummonFirstToUnlock,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyRegisteredServer,
		HandleToast,
		nil,
	},
	{
		CodeRegisterServerFirst,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyRegisteredRanking,
		HandleToast,
		nil,
	},
	{
		CodeDisqualifiedForRanking,
		HandleToast,
		nil,
	},
	{
		CodePlayerNotFound,
		HandleToast,
		nil,
	},
	{
		CodeNoAvailablePreference,
		HandleToast,
		nil,
	},
	{
		CodePreferenceUploadFailed,
		HandleToast,
		nil,
	},
	{
		CodeNicknameForbidden,
		HandleToast,
		nil,
	},
	{
		CodePushdError,
		HandleToast,
		nil,
	},
	{
		CodeIapReceiptError,
		HandleToast,
		nil,
	},
	{
		CodeChatMsgMaxLength,
		HandleToast,
		nil,
	},
	{
		CodeResetByCycle,
		HandleToast,
		nil,
	},
	{
		CodeAlreadyRewarded,
		HandleToast,
		nil,
	},
	{
		CodeQuestIncomplete,
		HandleToast,
		nil,
	},
	{
		CodeUnusablePeriod,
		HandleToast,
		nil,
	},
	{
		CodeUnusableCode,
		HandleToast,
		nil,
	},
	{
		CodeDgZeroDamageError,
		HandleToast,
		nil,
	},
	{
		CodeGuildAlreadyJoinedAnotherGuild,
		HandleToast,
		nil,
	},
	{
		CodeGuildApplicantLimitExceeded,
		HandleToast,
		nil,
	},
	{
		CodeGuildApplicantNotFound,
		HandleToast,
		nil,
	},
	{
		CodeGuildCannotDonateMore,
		HandleLobby,
		nil,
	},
	{
		CodeGuildHasMembers,
		HandleLobby,
		nil,
	},
	{
		CodeGuildMasterCannotJoin,
		HandleLobby,
		nil,
	},
	{
		CodeGuildMasterCannotLeave,
		HandleLobby,
		nil,
	},
	{
		CodeGuildMemberLimitExceeded,
		HandleToast,
		nil,
	},
	{
		CodeGuildNameAlreadyExists,
		HandleToast,
		nil,
	},
	{
		CodeGuildNotFound,
		HandleToast,
		nil,
	},
	{
		CodeGuildNotMaster,
		HandleLobby,
		nil,
	},
	{
		CodeGuildNotMember,
		HandleLobby,
		nil,
	},
	{
		CodeGuildViceUserLimitExceeded,
		HandleToast,
		nil,
	},
	{
		CodeGuildBulkAlreadyNego,
		HandleToast,
		nil,
	},
	{
		CodeGuildJoinDayRestricted,
		HandleToast,
		nil,
	},
	{
		CodeGuildBulkNegoNotYet,
		HandleToast,
		nil,
	},
	{
		CodeGuildBulkAlreadyBought,
		HandleToast,
		nil,
	},
	{
		CodeNoChange,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldOutOfSync,
		HandleLobby,
		nil,
	},
	{
		CodeBattlefieldClosed,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldCannotPlaceMore,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldInProtection,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldInCombatLock,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldCombatLockExpired,
		HandleLobby,
		nil,
	},
	{
		CodeBattlefieldAlreadyInAttack,
		HandleToast,
		nil,
	},
	{
		CodeBattlefieldAlreadyPlacedMate,
		HandleToast,
		nil,
	},
	{
		CodeArenaRankingProcessing,
		HandleToast,
		nil,
	},
	{
		CodeCannotInviteEachOther,
		HandleToast,
		nil,
	},
	{
		CodeCannotInviteSameAccount,
		HandleToast,
		nil,
	},
	{
		CodeInvitorFull,
		HandleToast,
		nil,
	},
}
