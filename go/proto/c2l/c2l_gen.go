package c2l

import (
	"fs1/cms"
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 5

type IPacket interface {
	PacketType() EC2lType
}

type EC2lType int32

const (
	C2lEmailLoginAuto                EC2lType = 0
	C2lEmailLogin                    EC2lType = 1
	C2lEmailLoginConfirm             EC2lType = 2
	C2lEmailLink                     EC2lType = 3
	C2lEmailLinkConfirm              EC2lType = 4
	C2lAppleLogin                    EC2lType = 5
	C2lAppleLoginAuto                EC2lType = 6
	C2lAppleLink                     EC2lType = 7
	C2lAppleRelink                   EC2lType = 8
	C2lAuthChangeServer              EC2lType = 9
	C2lAuthGetUsers                  EC2lType = 10
	C2lGoogleLogin                   EC2lType = 11
	C2lGoogleLoginAuto               EC2lType = 12
	C2lGoogleLink                    EC2lType = 13
	C2lGoogleRelink                  EC2lType = 14
	C2lDevLogin                      EC2lType = 15
	C2lGuestLogin                    EC2lType = 16
	C2lVerify                        EC2lType = 17
	C2lLogout                        EC2lType = 18
	C2lDeleteAccount                 EC2lType = 19
	C2lPing                          EC2lType = 20
	C2lRegisterNickname              EC2lType = 21
	C2lChangeNickname                EC2lType = 22
	C2lRegisterChat                  EC2lType = 23
	C2lChangeProfile                 EC2lType = 24
	C2lGetServersForComeback         EC2lType = 25
	C2lConfirmServerForComeback      EC2lType = 26
	C2lServiceStatus                 EC2lType = 27
	C2lCheatItem                     EC2lType = 28
	C2lCheatNewUniqueItem            EC2lType = 29
	C2lCheatDelUniqueItem            EC2lType = 30
	C2lCheatNewSeasonPass            EC2lType = 31
	C2lCheatDarkLvUp                 EC2lType = 32
	C2lCheatAdvGoTo                  EC2lType = 33
	C2lCheatClearHunt                EC2lType = 34
	C2lCheatCompletePassQuest        EC2lType = 35
	C2lCheatCompleteQuest            EC2lType = 36
	C2lCheatFinishHunt               EC2lType = 37
	C2lCheatMail                     EC2lType = 38
	C2lCheatGuideQuestGoTo           EC2lType = 39
	C2lCheatDayMissionOpenAll        EC2lType = 40
	C2lCheatServerAge                EC2lType = 41
	C2lCheatSetBoolVar               EC2lType = 42
	C2lCheatResetContent             EC2lType = 43
	C2lCheatRefreshContent           EC2lType = 44
	C2lCheatWasSetExp                EC2lType = 45
	C2lCheatWasSetPity               EC2lType = 46
	C2lCheatLumiSetExp               EC2lType = 47
	C2lCheatMaCompleteCreate         EC2lType = 48
	C2lCheatMaFinishCreate           EC2lType = 49
	C2lCheatMaEnchant                EC2lType = 50
	C2lCheatJobCompleteQuest         EC2lType = 51
	C2lCheatEventStepForward         EC2lType = 52
	C2lCheatMateAcademyLv            EC2lType = 53
	C2lAdvStatus                     EC2lType = 54
	C2lAdvCreate                     EC2lType = 55
	C2lAdvWin                        EC2lType = 56
	C2lAdvLose                       EC2lType = 57
	C2lAdvMoveTo                     EC2lType = 58
	C2lAdvEncounterAreaBoss          EC2lType = 59
	C2lAdvChallengeAreaBoss          EC2lType = 60
	C2lAdvSummonAreaBoss             EC2lType = 61
	C2lAdvWinAreaBoss                EC2lType = 62
	C2lAdvLoseAreaBoss               EC2lType = 63
	C2lDgStatus                      EC2lType = 64
	C2lDgStartTraining               EC2lType = 65
	C2lDgBoostTraining               EC2lType = 66
	C2lDgInstantFinishTraining       EC2lType = 67
	C2lDgFinishTraining              EC2lType = 68
	C2lDgEnterAnt                    EC2lType = 69
	C2lDgEnterEvent                  EC2lType = 70
	C2lDgGuildRaidStatus             EC2lType = 71
	C2lDgFetchGuildRaidClearRewards  EC2lType = 72
	C2lDgEnterGuildRaid              EC2lType = 73
	C2lDgEndGuildRaid                EC2lType = 74
	C2lDgEnterMain                   EC2lType = 75
	C2lDgWinAnt                      EC2lType = 76
	C2lDgWinEvent                    EC2lType = 77
	C2lDgWinMain                     EC2lType = 78
	C2lDgSweepAnt                    EC2lType = 79
	C2lDgSweepEvent                  EC2lType = 80
	C2lDgSweepMain                   EC2lType = 81
	C2lDgLoseAnt                     EC2lType = 82
	C2lDgLoseEvent                   EC2lType = 83
	C2lDgLoseMain                    EC2lType = 84
	C2lDgStartReyjaPlay              EC2lType = 85
	C2lDgEnterEventRaid              EC2lType = 86
	C2lDgEnterMainRaid               EC2lType = 87
	C2lDgEndEventRaid                EC2lType = 88
	C2lDgEndMainRaid                 EC2lType = 89
	C2lDgEndReyjaPlay                EC2lType = 90
	C2lDgEndFreyja                   EC2lType = 91
	C2lDgEstimateFreyjaRewards       EC2lType = 92
	C2lDgConfirmFreyjaRewards        EC2lType = 93
	C2lDgBuyFacility                 EC2lType = 94
	C2lDgEnchantFacility             EC2lType = 95
	C2lDgEnchantShelter              EC2lType = 96
	C2lDgJoinAntCamping              EC2lType = 97
	C2lDgAntRewards                  EC2lType = 98
	C2lDgEstimateAntCampingRewards   EC2lType = 99
	C2lDgConfirmAntCampingRewards    EC2lType = 100
	C2lDgMainConvertAdTicket         EC2lType = 101
	C2lEquipEnchant                  EC2lType = 102
	C2lEquipEnchantWithCommon        EC2lType = 103
	C2lEquipMaxLvEnchant             EC2lType = 104
	C2lEquipRewards                  EC2lType = 105
	C2lEquipSet                      EC2lType = 106
	C2lEquipUnset                    EC2lType = 107
	C2lHeroStatus                    EC2lType = 108
	C2lItemStatus                    EC2lType = 109
	C2lItemCombine                   EC2lType = 110
	C2lItemChangeLock                EC2lType = 111
	C2lItemEnchantOpt                EC2lType = 112
	C2lItemDpTransform               EC2lType = 113
	C2lItemCancelDpTransform         EC2lType = 114
	C2lItemUnbox                     EC2lType = 115
	C2lMateStatus                    EC2lType = 116
	C2lMateSetPresetName             EC2lType = 117
	C2lMateSetPresetFlag             EC2lType = 118
	C2lMateSetPresetSlots            EC2lType = 119
	C2lMateWearCos                   EC2lType = 120
	C2lMateBuyCos                    EC2lType = 121
	C2lMateSetSpCoolSec              EC2lType = 122
	C2lMateSetPlacement              EC2lType = 123
	C2lMateLearnSkill                EC2lType = 124
	C2lMateEnchantSkill              EC2lType = 125
	C2lMateResetSkill                EC2lType = 126
	C2lMateResetSkillAll             EC2lType = 127
	C2lMateSetSkillSlot              EC2lType = 128
	C2lMateUnsetSkillSlot            EC2lType = 129
	C2lMateEnchantGear               EC2lType = 130
	C2lMateResetGear                 EC2lType = 131
	C2lMateResetGearAll              EC2lType = 132
	C2lMateEnchant                   EC2lType = 133
	C2lMateEnchantMaxLv              EC2lType = 134
	C2lMateCommonLvUp                EC2lType = 135
	C2lMateDuelLvUp                  EC2lType = 136
	C2lHuntStatus                    EC2lType = 137
	C2lHuntCreate                    EC2lType = 138
	C2lHuntChange                    EC2lType = 139
	C2lHuntWin                       EC2lType = 140
	C2lHuntLose                      EC2lType = 141
	C2lHuntPause                     EC2lType = 142
	C2lHuntResume                    EC2lType = 143
	C2lHuntTrain                     EC2lType = 144
	C2lMailStatus                    EC2lType = 145
	C2lMailReceiveAllItems           EC2lType = 146
	C2lMailReceiveItems              EC2lType = 147
	C2lMailDelete                    EC2lType = 148
	C2lSummonStatus                  EC2lType = 149
	C2lSummonWasGazua                EC2lType = 150
	C2lSummonWasExchange             EC2lType = 151
	C2lSummonGlobalGazua             EC2lType = 152
	C2lSummonGlobalSelectSummonItem  EC2lType = 153
	C2lShopHotDealOpen               EC2lType = 154
	C2lShopDominoDealOpen            EC2lType = 155
	C2lShopStatus                    EC2lType = 156
	C2lShopBuy                       EC2lType = 157
	C2lCheckInStatus                 EC2lType = 158
	C2lCheckInGetDailyReward         EC2lType = 159
	C2lCheckInGetOnlineReward        EC2lType = 160
	C2lCheckInGetOnlineAdReward      EC2lType = 161
	C2lCheckInGetOfflineAdReward     EC2lType = 162
	C2lCheckInSpinRoulette           EC2lType = 163
	C2lJobStatus                     EC2lType = 164
	C2lJobRewardQuest                EC2lType = 165
	C2lJobPromote                    EC2lType = 166
	C2lJobReset                      EC2lType = 167
	C2lJobOpenAwak                   EC2lType = 168
	C2lJobEnchantAwak                EC2lType = 169
	C2lJobExchangeAwak               EC2lType = 170
	C2lPresetSetCpSubType            EC2lType = 171
	C2lPresetSetCpContent            EC2lType = 172
	C2lPresetSetCpName               EC2lType = 173
	C2lPresetSetMasekiName           EC2lType = 174
	C2lPresetBindMaseki              EC2lType = 175
	C2lPresetUnbindMaseki            EC2lType = 176
	C2lPresetDecomposeMaseki         EC2lType = 177
	C2lSkillEnchant                  EC2lType = 178
	C2lSkillMaxLvEnchant             EC2lType = 179
	C2lSkillSetPreset                EC2lType = 180
	C2lSkillSetPresetName            EC2lType = 181
	C2lSkillUnsetPresetName          EC2lType = 182
	C2lSkillRewards                  EC2lType = 183
	C2lSocialBattlefieldGetHistory   EC2lType = 184
	C2lSocialBattlefieldStatus       EC2lType = 185
	C2lSocialBattlefieldZoneStatus   EC2lType = 186
	C2lSocialBattlefieldTryPlace     EC2lType = 187
	C2lSocialBattlefieldApplyResult  EC2lType = 188
	C2lSocialBattlefieldWithdrawMate EC2lType = 189
	C2lSocialRegisterRanking         EC2lType = 190
	C2lSocialGetAdvRanking           EC2lType = 191
	C2lSocialGetAntRanking           EC2lType = 192
	C2lSocialGetDgMainRanking        EC2lType = 193
	C2lSocialGetGuildRaidUserRanking EC2lType = 194
	C2lSocialGetEventRanking         EC2lType = 195
	C2lSocialGetFestivalRanking      EC2lType = 196
	C2lSocialGetFestivalStageRanking EC2lType = 197
	C2lSocialGetArenaRanking         EC2lType = 198
	C2lSocialGuildApprove            EC2lType = 199
	C2lSocialGuildBulkBuy            EC2lType = 200
	C2lSocialGuildBulkGetCashback    EC2lType = 201
	C2lSocialGuildBulkNego           EC2lType = 202
	C2lSocialGuildChangeJoinPolicy   EC2lType = 203
	C2lSocialGuildChangeMaster       EC2lType = 204
	C2lSocialGuildChangeNotice       EC2lType = 205
	C2lSocialGuildChangeVice         EC2lType = 206
	C2lSocialGuildCreate             EC2lType = 207
	C2lSocialGuildDisband            EC2lType = 208
	C2lSocialGuildDonate             EC2lType = 209
	C2lSocialGuildGetContribs        EC2lType = 210
	C2lSocialGuildGetNotice          EC2lType = 211
	C2lSocialGuildJoin               EC2lType = 212
	C2lSocialGuildKick               EC2lType = 213
	C2lSocialGuildLeave              EC2lType = 214
	C2lSocialLookupGuild             EC2lType = 215
	C2lSocialGuildGetRanking         EC2lType = 216
	C2lSocialGuildGetMemberRanking   EC2lType = 217
	C2lSocialGuildRecommend          EC2lType = 218
	C2lSocialGuildRename             EC2lType = 219
	C2lSocialGuildChangeEmblem       EC2lType = 220
	C2lSocialGuildReject             EC2lType = 221
	C2lSocialGuildSearch             EC2lType = 222
	C2lSocialGuildStatus             EC2lType = 223
	C2lSocialFriendAccept            EC2lType = 224
	C2lSocialLookupPlayer            EC2lType = 225
	C2lSocialLookupPlayerByNickname  EC2lType = 226
	C2lSocialTranslateChat           EC2lType = 227
	C2lTalentCreate                  EC2lType = 228
	C2lTalentCreateAuto              EC2lType = 229
	C2lTalentCreateAutoSet           EC2lType = 230
	C2lTalentConfirm                 EC2lType = 231
	C2lTalentDarkLvUp                EC2lType = 232
	C2lTalentPresetNameSet           EC2lType = 233
	C2lTalentPresetNameUnset         EC2lType = 234
	C2lWeaponMasteryEnchant          EC2lType = 235
	C2lWeaponMasteryReset            EC2lType = 236
	C2lHeroMasekiAlchemyStartCreate  EC2lType = 237
	C2lHeroMasekiAlchemyFinishCreate EC2lType = 238
	C2lHeroMasekiAlchemyEnchant      EC2lType = 239
	C2lHeroLumiSetPresetName         EC2lType = 240
	C2lHeroLumiGazua                 EC2lType = 241
	C2lHeroLumiChangeLock            EC2lType = 242
	C2lHeroLumiGetLvReward           EC2lType = 243
	C2lHeroCollectionUnlock          EC2lType = 244
	C2lHeroCollectionEnchantStar     EC2lType = 245
	C2lHeroCollectionEnchantLv       EC2lType = 246
	C2lPvpArenaRegister              EC2lType = 247
	C2lPvpArenaHome                  EC2lType = 248
	C2lPvpArenaGetCandidates         EC2lType = 249
	C2lPvpArenaEnter                 EC2lType = 250
	C2lPvpArenaWin                   EC2lType = 251
	C2lPvpArenaLose                  EC2lType = 252
	C2lTrackAchievementReward        EC2lType = 253
	C2lTrackDayMissionGetClearReward EC2lType = 254
	C2lTrackEventGazua               EC2lType = 255
	C2lTrackEventSelectSummonItem    EC2lType = 256
	C2lTrackEventGetSummonAccReward  EC2lType = 257
	C2lTrackEventPassDeposit         EC2lType = 258
	C2lTrackFestivalReward           EC2lType = 259
	C2lTrackGuideQuestReward         EC2lType = 260
	C2lTrackHuntWantedQuestReward    EC2lType = 261
	C2lTrackPassGetAccReward         EC2lType = 262
	C2lTrackPassGetReward            EC2lType = 263
	C2lTrackPassRewardQuest          EC2lType = 264
	C2lTrackQuestReward              EC2lType = 265
	C2lTrackQuestGetAccReward        EC2lType = 266
	C2lTrackCouponRedeem             EC2lType = 267
	C2lTrackStatus                   EC2lType = 268
)

const C2lMax EC2lType = 269

var gC2lNames = [...]string{
	"EmailLoginAuto",
	"EmailLogin",
	"EmailLoginConfirm",
	"EmailLink",
	"EmailLinkConfirm",
	"AppleLogin",
	"AppleLoginAuto",
	"AppleLink",
	"AppleRelink",
	"AuthChangeServer",
	"AuthGetUsers",
	"GoogleLogin",
	"GoogleLoginAuto",
	"GoogleLink",
	"GoogleRelink",
	"DevLogin",
	"GuestLogin",
	"Verify",
	"Logout",
	"DeleteAccount",
	"Ping",
	"RegisterNickname",
	"ChangeNickname",
	"RegisterChat",
	"ChangeProfile",
	"GetServersForComeback",
	"ConfirmServerForComeback",
	"ServiceStatus",
	"CheatItem",
	"CheatNewUniqueItem",
	"CheatDelUniqueItem",
	"CheatNewSeasonPass",
	"CheatDarkLvUp",
	"CheatAdvGoTo",
	"CheatClearHunt",
	"CheatCompletePassQuest",
	"CheatCompleteQuest",
	"CheatFinishHunt",
	"CheatMail",
	"CheatGuideQuestGoTo",
	"CheatDayMissionOpenAll",
	"CheatServerAge",
	"CheatSetBoolVar",
	"CheatResetContent",
	"CheatRefreshContent",
	"CheatWasSetExp",
	"CheatWasSetPity",
	"CheatLumiSetExp",
	"CheatMaCompleteCreate",
	"CheatMaFinishCreate",
	"CheatMaEnchant",
	"CheatJobCompleteQuest",
	"CheatEventStepForward",
	"CheatMateAcademyLv",
	"AdvStatus",
	"AdvCreate",
	"AdvWin",
	"AdvLose",
	"AdvMoveTo",
	"AdvEncounterAreaBoss",
	"AdvChallengeAreaBoss",
	"AdvSummonAreaBoss",
	"AdvWinAreaBoss",
	"AdvLoseAreaBoss",
	"DgStatus",
	"DgStartTraining",
	"DgBoostTraining",
	"DgInstantFinishTraining",
	"DgFinishTraining",
	"DgEnterAnt",
	"DgEnterEvent",
	"DgGuildRaidStatus",
	"DgFetchGuildRaidClearRewards",
	"DgEnterGuildRaid",
	"DgEndGuildRaid",
	"DgEnterMain",
	"DgWinAnt",
	"DgWinEvent",
	"DgWinMain",
	"DgSweepAnt",
	"DgSweepEvent",
	"DgSweepMain",
	"DgLoseAnt",
	"DgLoseEvent",
	"DgLoseMain",
	"DgStartReyjaPlay",
	"DgEnterEventRaid",
	"DgEnterMainRaid",
	"DgEndEventRaid",
	"DgEndMainRaid",
	"DgEndReyjaPlay",
	"DgEndFreyja",
	"DgEstimateFreyjaRewards",
	"DgConfirmFreyjaRewards",
	"DgBuyFacility",
	"DgEnchantFacility",
	"DgEnchantShelter",
	"DgJoinAntCamping",
	"DgAntRewards",
	"DgEstimateAntCampingRewards",
	"DgConfirmAntCampingRewards",
	"DgMainConvertAdTicket",
	"EquipEnchant",
	"EquipEnchantWithCommon",
	"EquipMaxLvEnchant",
	"EquipRewards",
	"EquipSet",
	"EquipUnset",
	"HeroStatus",
	"ItemStatus",
	"ItemCombine",
	"ItemChangeLock",
	"ItemEnchantOpt",
	"ItemDpTransform",
	"ItemCancelDpTransform",
	"ItemUnbox",
	"MateStatus",
	"MateSetPresetName",
	"MateSetPresetFlag",
	"MateSetPresetSlots",
	"MateWearCos",
	"MateBuyCos",
	"MateSetSpCoolSec",
	"MateSetPlacement",
	"MateLearnSkill",
	"MateEnchantSkill",
	"MateResetSkill",
	"MateResetSkillAll",
	"MateSetSkillSlot",
	"MateUnsetSkillSlot",
	"MateEnchantGear",
	"MateResetGear",
	"MateResetGearAll",
	"MateEnchant",
	"MateEnchantMaxLv",
	"MateCommonLvUp",
	"MateDuelLvUp",
	"HuntStatus",
	"HuntCreate",
	"HuntChange",
	"HuntWin",
	"HuntLose",
	"HuntPause",
	"HuntResume",
	"HuntTrain",
	"MailStatus",
	"MailReceiveAllItems",
	"MailReceiveItems",
	"MailDelete",
	"SummonStatus",
	"SummonWasGazua",
	"SummonWasExchange",
	"SummonGlobalGazua",
	"SummonGlobalSelectSummonItem",
	"ShopHotDealOpen",
	"ShopDominoDealOpen",
	"ShopStatus",
	"ShopBuy",
	"CheckInStatus",
	"CheckInGetDailyReward",
	"CheckInGetOnlineReward",
	"CheckInGetOnlineAdReward",
	"CheckInGetOfflineAdReward",
	"CheckInSpinRoulette",
	"JobStatus",
	"JobRewardQuest",
	"JobPromote",
	"JobReset",
	"JobOpenAwak",
	"JobEnchantAwak",
	"JobExchangeAwak",
	"PresetSetCpSubType",
	"PresetSetCpContent",
	"PresetSetCpName",
	"PresetSetMasekiName",
	"PresetBindMaseki",
	"PresetUnbindMaseki",
	"PresetDecomposeMaseki",
	"SkillEnchant",
	"SkillMaxLvEnchant",
	"SkillSetPreset",
	"SkillSetPresetName",
	"SkillUnsetPresetName",
	"SkillRewards",
	"SocialBattlefieldGetHistory",
	"SocialBattlefieldStatus",
	"SocialBattlefieldZoneStatus",
	"SocialBattlefieldTryPlace",
	"SocialBattlefieldApplyResult",
	"SocialBattlefieldWithdrawMate",
	"SocialRegisterRanking",
	"SocialGetAdvRanking",
	"SocialGetAntRanking",
	"SocialGetDgMainRanking",
	"SocialGetGuildRaidUserRanking",
	"SocialGetEventRanking",
	"SocialGetFestivalRanking",
	"SocialGetFestivalStageRanking",
	"SocialGetArenaRanking",
	"SocialGuildApprove",
	"SocialGuildBulkBuy",
	"SocialGuildBulkGetCashback",
	"SocialGuildBulkNego",
	"SocialGuildChangeJoinPolicy",
	"SocialGuildChangeMaster",
	"SocialGuildChangeNotice",
	"SocialGuildChangeVice",
	"SocialGuildCreate",
	"SocialGuildDisband",
	"SocialGuildDonate",
	"SocialGuildGetContribs",
	"SocialGuildGetNotice",
	"SocialGuildJoin",
	"SocialGuildKick",
	"SocialGuildLeave",
	"SocialLookupGuild",
	"SocialGuildGetRanking",
	"SocialGuildGetMemberRanking",
	"SocialGuildRecommend",
	"SocialGuildRename",
	"SocialGuildChangeEmblem",
	"SocialGuildReject",
	"SocialGuildSearch",
	"SocialGuildStatus",
	"SocialFriendAccept",
	"SocialLookupPlayer",
	"SocialLookupPlayerByNickname",
	"SocialTranslateChat",
	"TalentCreate",
	"TalentCreateAuto",
	"TalentCreateAutoSet",
	"TalentConfirm",
	"TalentDarkLvUp",
	"TalentPresetNameSet",
	"TalentPresetNameUnset",
	"WeaponMasteryEnchant",
	"WeaponMasteryReset",
	"HeroMasekiAlchemyStartCreate",
	"HeroMasekiAlchemyFinishCreate",
	"HeroMasekiAlchemyEnchant",
	"HeroLumiSetPresetName",
	"HeroLumiGazua",
	"HeroLumiChangeLock",
	"HeroLumiGetLvReward",
	"HeroCollectionUnlock",
	"HeroCollectionEnchantStar",
	"HeroCollectionEnchantLv",
	"PvpArenaRegister",
	"PvpArenaHome",
	"PvpArenaGetCandidates",
	"PvpArenaEnter",
	"PvpArenaWin",
	"PvpArenaLose",
	"TrackAchievementReward",
	"TrackDayMissionGetClearReward",
	"TrackEventGazua",
	"TrackEventSelectSummonItem",
	"TrackEventGetSummonAccReward",
	"TrackEventPassDeposit",
	"TrackFestivalReward",
	"TrackGuideQuestReward",
	"TrackHuntWantedQuestReward",
	"TrackPassGetAccReward",
	"TrackPassGetReward",
	"TrackPassRewardQuest",
	"TrackQuestReward",
	"TrackQuestGetAccReward",
	"TrackCouponRedeem",
	"TrackStatus",
}

func (this EC2lType) String() string {
	if this >= 0 && this < C2lMax {
		return gC2lNames[this]
	}
	return "EC2lType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FEmailLoginAuto struct {
	AccessToken string
	Client      co.FLoginClient
}

func (this *FEmailLoginAuto) PacketType() EC2lType {
	return C2lEmailLoginAuto
}

type FEmailLogin struct {
	Email  string
	Client co.FLoginClient
}

func (this *FEmailLogin) PacketType() EC2lType {
	return C2lEmailLogin
}

type FEmailLoginConfirm struct {
	Email  string
	Code   string
	Client co.FLoginClient
}

func (this *FEmailLoginConfirm) PacketType() EC2lType {
	return C2lEmailLoginConfirm
}

type FEmailLink struct {
	Email string
	Lang  cms.EClientLanguage
}

func (this *FEmailLink) PacketType() EC2lType {
	return C2lEmailLink
}

type FEmailLinkConfirm struct {
	Email string
	Code  string
}

func (this *FEmailLinkConfirm) PacketType() EC2lType {
	return C2lEmailLinkConfirm
}

type FAppleLogin struct {
	IdToken    string
	Credential string
	Client     co.FLoginClient
}

func (this *FAppleLogin) PacketType() EC2lType {
	return C2lAppleLogin
}

type FAppleLoginAuto struct {
	AccessToken string
	Client      co.FLoginClient
}

func (this *FAppleLoginAuto) PacketType() EC2lType {
	return C2lAppleLoginAuto
}

type FAppleLink struct {
	IdToken string
}

func (this *FAppleLink) PacketType() EC2lType {
	return C2lAppleLink
}

type FAppleRelink struct {
	IdToken   string
	AccountId cms.FAccountId
}

func (this *FAppleRelink) PacketType() EC2lType {
	return C2lAppleRelink
}

type FAuthChangeServer struct {
	ServerId cms.FServerId
}

func (this *FAuthChangeServer) PacketType() EC2lType {
	return C2lAuthChangeServer
}

type FAuthGetUsers struct {
}

func (this *FAuthGetUsers) PacketType() EC2lType {
	return C2lAuthGetUsers
}

type FGoogleLogin struct {
	IdToken string
	Client  co.FLoginClient
}

func (this *FGoogleLogin) PacketType() EC2lType {
	return C2lGoogleLogin
}

type FGoogleLoginAuto struct {
	AccessToken string
	Client      co.FLoginClient
}

func (this *FGoogleLoginAuto) PacketType() EC2lType {
	return C2lGoogleLoginAuto
}

type FGoogleLink struct {
	IdToken string
}

func (this *FGoogleLink) PacketType() EC2lType {
	return C2lGoogleLink
}

type FGoogleRelink struct {
	IdToken   string
	AccountId cms.FAccountId
}

func (this *FGoogleRelink) PacketType() EC2lType {
	return C2lGoogleRelink
}

type FDevLogin struct {
	Account    string
	Password   string
	Credential string
	Client     co.FLoginClient
}

func (this *FDevLogin) PacketType() EC2lType {
	return C2lDevLogin
}

type FGuestLogin struct {
	Credential string
	Client     co.FLoginClient
}

func (this *FGuestLogin) PacketType() EC2lType {
	return C2lGuestLogin
}

type FVerify struct {
}

func (this *FVerify) PacketType() EC2lType {
	return C2lVerify
}

type FLogout struct {
}

func (this *FLogout) PacketType() EC2lType {
	return C2lLogout
}

type FDeleteAccount struct {
}

func (this *FDeleteAccount) PacketType() EC2lType {
	return C2lDeleteAccount
}

type FPing struct {
	CurrentUs cms.FI64Id
}

func (this *FPing) PacketType() EC2lType {
	return C2lPing
}

type FRegisterNickname struct {
	Nickname string
}

func (this *FRegisterNickname) PacketType() EC2lType {
	return C2lRegisterNickname
}

type FChangeNickname struct {
	Nickname string
}

func (this *FChangeNickname) PacketType() EC2lType {
	return C2lChangeNickname
}

type FRegisterChat struct {
}

func (this *FRegisterChat) PacketType() EC2lType {
	return C2lRegisterChat
}

type FChangeProfile struct {
}

func (this *FChangeProfile) PacketType() EC2lType {
	return C2lChangeProfile
}

type FGetServersForComeback struct {
}

func (this *FGetServersForComeback) PacketType() EC2lType {
	return C2lGetServersForComeback
}

type FConfirmServerForComeback struct {
	IsEventApplied bool
	ServerId       cms.FServerId
}

func (this *FConfirmServerForComeback) PacketType() EC2lType {
	return C2lConfirmServerForComeback
}

type FServiceStatus struct {
}

func (this *FServiceStatus) PacketType() EC2lType {
	return C2lServiceStatus
}

type FCheatItem struct {
	No     cms.FItemNo
	Amount cms.FI64Id
	Lv     int32
}

func (this *FCheatItem) PacketType() EC2lType {
	return C2lCheatItem
}

type FCheatNewUniqueItem struct {
	No cms.FItemNo
}

func (this *FCheatNewUniqueItem) PacketType() EC2lType {
	return C2lCheatNewUniqueItem
}

type FCheatDelUniqueItem struct {
	Id cms.FItemId
}

func (this *FCheatDelUniqueItem) PacketType() EC2lType {
	return C2lCheatDelUniqueItem
}

type FCheatNewSeasonPass struct {
}

func (this *FCheatNewSeasonPass) PacketType() EC2lType {
	return C2lCheatNewSeasonPass
}

type FCheatDarkLvUp struct {
	Lv int32
}

func (this *FCheatDarkLvUp) PacketType() EC2lType {
	return C2lCheatDarkLvUp
}

type FCheatAdvGoTo struct {
	Difficulty int32
	AreaSeq    int32
	StageSeq   int32
	AdvType    cms.EAdvType
}

func (this *FCheatAdvGoTo) PacketType() EC2lType {
	return C2lCheatAdvGoTo
}

type FCheatClearHunt struct {
}

func (this *FCheatClearHunt) PacketType() EC2lType {
	return C2lCheatClearHunt
}

type FCheatCompletePassQuest struct {
}

func (this *FCheatCompletePassQuest) PacketType() EC2lType {
	return C2lCheatCompletePassQuest
}

type FCheatCompleteQuest struct {
}

func (this *FCheatCompleteQuest) PacketType() EC2lType {
	return C2lCheatCompleteQuest
}

type FCheatFinishHunt struct {
}

func (this *FCheatFinishHunt) PacketType() EC2lType {
	return C2lCheatFinishHunt
}

type FCheatMail struct {
	MailNo  int32
	SendCnt int32
}

func (this *FCheatMail) PacketType() EC2lType {
	return C2lCheatMail
}

type FCheatGuideQuestGoTo struct {
}

func (this *FCheatGuideQuestGoTo) PacketType() EC2lType {
	return C2lCheatGuideQuestGoTo
}

type FCheatDayMissionOpenAll struct {
}

func (this *FCheatDayMissionOpenAll) PacketType() EC2lType {
	return C2lCheatDayMissionOpenAll
}

type FCheatServerAge struct {
	ServerId cms.FServerId
	Age      int32
	DelaySec int32
}

func (this *FCheatServerAge) PacketType() EC2lType {
	return C2lCheatServerAge
}

type FCheatSetBoolVar struct {
	Var string
	On  bool
}

func (this *FCheatSetBoolVar) PacketType() EC2lType {
	return C2lCheatSetBoolVar
}

type FCheatResetContent struct {
	Content cms.EResetContent
}

func (this *FCheatResetContent) PacketType() EC2lType {
	return C2lCheatResetContent
}

type FCheatRefreshContent struct {
	Content cms.EResetContent
}

func (this *FCheatRefreshContent) PacketType() EC2lType {
	return C2lCheatRefreshContent
}

type FCheatWasSetExp struct {
	Exp int32
}

func (this *FCheatWasSetExp) PacketType() EC2lType {
	return C2lCheatWasSetExp
}

type FCheatWasSetPity struct {
	PityLv    int32
	PityCount int32
}

func (this *FCheatWasSetPity) PacketType() EC2lType {
	return C2lCheatWasSetPity
}

type FCheatLumiSetExp struct {
	Exp int32
}

func (this *FCheatLumiSetExp) PacketType() EC2lType {
	return C2lCheatLumiSetExp
}

type FCheatMaCompleteCreate struct {
}

func (this *FCheatMaCompleteCreate) PacketType() EC2lType {
	return C2lCheatMaCompleteCreate
}

type FCheatMaFinishCreate struct {
}

func (this *FCheatMaFinishCreate) PacketType() EC2lType {
	return C2lCheatMaFinishCreate
}

type FCheatMaEnchant struct {
	Grade int32
	Lv    int32
	Step  int32
}

func (this *FCheatMaEnchant) PacketType() EC2lType {
	return C2lCheatMaEnchant
}

type FCheatJobCompleteQuest struct {
	Stance cms.EHeroStance
}

func (this *FCheatJobCompleteQuest) PacketType() EC2lType {
	return C2lCheatJobCompleteQuest
}

type FCheatEventStepForward struct {
	ToStep   cms.EEventStep
	DelaySec int32
}

func (this *FCheatEventStepForward) PacketType() EC2lType {
	return C2lCheatEventStepForward
}

type FCheatMateAcademyLv struct {
	Lv int32
}

func (this *FCheatMateAcademyLv) PacketType() EC2lType {
	return C2lCheatMateAcademyLv
}

type FAdvStatus struct {
}

func (this *FAdvStatus) PacketType() EC2lType {
	return C2lAdvStatus
}

type FAdvCreate struct {
	AdvType cms.EAdvType
}

func (this *FAdvCreate) PacketType() EC2lType {
	return C2lAdvCreate
}

type FAdvWin struct {
	AdvType         cms.EAdvType
	Stay            bool
	GirlCombatPower float64
	LordCombatPower float64
	RepeatArea      bool
}

func (this *FAdvWin) PacketType() EC2lType {
	return C2lAdvWin
}

type FAdvLose struct {
	AdvType         cms.EAdvType
	GirlCombatPower float64
	LordCombatPower float64
	RepeatArea      bool
}

func (this *FAdvLose) PacketType() EC2lType {
	return C2lAdvLose
}

type FAdvMoveTo struct {
	AdvType    cms.EAdvType
	Difficulty int32
	GoToLast   bool
}

func (this *FAdvMoveTo) PacketType() EC2lType {
	return C2lAdvMoveTo
}

type FAdvEncounterAreaBoss struct {
	AdvType cms.EAdvType
}

func (this *FAdvEncounterAreaBoss) PacketType() EC2lType {
	return C2lAdvEncounterAreaBoss
}

type FAdvChallengeAreaBoss struct {
	AdvType cms.EAdvType
}

func (this *FAdvChallengeAreaBoss) PacketType() EC2lType {
	return C2lAdvChallengeAreaBoss
}

type FAdvSummonAreaBoss struct {
	RepeatCount int32
	DropMult    int32
}

func (this *FAdvSummonAreaBoss) PacketType() EC2lType {
	return C2lAdvSummonAreaBoss
}

type FAdvWinAreaBoss struct {
	Stay bool
}

func (this *FAdvWinAreaBoss) PacketType() EC2lType {
	return C2lAdvWinAreaBoss
}

type FAdvLoseAreaBoss struct {
	IsCanceled bool
}

func (this *FAdvLoseAreaBoss) PacketType() EC2lType {
	return C2lAdvLoseAreaBoss
}

type FDgStatus struct {
}

func (this *FDgStatus) PacketType() EC2lType {
	return C2lDgStatus
}

type FDgStartTraining struct {
}

func (this *FDgStartTraining) PacketType() EC2lType {
	return C2lDgStartTraining
}

type FDgBoostTraining struct {
}

func (this *FDgBoostTraining) PacketType() EC2lType {
	return C2lDgBoostTraining
}

type FDgInstantFinishTraining struct {
}

func (this *FDgInstantFinishTraining) PacketType() EC2lType {
	return C2lDgInstantFinishTraining
}

type FDgFinishTraining struct {
}

func (this *FDgFinishTraining) PacketType() EC2lType {
	return C2lDgFinishTraining
}

type FDgEnterAnt struct {
}

func (this *FDgEnterAnt) PacketType() EC2lType {
	return C2lDgEnterAnt
}

type FDgEnterEvent struct {
	Step int32
}

func (this *FDgEnterEvent) PacketType() EC2lType {
	return C2lDgEnterEvent
}

type FDgGuildRaidStatus struct {
}

func (this *FDgGuildRaidStatus) PacketType() EC2lType {
	return C2lDgGuildRaidStatus
}

type FDgFetchGuildRaidClearRewards struct {
}

func (this *FDgFetchGuildRaidClearRewards) PacketType() EC2lType {
	return C2lDgFetchGuildRaidClearRewards
}

type FDgEnterGuildRaid struct {
	GuildId            cms.FGuildId
	WeeklyResetCounter int32
}

func (this *FDgEnterGuildRaid) PacketType() EC2lType {
	return C2lDgEnterGuildRaid
}

type FDgEndGuildRaid struct {
	GuildId            cms.FGuildId
	WeeklyResetCounter int32
	Damage             float64
	KilledByMe         bool
}

func (this *FDgEndGuildRaid) PacketType() EC2lType {
	return C2lDgEndGuildRaid
}

type FDgEnterMain struct {
	Step int32
}

func (this *FDgEnterMain) PacketType() EC2lType {
	return C2lDgEnterMain
}

type FDgWinAnt struct {
}

func (this *FDgWinAnt) PacketType() EC2lType {
	return C2lDgWinAnt
}

type FDgWinEvent struct {
}

func (this *FDgWinEvent) PacketType() EC2lType {
	return C2lDgWinEvent
}

type FDgWinMain struct {
}

func (this *FDgWinMain) PacketType() EC2lType {
	return C2lDgWinMain
}

type FDgSweepAnt struct {
}

func (this *FDgSweepAnt) PacketType() EC2lType {
	return C2lDgSweepAnt
}

type FDgSweepEvent struct {
	Step int32
}

func (this *FDgSweepEvent) PacketType() EC2lType {
	return C2lDgSweepEvent
}

type FDgSweepMain struct {
	Step int32
}

func (this *FDgSweepMain) PacketType() EC2lType {
	return C2lDgSweepMain
}

type FDgLoseAnt struct {
}

func (this *FDgLoseAnt) PacketType() EC2lType {
	return C2lDgLoseAnt
}

type FDgLoseEvent struct {
}

func (this *FDgLoseEvent) PacketType() EC2lType {
	return C2lDgLoseEvent
}

type FDgLoseMain struct {
}

func (this *FDgLoseMain) PacketType() EC2lType {
	return C2lDgLoseMain
}

type FDgStartReyjaPlay struct {
	StartedUs cms.FI64Id
}

func (this *FDgStartReyjaPlay) PacketType() EC2lType {
	return C2lDgStartReyjaPlay
}

type FDgEnterEventRaid struct {
}

func (this *FDgEnterEventRaid) PacketType() EC2lType {
	return C2lDgEnterEventRaid
}

type FDgEnterMainRaid struct {
}

func (this *FDgEnterMainRaid) PacketType() EC2lType {
	return C2lDgEnterMainRaid
}

type FDgEndEventRaid struct {
	BossLv int32
	Damage float64
}

func (this *FDgEndEventRaid) PacketType() EC2lType {
	return C2lDgEndEventRaid
}

type FDgEndMainRaid struct {
	BossLv int32
	Damage float64
}

func (this *FDgEndMainRaid) PacketType() EC2lType {
	return C2lDgEndMainRaid
}

type FDgEndReyjaPlay struct {
	RewardCount int32
}

func (this *FDgEndReyjaPlay) PacketType() EC2lType {
	return C2lDgEndReyjaPlay
}

type FDgEndFreyja struct {
	BossLv int32
	Damage float64
}

func (this *FDgEndFreyja) PacketType() EC2lType {
	return C2lDgEndFreyja
}

type FDgEstimateFreyjaRewards struct {
}

func (this *FDgEstimateFreyjaRewards) PacketType() EC2lType {
	return C2lDgEstimateFreyjaRewards
}

type FDgConfirmFreyjaRewards struct {
	ReceiveAll bool
}

func (this *FDgConfirmFreyjaRewards) PacketType() EC2lType {
	return C2lDgConfirmFreyjaRewards
}

type FDgBuyFacility struct {
}

func (this *FDgBuyFacility) PacketType() EC2lType {
	return C2lDgBuyFacility
}

type FDgEnchantFacility struct {
}

func (this *FDgEnchantFacility) PacketType() EC2lType {
	return C2lDgEnchantFacility
}

type FDgEnchantShelter struct {
}

func (this *FDgEnchantShelter) PacketType() EC2lType {
	return C2lDgEnchantShelter
}

type FDgJoinAntCamping struct {
	Slot int32
}

func (this *FDgJoinAntCamping) PacketType() EC2lType {
	return C2lDgJoinAntCamping
}

type FDgAntRewards struct {
	QuestState int32
}

func (this *FDgAntRewards) PacketType() EC2lType {
	return C2lDgAntRewards
}

type FDgEstimateAntCampingRewards struct {
	Slot int32
}

func (this *FDgEstimateAntCampingRewards) PacketType() EC2lType {
	return C2lDgEstimateAntCampingRewards
}

type FDgConfirmAntCampingRewards struct {
	Slots []int32
}

func (this *FDgConfirmAntCampingRewards) PacketType() EC2lType {
	return C2lDgConfirmAntCampingRewards
}

type FDgMainConvertAdTicket struct {
}

func (this *FDgMainConvertAdTicket) PacketType() EC2lType {
	return C2lDgMainConvertAdTicket
}

type FEquipEnchant struct {
	ItemIds []cms.FItemId
	TillEnd bool
}

func (this *FEquipEnchant) PacketType() EC2lType {
	return C2lEquipEnchant
}

type FEquipEnchantWithCommon struct {
	ItemId cms.FItemId
}

func (this *FEquipEnchantWithCommon) PacketType() EC2lType {
	return C2lEquipEnchantWithCommon
}

type FEquipMaxLvEnchant struct {
	ItemIds []cms.FItemId
	TillEnd bool
}

func (this *FEquipMaxLvEnchant) PacketType() EC2lType {
	return C2lEquipMaxLvEnchant
}

type FEquipRewards struct {
	ItemIds []cms.FItemId
}

func (this *FEquipRewards) PacketType() EC2lType {
	return C2lEquipRewards
}

type FEquipSet struct {
	SlotType cms.EEquipSlotType
}

func (this *FEquipSet) PacketType() EC2lType {
	return C2lEquipSet
}

type FEquipUnset struct {
	SlotType cms.EEquipSlotType
}

func (this *FEquipUnset) PacketType() EC2lType {
	return C2lEquipUnset
}

type FHeroStatus struct {
}

func (this *FHeroStatus) PacketType() EC2lType {
	return C2lHeroStatus
}

type FItemStatus struct {
}

func (this *FItemStatus) PacketType() EC2lType {
	return C2lItemStatus
}

type FItemCombine struct {
	Recipe int32
	TryCnt int32
}

func (this *FItemCombine) PacketType() EC2lType {
	return C2lItemCombine
}

type FItemChangeLock struct {
	ItemId   cms.FItemId
	ItemLock cms.EItemLock
	Locked   bool
}

func (this *FItemChangeLock) PacketType() EC2lType {
	return C2lItemChangeLock
}

type FItemEnchantOpt struct {
	ItemId cms.FItemId
}

func (this *FItemEnchantOpt) PacketType() EC2lType {
	return C2lItemEnchantOpt
}

type FItemDpTransform struct {
	ItemNo cms.FItemNo
}

func (this *FItemDpTransform) PacketType() EC2lType {
	return C2lItemDpTransform
}

type FItemCancelDpTransform struct {
	ItemNo cms.FItemNo
}

func (this *FItemCancelDpTransform) PacketType() EC2lType {
	return C2lItemCancelDpTransform
}

type FItemUnbox struct {
	FromItemNo cms.FItemNo
	FromAmount int32
	ToItemNo   cms.FItemNo
}

func (this *FItemUnbox) PacketType() EC2lType {
	return C2lItemUnbox
}

type FMateStatus struct {
}

func (this *FMateStatus) PacketType() EC2lType {
	return C2lMateStatus
}

type FMateSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FMateSetPresetName) PacketType() EC2lType {
	return C2lMateSetPresetName
}

type FMateSetPresetFlag struct {
	Preset int32
	Flag   int8
}

func (this *FMateSetPresetFlag) PacketType() EC2lType {
	return C2lMateSetPresetFlag
}

type FMateSetPresetSlots struct {
	Preset int32
}

func (this *FMateSetPresetSlots) PacketType() EC2lType {
	return C2lMateSetPresetSlots
}

type FMateWearCos struct {
}

func (this *FMateWearCos) PacketType() EC2lType {
	return C2lMateWearCos
}

type FMateBuyCos struct {
}

func (this *FMateBuyCos) PacketType() EC2lType {
	return C2lMateBuyCos
}

type FMateSetSpCoolSec struct {
	SpCoolSec int32
}

func (this *FMateSetSpCoolSec) PacketType() EC2lType {
	return C2lMateSetSpCoolSec
}

type FMateSetPlacement struct {
	Placement int32
}

func (this *FMateSetPlacement) PacketType() EC2lType {
	return C2lMateSetPlacement
}

type FMateLearnSkill struct {
}

func (this *FMateLearnSkill) PacketType() EC2lType {
	return C2lMateLearnSkill
}

type FMateEnchantSkill struct {
	ItemId cms.FItemId
}

func (this *FMateEnchantSkill) PacketType() EC2lType {
	return C2lMateEnchantSkill
}

type FMateResetSkill struct {
	ItemId cms.FItemId
}

func (this *FMateResetSkill) PacketType() EC2lType {
	return C2lMateResetSkill
}

type FMateResetSkillAll struct {
}

func (this *FMateResetSkillAll) PacketType() EC2lType {
	return C2lMateResetSkillAll
}

type FMateSetSkillSlot struct {
	Slot int32
}

func (this *FMateSetSkillSlot) PacketType() EC2lType {
	return C2lMateSetSkillSlot
}

type FMateUnsetSkillSlot struct {
	Slot int32
}

func (this *FMateUnsetSkillSlot) PacketType() EC2lType {
	return C2lMateUnsetSkillSlot
}

type FMateEnchantGear struct {
	SlotType cms.EMateGearSlotType
	TillEnd  bool
}

func (this *FMateEnchantGear) PacketType() EC2lType {
	return C2lMateEnchantGear
}

type FMateResetGear struct {
	SlotType cms.EMateGearSlotType
}

func (this *FMateResetGear) PacketType() EC2lType {
	return C2lMateResetGear
}

type FMateResetGearAll struct {
}

func (this *FMateResetGearAll) PacketType() EC2lType {
	return C2lMateResetGearAll
}

type FMateEnchant struct {
	UseCommonItem bool
}

func (this *FMateEnchant) PacketType() EC2lType {
	return C2lMateEnchant
}

type FMateEnchantMaxLv struct {
}

func (this *FMateEnchantMaxLv) PacketType() EC2lType {
	return C2lMateEnchantMaxLv
}

type FMateCommonLvUp struct {
	TillEnd bool
}

func (this *FMateCommonLvUp) PacketType() EC2lType {
	return C2lMateCommonLvUp
}

type FMateDuelLvUp struct {
	TillEnd bool
}

func (this *FMateDuelLvUp) PacketType() EC2lType {
	return C2lMateDuelLvUp
}

type FHuntStatus struct {
}

func (this *FHuntStatus) PacketType() EC2lType {
	return C2lHuntStatus
}

type FHuntCreate struct {
}

func (this *FHuntCreate) PacketType() EC2lType {
	return C2lHuntCreate
}

type FHuntChange struct {
}

func (this *FHuntChange) PacketType() EC2lType {
	return C2lHuntChange
}

type FHuntWin struct {
	Finish          bool
	GirlCombatPower float64
	LordCombatPower float64
}

func (this *FHuntWin) PacketType() EC2lType {
	return C2lHuntWin
}

type FHuntLose struct {
	Finish          bool
	GirlCombatPower float64
	LordCombatPower float64
}

func (this *FHuntLose) PacketType() EC2lType {
	return C2lHuntLose
}

type FHuntPause struct {
}

func (this *FHuntPause) PacketType() EC2lType {
	return C2lHuntPause
}

type FHuntResume struct {
}

func (this *FHuntResume) PacketType() EC2lType {
	return C2lHuntResume
}

type FHuntTrain struct {
}

func (this *FHuntTrain) PacketType() EC2lType {
	return C2lHuntTrain
}

type FMailStatus struct {
}

func (this *FMailStatus) PacketType() EC2lType {
	return C2lMailStatus
}

type FMailReceiveAllItems struct {
}

func (this *FMailReceiveAllItems) PacketType() EC2lType {
	return C2lMailReceiveAllItems
}

type FMailReceiveItems struct {
	MailId cms.FMailId
}

func (this *FMailReceiveItems) PacketType() EC2lType {
	return C2lMailReceiveItems
}

type FMailDelete struct {
}

func (this *FMailDelete) PacketType() EC2lType {
	return C2lMailDelete
}

type FSummonStatus struct {
}

func (this *FSummonStatus) PacketType() EC2lType {
	return C2lSummonStatus
}

type FSummonWasGazua struct {
	ResetCounter int32
	BtnCount     int32
	CostAmount   int32
	CostAmount2  int32
}

func (this *FSummonWasGazua) PacketType() EC2lType {
	return C2lSummonWasGazua
}

type FSummonWasExchange struct {
	ResetCounter int32
	From         co.FStackDropItem
	To           co.FStackDropItem
}

func (this *FSummonWasExchange) PacketType() EC2lType {
	return C2lSummonWasExchange
}

type FSummonGlobalGazua struct {
	CostItemNo cms.FItemNo
	CostAmount int32
}

func (this *FSummonGlobalGazua) PacketType() EC2lType {
	return C2lSummonGlobalGazua
}

type FSummonGlobalSelectSummonItem struct {
}

func (this *FSummonGlobalSelectSummonItem) PacketType() EC2lType {
	return C2lSummonGlobalSelectSummonItem
}

type FShopHotDealOpen struct {
}

func (this *FShopHotDealOpen) PacketType() EC2lType {
	return C2lShopHotDealOpen
}

type FShopDominoDealOpen struct {
}

func (this *FShopDominoDealOpen) PacketType() EC2lType {
	return C2lShopDominoDealOpen
}

type FShopStatus struct {
	IapPurchaseInfos []co.FIapPurchaseInfo
}

func (this *FShopStatus) PacketType() EC2lType {
	return C2lShopStatus
}

type FShopBuy struct {
	ResetCounter int32
	FromBuyCount int32
	ToBuyCount   int32
	IapReceipt   co.FIapReceipt
	UseDiamond   bool
}

func (this *FShopBuy) PacketType() EC2lType {
	return C2lShopBuy
}

type FCheckInStatus struct {
}

func (this *FCheckInStatus) PacketType() EC2lType {
	return C2lCheckInStatus
}

type FCheckInGetDailyReward struct {
	ResetCounter int32
}

func (this *FCheckInGetDailyReward) PacketType() EC2lType {
	return C2lCheckInGetDailyReward
}

type FCheckInGetOnlineReward struct {
}

func (this *FCheckInGetOnlineReward) PacketType() EC2lType {
	return C2lCheckInGetOnlineReward
}

type FCheckInGetOnlineAdReward struct {
}

func (this *FCheckInGetOnlineAdReward) PacketType() EC2lType {
	return C2lCheckInGetOnlineAdReward
}

type FCheckInGetOfflineAdReward struct {
}

func (this *FCheckInGetOfflineAdReward) PacketType() EC2lType {
	return C2lCheckInGetOfflineAdReward
}

type FCheckInSpinRoulette struct {
}

func (this *FCheckInSpinRoulette) PacketType() EC2lType {
	return C2lCheckInSpinRoulette
}

type FJobStatus struct {
}

func (this *FJobStatus) PacketType() EC2lType {
	return C2lJobStatus
}

type FJobRewardQuest struct {
}

func (this *FJobRewardQuest) PacketType() EC2lType {
	return C2lJobRewardQuest
}

type FJobPromote struct {
	Stance cms.EHeroStance
}

func (this *FJobPromote) PacketType() EC2lType {
	return C2lJobPromote
}

type FJobReset struct {
	Stance cms.EHeroStance
}

func (this *FJobReset) PacketType() EC2lType {
	return C2lJobReset
}

type FJobOpenAwak struct {
}

func (this *FJobOpenAwak) PacketType() EC2lType {
	return C2lJobOpenAwak
}

type FJobEnchantAwak struct {
}

func (this *FJobEnchantAwak) PacketType() EC2lType {
	return C2lJobEnchantAwak
}

type FJobExchangeAwak struct {
	From co.FStackDropItem
	To   co.FStackDropItem
}

func (this *FJobExchangeAwak) PacketType() EC2lType {
	return C2lJobExchangeAwak
}

type FPresetSetCpSubType struct {
	Sub co.FCpSub
}

func (this *FPresetSetCpSubType) PacketType() EC2lType {
	return C2lPresetSetCpSubType
}

type FPresetSetCpContent struct {
	Content co.FCpContent
}

func (this *FPresetSetCpContent) PacketType() EC2lType {
	return C2lPresetSetCpContent
}

type FPresetSetCpName struct {
	Preset int32
	Name   string
}

func (this *FPresetSetCpName) PacketType() EC2lType {
	return C2lPresetSetCpName
}

type FPresetSetMasekiName struct {
	Preset int32
	Name   string
}

func (this *FPresetSetMasekiName) PacketType() EC2lType {
	return C2lPresetSetMasekiName
}

type FPresetBindMaseki struct {
	Preset    int32
	SlotIndex int32
	ItemId    cms.FItemId
}

func (this *FPresetBindMaseki) PacketType() EC2lType {
	return C2lPresetBindMaseki
}

type FPresetUnbindMaseki struct {
	Preset    int32
	SlotIndex int32
}

func (this *FPresetUnbindMaseki) PacketType() EC2lType {
	return C2lPresetUnbindMaseki
}

type FPresetDecomposeMaseki struct {
	ItemIds []cms.FItemId
}

func (this *FPresetDecomposeMaseki) PacketType() EC2lType {
	return C2lPresetDecomposeMaseki
}

type FSkillEnchant struct {
	ItemIds []cms.FItemId
	TillEnd bool
}

func (this *FSkillEnchant) PacketType() EC2lType {
	return C2lSkillEnchant
}

type FSkillMaxLvEnchant struct {
	ItemIds []cms.FItemId
	TillEnd bool
}

func (this *FSkillMaxLvEnchant) PacketType() EC2lType {
	return C2lSkillMaxLvEnchant
}

type FSkillSetPreset struct {
}

func (this *FSkillSetPreset) PacketType() EC2lType {
	return C2lSkillSetPreset
}

type FSkillSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FSkillSetPresetName) PacketType() EC2lType {
	return C2lSkillSetPresetName
}

type FSkillUnsetPresetName struct {
	Preset int32
}

func (this *FSkillUnsetPresetName) PacketType() EC2lType {
	return C2lSkillUnsetPresetName
}

type FSkillRewards struct {
	ItemIds []cms.FItemId
}

func (this *FSkillRewards) PacketType() EC2lType {
	return C2lSkillRewards
}

type FSocialBattlefieldGetHistory struct {
}

func (this *FSocialBattlefieldGetHistory) PacketType() EC2lType {
	return C2lSocialBattlefieldGetHistory
}

type FSocialBattlefieldStatus struct {
}

func (this *FSocialBattlefieldStatus) PacketType() EC2lType {
	return C2lSocialBattlefieldStatus
}

type FSocialBattlefieldZoneStatus struct {
}

func (this *FSocialBattlefieldZoneStatus) PacketType() EC2lType {
	return C2lSocialBattlefieldZoneStatus
}

type FSocialBattlefieldTryPlace struct {
	SpotIndex      int32
	DefenderUserId cms.FUserId
}

func (this *FSocialBattlefieldTryPlace) PacketType() EC2lType {
	return C2lSocialBattlefieldTryPlace
}

type FSocialBattlefieldApplyResult struct {
	SpotIndex int32
	Win       bool
}

func (this *FSocialBattlefieldApplyResult) PacketType() EC2lType {
	return C2lSocialBattlefieldApplyResult
}

type FSocialBattlefieldWithdrawMate struct {
}

func (this *FSocialBattlefieldWithdrawMate) PacketType() EC2lType {
	return C2lSocialBattlefieldWithdrawMate
}

type FSocialRegisterRanking struct {
}

func (this *FSocialRegisterRanking) PacketType() EC2lType {
	return C2lSocialRegisterRanking
}

type FSocialGetAdvRanking struct {
	AdvType cms.EAdvType
}

func (this *FSocialGetAdvRanking) PacketType() EC2lType {
	return C2lSocialGetAdvRanking
}

type FSocialGetAntRanking struct {
}

func (this *FSocialGetAntRanking) PacketType() EC2lType {
	return C2lSocialGetAntRanking
}

type FSocialGetDgMainRanking struct {
}

func (this *FSocialGetDgMainRanking) PacketType() EC2lType {
	return C2lSocialGetDgMainRanking
}

type FSocialGetGuildRaidUserRanking struct {
}

func (this *FSocialGetGuildRaidUserRanking) PacketType() EC2lType {
	return C2lSocialGetGuildRaidUserRanking
}

type FSocialGetEventRanking struct {
}

func (this *FSocialGetEventRanking) PacketType() EC2lType {
	return C2lSocialGetEventRanking
}

type FSocialGetFestivalRanking struct {
	RankingType cms.ERankingType
}

func (this *FSocialGetFestivalRanking) PacketType() EC2lType {
	return C2lSocialGetFestivalRanking
}

type FSocialGetFestivalStageRanking struct {
}

func (this *FSocialGetFestivalStageRanking) PacketType() EC2lType {
	return C2lSocialGetFestivalStageRanking
}

type FSocialGetArenaRanking struct {
	RankingType cms.ERankingType
}

func (this *FSocialGetArenaRanking) PacketType() EC2lType {
	return C2lSocialGetArenaRanking
}

type FSocialGuildApprove struct {
	GuildId cms.FGuildId
	UserId  cms.FUserId
}

func (this *FSocialGuildApprove) PacketType() EC2lType {
	return C2lSocialGuildApprove
}

type FSocialGuildBulkBuy struct {
}

func (this *FSocialGuildBulkBuy) PacketType() EC2lType {
	return C2lSocialGuildBulkBuy
}

type FSocialGuildBulkGetCashback struct {
}

func (this *FSocialGuildBulkGetCashback) PacketType() EC2lType {
	return C2lSocialGuildBulkGetCashback
}

type FSocialGuildBulkNego struct {
}

func (this *FSocialGuildBulkNego) PacketType() EC2lType {
	return C2lSocialGuildBulkNego
}

type FSocialGuildChangeJoinPolicy struct {
	GuildId    cms.FGuildId
	JoinPolicy cms.EGuildJoinPolicy
}

func (this *FSocialGuildChangeJoinPolicy) PacketType() EC2lType {
	return C2lSocialGuildChangeJoinPolicy
}

type FSocialGuildChangeMaster struct {
	GuildId cms.FGuildId
	UserId  cms.FUserId
}

func (this *FSocialGuildChangeMaster) PacketType() EC2lType {
	return C2lSocialGuildChangeMaster
}

type FSocialGuildChangeNotice struct {
	GuildId cms.FGuildId
	Notice  string
}

func (this *FSocialGuildChangeNotice) PacketType() EC2lType {
	return C2lSocialGuildChangeNotice
}

type FSocialGuildChangeVice struct {
	GuildId      cms.FGuildId
	AddUserId    cms.FUserId
	RemoveUserId cms.FUserId
}

func (this *FSocialGuildChangeVice) PacketType() EC2lType {
	return C2lSocialGuildChangeVice
}

type FSocialGuildCreate struct {
	GuildName  string
	JoinPolicy cms.EGuildJoinPolicy
}

func (this *FSocialGuildCreate) PacketType() EC2lType {
	return C2lSocialGuildCreate
}

type FSocialGuildDisband struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildDisband) PacketType() EC2lType {
	return C2lSocialGuildDisband
}

type FSocialGuildDonate struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildDonate) PacketType() EC2lType {
	return C2lSocialGuildDonate
}

type FSocialGuildGetContribs struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildGetContribs) PacketType() EC2lType {
	return C2lSocialGuildGetContribs
}

type FSocialGuildGetNotice struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildGetNotice) PacketType() EC2lType {
	return C2lSocialGuildGetNotice
}

type FSocialGuildJoin struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildJoin) PacketType() EC2lType {
	return C2lSocialGuildJoin
}

type FSocialGuildKick struct {
	GuildId cms.FGuildId
	UserId  cms.FUserId
}

func (this *FSocialGuildKick) PacketType() EC2lType {
	return C2lSocialGuildKick
}

type FSocialGuildLeave struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildLeave) PacketType() EC2lType {
	return C2lSocialGuildLeave
}

type FSocialLookupGuild struct {
	GuildId cms.FGuildId
}

func (this *FSocialLookupGuild) PacketType() EC2lType {
	return C2lSocialLookupGuild
}

type FSocialGuildGetRanking struct {
}

func (this *FSocialGuildGetRanking) PacketType() EC2lType {
	return C2lSocialGuildGetRanking
}

type FSocialGuildGetMemberRanking struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildGetMemberRanking) PacketType() EC2lType {
	return C2lSocialGuildGetMemberRanking
}

type FSocialGuildRecommend struct {
}

func (this *FSocialGuildRecommend) PacketType() EC2lType {
	return C2lSocialGuildRecommend
}

type FSocialGuildRename struct {
	GuildId cms.FGuildId
	Name    string
}

func (this *FSocialGuildRename) PacketType() EC2lType {
	return C2lSocialGuildRename
}

type FSocialGuildChangeEmblem struct {
	GuildId cms.FGuildId
}

func (this *FSocialGuildChangeEmblem) PacketType() EC2lType {
	return C2lSocialGuildChangeEmblem
}

type FSocialGuildReject struct {
	GuildId cms.FGuildId
	UserId  cms.FUserId
}

func (this *FSocialGuildReject) PacketType() EC2lType {
	return C2lSocialGuildReject
}

type FSocialGuildSearch struct {
	Text string
}

func (this *FSocialGuildSearch) PacketType() EC2lType {
	return C2lSocialGuildSearch
}

type FSocialGuildStatus struct {
}

func (this *FSocialGuildStatus) PacketType() EC2lType {
	return C2lSocialGuildStatus
}

type FSocialFriendAccept struct {
	InvitorUserId cms.FUserId
}

func (this *FSocialFriendAccept) PacketType() EC2lType {
	return C2lSocialFriendAccept
}

type FSocialLookupPlayer struct {
	UserId cms.FUserId
}

func (this *FSocialLookupPlayer) PacketType() EC2lType {
	return C2lSocialLookupPlayer
}

type FSocialLookupPlayerByNickname struct {
	Nickname string
}

func (this *FSocialLookupPlayerByNickname) PacketType() EC2lType {
	return C2lSocialLookupPlayerByNickname
}

type FSocialTranslateChat struct {
	ClientKey  string
	Message    string
	TargetLang cms.EClientLanguage
}

func (this *FSocialTranslateChat) PacketType() EC2lType {
	return C2lSocialTranslateChat
}

type FTalentCreate struct {
}

func (this *FTalentCreate) PacketType() EC2lType {
	return C2lTalentCreate
}

type FTalentCreateAuto struct {
	Stance cms.EHeroStance
}

func (this *FTalentCreateAuto) PacketType() EC2lType {
	return C2lTalentCreateAuto
}

type FTalentCreateAutoSet struct {
	Grade    cms.ETalentGradeType
	Batch    int32
	Property co.FTalentAutoCfgProperty
}

func (this *FTalentCreateAutoSet) PacketType() EC2lType {
	return C2lTalentCreateAutoSet
}

type FTalentConfirm struct {
	Stance cms.EHeroStance
	Accept cms.ETalentConfirmType
}

func (this *FTalentConfirm) PacketType() EC2lType {
	return C2lTalentConfirm
}

type FTalentDarkLvUp struct {
}

func (this *FTalentDarkLvUp) PacketType() EC2lType {
	return C2lTalentDarkLvUp
}

type FTalentPresetNameSet struct {
	Preset int32
	Name   string
}

func (this *FTalentPresetNameSet) PacketType() EC2lType {
	return C2lTalentPresetNameSet
}

type FTalentPresetNameUnset struct {
	Preset int32
}

func (this *FTalentPresetNameUnset) PacketType() EC2lType {
	return C2lTalentPresetNameUnset
}

type FWeaponMasteryEnchant struct {
	MasteryType cms.EWeaponMasteryType
	MasterySlot int32
	ItemAmount  int32
}

func (this *FWeaponMasteryEnchant) PacketType() EC2lType {
	return C2lWeaponMasteryEnchant
}

type FWeaponMasteryReset struct {
	MasteryType cms.EWeaponMasteryType
}

func (this *FWeaponMasteryReset) PacketType() EC2lType {
	return C2lWeaponMasteryReset
}

type FHeroMasekiAlchemyStartCreate struct {
}

func (this *FHeroMasekiAlchemyStartCreate) PacketType() EC2lType {
	return C2lHeroMasekiAlchemyStartCreate
}

type FHeroMasekiAlchemyFinishCreate struct {
}

func (this *FHeroMasekiAlchemyFinishCreate) PacketType() EC2lType {
	return C2lHeroMasekiAlchemyFinishCreate
}

type FHeroMasekiAlchemyEnchant struct {
	CurGrade int32
	CurLv    int32
	CurStep  int32
}

func (this *FHeroMasekiAlchemyEnchant) PacketType() EC2lType {
	return C2lHeroMasekiAlchemyEnchant
}

type FHeroLumiSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FHeroLumiSetPresetName) PacketType() EC2lType {
	return C2lHeroLumiSetPresetName
}

type FHeroLumiGazua struct {
	Preset           int32
	NumUnlockedSlots int32
}

func (this *FHeroLumiGazua) PacketType() EC2lType {
	return C2lHeroLumiGazua
}

type FHeroLumiChangeLock struct {
	Preset    int32
	SlotIndex int32
	Locked    bool
}

func (this *FHeroLumiChangeLock) PacketType() EC2lType {
	return C2lHeroLumiChangeLock
}

type FHeroLumiGetLvReward struct {
	LvToReward int32
}

func (this *FHeroLumiGetLvReward) PacketType() EC2lType {
	return C2lHeroLumiGetLvReward
}

type FHeroCollectionUnlock struct {
}

func (this *FHeroCollectionUnlock) PacketType() EC2lType {
	return C2lHeroCollectionUnlock
}

type FHeroCollectionEnchantStar struct {
}

func (this *FHeroCollectionEnchantStar) PacketType() EC2lType {
	return C2lHeroCollectionEnchantStar
}

type FHeroCollectionEnchantLv struct {
}

func (this *FHeroCollectionEnchantLv) PacketType() EC2lType {
	return C2lHeroCollectionEnchantLv
}

type FPvpArenaRegister struct {
	GirlCombatPower float64
	LordCombatPower float64
}

func (this *FPvpArenaRegister) PacketType() EC2lType {
	return C2lPvpArenaRegister
}

type FPvpArenaHome struct {
	GirlCombatPower float64
	LordCombatPower float64
}

func (this *FPvpArenaHome) PacketType() EC2lType {
	return C2lPvpArenaHome
}

type FPvpArenaGetCandidates struct {
}

func (this *FPvpArenaGetCandidates) PacketType() EC2lType {
	return C2lPvpArenaGetCandidates
}

type FPvpArenaEnter struct {
	UserId    cms.FUserId
	IsRevenge bool
}

func (this *FPvpArenaEnter) PacketType() EC2lType {
	return C2lPvpArenaEnter
}

type FPvpArenaWin struct {
	UserId cms.FUserId
}

func (this *FPvpArenaWin) PacketType() EC2lType {
	return C2lPvpArenaWin
}

type FPvpArenaLose struct {
	UserId cms.FUserId
}

func (this *FPvpArenaLose) PacketType() EC2lType {
	return C2lPvpArenaLose
}

type FTrackAchievementReward struct {
}

func (this *FTrackAchievementReward) PacketType() EC2lType {
	return C2lTrackAchievementReward
}

type FTrackDayMissionGetClearReward struct {
}

func (this *FTrackDayMissionGetClearReward) PacketType() EC2lType {
	return C2lTrackDayMissionGetClearReward
}

type FTrackEventGazua struct {
	CostItemNo cms.FItemNo
	CostAmount int32
}

func (this *FTrackEventGazua) PacketType() EC2lType {
	return C2lTrackEventGazua
}

type FTrackEventSelectSummonItem struct {
}

func (this *FTrackEventSelectSummonItem) PacketType() EC2lType {
	return C2lTrackEventSelectSummonItem
}

type FTrackEventGetSummonAccReward struct {
}

func (this *FTrackEventGetSummonAccReward) PacketType() EC2lType {
	return C2lTrackEventGetSummonAccReward
}

type FTrackEventPassDeposit struct {
	Amount int32
}

func (this *FTrackEventPassDeposit) PacketType() EC2lType {
	return C2lTrackEventPassDeposit
}

type FTrackFestivalReward struct {
	Step int32
}

func (this *FTrackFestivalReward) PacketType() EC2lType {
	return C2lTrackFestivalReward
}

type FTrackGuideQuestReward struct {
}

func (this *FTrackGuideQuestReward) PacketType() EC2lType {
	return C2lTrackGuideQuestReward
}

type FTrackHuntWantedQuestReward struct {
}

func (this *FTrackHuntWantedQuestReward) PacketType() EC2lType {
	return C2lTrackHuntWantedQuestReward
}

type FTrackPassGetAccReward struct {
}

func (this *FTrackPassGetAccReward) PacketType() EC2lType {
	return C2lTrackPassGetAccReward
}

type FTrackPassGetReward struct {
}

func (this *FTrackPassGetReward) PacketType() EC2lType {
	return C2lTrackPassGetReward
}

type FTrackPassRewardQuest struct {
}

func (this *FTrackPassRewardQuest) PacketType() EC2lType {
	return C2lTrackPassRewardQuest
}

type FTrackQuestReward struct {
}

func (this *FTrackQuestReward) PacketType() EC2lType {
	return C2lTrackQuestReward
}

type FTrackQuestGetAccReward struct {
}

func (this *FTrackQuestGetAccReward) PacketType() EC2lType {
	return C2lTrackQuestGetAccReward
}

type FTrackCouponRedeem struct {
	RedeemCode string
}

func (this *FTrackCouponRedeem) PacketType() EC2lType {
	return C2lTrackCouponRedeem
}

type FTrackStatus struct {
}

func (this *FTrackStatus) PacketType() EC2lType {
	return C2lTrackStatus
}
