package l2c

import (
	"fs1/cms"
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 4

type IPacket interface {
	PacketType() EL2cType
}

type EL2cType int32

const (
	L2cEmailLogin                    EL2cType = 0
	L2cEmailLink                     EL2cType = 1
	L2cEmailLinkConfirm              EL2cType = 2
	L2cLogin                         EL2cType = 3
	L2cAppleLink                     EL2cType = 4
	L2cAppleRelink                   EL2cType = 5
	L2cAuthChangeServer              EL2cType = 6
	L2cAuthGetUsers                  EL2cType = 7
	L2cGoogleLink                    EL2cType = 8
	L2cGoogleRelink                  EL2cType = 9
	L2cVerify                        EL2cType = 10
	L2cLogout                        EL2cType = 11
	L2cDeleteAccount                 EL2cType = 12
	L2cPong                          EL2cType = 13
	L2cRegisterNickname              EL2cType = 14
	L2cChangeNickname                EL2cType = 15
	L2cRegisterChat                  EL2cType = 16
	L2cChangeProfile                 EL2cType = 17
	L2cGetServersForComeback         EL2cType = 18
	L2cConfirmServerForComeback      EL2cType = 19
	L2cServiceStatus                 EL2cType = 20
	L2cCheatCompletePassQuest        EL2cType = 21
	L2cCheatCompleteQuest            EL2cType = 22
	L2cCheatItem                     EL2cType = 23
	L2cCheatNewUniqueItem            EL2cType = 24
	L2cCheatDelUniqueItem            EL2cType = 25
	L2cCheatNewSeasonPass            EL2cType = 26
	L2cCheatDarkLvUp                 EL2cType = 27
	L2cCheatGuideQuestGoTo           EL2cType = 28
	L2cCheatDayMissionOpenAll        EL2cType = 29
	L2cCheatServerAge                EL2cType = 30
	L2cCheatSet                      EL2cType = 31
	L2cCheatWasSet                   EL2cType = 32
	L2cCheatLumiSetExp               EL2cType = 33
	L2cCheatMaCompleteCreate         EL2cType = 34
	L2cCheatMaFinishCreate           EL2cType = 35
	L2cCheatMaEnchant                EL2cType = 36
	L2cCheatJobCompleteQuest         EL2cType = 37
	L2cCheatEventStepForward         EL2cType = 38
	L2cCheatMateAcademyLv            EL2cType = 39
	L2cAdvStatus                     EL2cType = 40
	L2cAdvCreate                     EL2cType = 41
	L2cAdvWin                        EL2cType = 42
	L2cAdvLose                       EL2cType = 43
	L2cAdvMoveTo                     EL2cType = 44
	L2cAdvEncounterAreaBoss          EL2cType = 45
	L2cAdvChallengeAreaBoss          EL2cType = 46
	L2cAdvSummonAreaBoss             EL2cType = 47
	L2cAdvWinAreaBoss                EL2cType = 48
	L2cAdvLoseAreaBoss               EL2cType = 49
	L2cDgBuyFacility                 EL2cType = 50
	L2cDgEnchantFacility             EL2cType = 51
	L2cDgEnchantShelter              EL2cType = 52
	L2cDgJoinAntCamping              EL2cType = 53
	L2cDgAntRewards                  EL2cType = 54
	L2cDgEstimateAntCampingRewards   EL2cType = 55
	L2cDgConfirmAntCampingRewards    EL2cType = 56
	L2cDgStatus                      EL2cType = 57
	L2cDgEnterAnt                    EL2cType = 58
	L2cDgEnterEvent                  EL2cType = 59
	L2cDgGuildRaidStatus             EL2cType = 60
	L2cDgFetchGuildRaidClearRewards  EL2cType = 61
	L2cDgEnterGuildRaid              EL2cType = 62
	L2cDgEndGuildRaid                EL2cType = 63
	L2cDgEnterMain                   EL2cType = 64
	L2cDgStartTraining               EL2cType = 65
	L2cDgBoostTraining               EL2cType = 66
	L2cDgInstantFinishTraining       EL2cType = 67
	L2cDgFinishTraining              EL2cType = 68
	L2cDgWinAnt                      EL2cType = 69
	L2cDgWinEvent                    EL2cType = 70
	L2cDgWinMain                     EL2cType = 71
	L2cDgSweepAnt                    EL2cType = 72
	L2cDgSweepEvent                  EL2cType = 73
	L2cDgSweepMain                   EL2cType = 74
	L2cDgLoseAnt                     EL2cType = 75
	L2cDgLoseEvent                   EL2cType = 76
	L2cDgLoseMain                    EL2cType = 77
	L2cDgStartReyjaPlay              EL2cType = 78
	L2cDgEnterEventRaid              EL2cType = 79
	L2cDgEnterMainRaid               EL2cType = 80
	L2cDgEndEventRaid                EL2cType = 81
	L2cDgEndMainRaid                 EL2cType = 82
	L2cDgEndReyjaPlay                EL2cType = 83
	L2cDgEndFreyja                   EL2cType = 84
	L2cDgEstimateFreyjaRewards       EL2cType = 85
	L2cDgConfirmFreyjaRewards        EL2cType = 86
	L2cDgMainConvertAdTicket         EL2cType = 87
	L2cEquipEnchant                  EL2cType = 88
	L2cEquipEnchantWithCommon        EL2cType = 89
	L2cEquipMaxLvEnchant             EL2cType = 90
	L2cEquipRewards                  EL2cType = 91
	L2cEquipSet                      EL2cType = 92
	L2cEquipUnset                    EL2cType = 93
	L2cHeroStatus                    EL2cType = 94
	L2cItemStatus                    EL2cType = 95
	L2cItemCombine                   EL2cType = 96
	L2cItemChangeLock                EL2cType = 97
	L2cItemEnchantOpt                EL2cType = 98
	L2cItemDpTransform               EL2cType = 99
	L2cItemCancelDpTransform         EL2cType = 100
	L2cItemUnbox                     EL2cType = 101
	L2cMateStatus                    EL2cType = 102
	L2cMateSetPresetName             EL2cType = 103
	L2cMateSetPresetFlag             EL2cType = 104
	L2cMateSetPresetSlots            EL2cType = 105
	L2cMateWearCos                   EL2cType = 106
	L2cMateBuyCos                    EL2cType = 107
	L2cMateSetSpCoolSec              EL2cType = 108
	L2cMateSetPlacement              EL2cType = 109
	L2cMateLearnSkill                EL2cType = 110
	L2cMateEnchantSkill              EL2cType = 111
	L2cMateResetSkill                EL2cType = 112
	L2cMateResetSkillAll             EL2cType = 113
	L2cMateSetSkillSlot              EL2cType = 114
	L2cMateUnsetSkillSlot            EL2cType = 115
	L2cMateEnchantGear               EL2cType = 116
	L2cMateResetGear                 EL2cType = 117
	L2cMateResetGearAll              EL2cType = 118
	L2cMateEnchant                   EL2cType = 119
	L2cMateEnchantMaxLv              EL2cType = 120
	L2cMateCommonLvUp                EL2cType = 121
	L2cMateDuelLvUp                  EL2cType = 122
	L2cHuntStatus                    EL2cType = 123
	L2cHuntCreate                    EL2cType = 124
	L2cHuntChange                    EL2cType = 125
	L2cHuntWin                       EL2cType = 126
	L2cHuntLose                      EL2cType = 127
	L2cHuntPause                     EL2cType = 128
	L2cHuntResume                    EL2cType = 129
	L2cHuntTrain                     EL2cType = 130
	L2cRegisterSkill                 EL2cType = 131
	L2cSummonStatus                  EL2cType = 132
	L2cSummonWasGazua                EL2cType = 133
	L2cSummonWasExchange             EL2cType = 134
	L2cSummonGlobalGazua             EL2cType = 135
	L2cSummonGlobalSelectSummonItem  EL2cType = 136
	L2cShopHotDealOpen               EL2cType = 137
	L2cShopDominoDealOpen            EL2cType = 138
	L2cShopStatus                    EL2cType = 139
	L2cShopBuy                       EL2cType = 140
	L2cCheckInStatus                 EL2cType = 141
	L2cCheckInGetDailyReward         EL2cType = 142
	L2cCheckInGetOnlineReward        EL2cType = 143
	L2cCheckInGetOnlineAdReward      EL2cType = 144
	L2cCheckInGetOfflineAdReward     EL2cType = 145
	L2cCheckInSpinRoulette           EL2cType = 146
	L2cJobStatus                     EL2cType = 147
	L2cJobRewardQuest                EL2cType = 148
	L2cJobPromote                    EL2cType = 149
	L2cJobReset                      EL2cType = 150
	L2cJobOpenAwak                   EL2cType = 151
	L2cJobEnchantAwak                EL2cType = 152
	L2cJobExchangeAwak               EL2cType = 153
	L2cMailStatus                    EL2cType = 154
	L2cMailReceiveAllItems           EL2cType = 155
	L2cMailReceiveItems              EL2cType = 156
	L2cMailDelete                    EL2cType = 157
	L2cPresetSetCpSubType            EL2cType = 158
	L2cPresetSetCpContent            EL2cType = 159
	L2cPresetSetCpName               EL2cType = 160
	L2cPresetSetMasekiName           EL2cType = 161
	L2cPresetBindMaseki              EL2cType = 162
	L2cPresetUnbindMaseki            EL2cType = 163
	L2cPresetDecomposeMaseki         EL2cType = 164
	L2cSkillEnchant                  EL2cType = 165
	L2cSkillMaxLvEnchant             EL2cType = 166
	L2cSkillSetPreset                EL2cType = 167
	L2cSkillSetPresetName            EL2cType = 168
	L2cSkillUnsetPresetName          EL2cType = 169
	L2cSkillRewards                  EL2cType = 170
	L2cSocialBattlefieldGetHistory   EL2cType = 171
	L2cSocialBattlefieldStatus       EL2cType = 172
	L2cSocialBattlefieldZoneStatus   EL2cType = 173
	L2cSocialBattlefieldTryPlace     EL2cType = 174
	L2cSocialBattlefieldApplyResult  EL2cType = 175
	L2cSocialBattlefieldWithdrawMate EL2cType = 176
	L2cSocialRegisterRanking         EL2cType = 177
	L2cSocialGetAdvRanking           EL2cType = 178
	L2cSocialGetAntRanking           EL2cType = 179
	L2cSocialGetDgMainRanking        EL2cType = 180
	L2cSocialGetGuildRaidUserRanking EL2cType = 181
	L2cSocialGetEventRanking         EL2cType = 182
	L2cSocialGetFestivalRanking      EL2cType = 183
	L2cSocialGetFestivalStageRanking EL2cType = 184
	L2cSocialGetArenaRanking         EL2cType = 185
	L2cSocialGuildApprove            EL2cType = 186
	L2cSocialGuildBulkBuy            EL2cType = 187
	L2cSocialGuildBulkGetCashback    EL2cType = 188
	L2cSocialGuildBulkNego           EL2cType = 189
	L2cSocialGuildChangeJoinPolicy   EL2cType = 190
	L2cSocialGuildChangeMaster       EL2cType = 191
	L2cSocialGuildChangeNotice       EL2cType = 192
	L2cSocialGuildChangeVice         EL2cType = 193
	L2cSocialGuildCreate             EL2cType = 194
	L2cSocialGuildDisband            EL2cType = 195
	L2cSocialGuildDonate             EL2cType = 196
	L2cSocialGuildGetContribs        EL2cType = 197
	L2cSocialGuildGetNotice          EL2cType = 198
	L2cSocialGuildJoin               EL2cType = 199
	L2cSocialGuildKick               EL2cType = 200
	L2cSocialGuildLeave              EL2cType = 201
	L2cSocialLookupGuild             EL2cType = 202
	L2cSocialGuildGetRanking         EL2cType = 203
	L2cSocialGuildGetMemberRanking   EL2cType = 204
	L2cSocialGuildRecommend          EL2cType = 205
	L2cSocialGuildRename             EL2cType = 206
	L2cSocialGuildChangeEmblem       EL2cType = 207
	L2cSocialGuildReject             EL2cType = 208
	L2cSocialGuildSearch             EL2cType = 209
	L2cSocialGuildStatus             EL2cType = 210
	L2cSocialFriendAccept            EL2cType = 211
	L2cSocialLookupPlayer            EL2cType = 212
	L2cSocialTranslateChat           EL2cType = 213
	L2cTalentCreate                  EL2cType = 214
	L2cTalentCreateAuto              EL2cType = 215
	L2cTalentCreateAutoSet           EL2cType = 216
	L2cTalentConfirm                 EL2cType = 217
	L2cTalentDarkLvUp                EL2cType = 218
	L2cTalentPresetNameSet           EL2cType = 219
	L2cTalentPresetNameUnset         EL2cType = 220
	L2cWeaponMasteryEnchant          EL2cType = 221
	L2cWeaponMasteryReset            EL2cType = 222
	L2cHeroMasekiAlchemyStartCreate  EL2cType = 223
	L2cHeroMasekiAlchemyFinishCreate EL2cType = 224
	L2cHeroMasekiAlchemyEnchant      EL2cType = 225
	L2cHeroLumiSetPresetName         EL2cType = 226
	L2cHeroLumiGazua                 EL2cType = 227
	L2cHeroLumiChangeLock            EL2cType = 228
	L2cHeroLumiGetLvReward           EL2cType = 229
	L2cHeroCollectionUnlock          EL2cType = 230
	L2cHeroCollectionEnchantStar     EL2cType = 231
	L2cHeroCollectionEnchantLv       EL2cType = 232
	L2cPvpArenaRegister              EL2cType = 233
	L2cPvpArenaHome                  EL2cType = 234
	L2cPvpArenaGetCandidates         EL2cType = 235
	L2cPvpArenaEnter                 EL2cType = 236
	L2cPvpArenaWin                   EL2cType = 237
	L2cPvpArenaLose                  EL2cType = 238
	L2cTrackAchievementReward        EL2cType = 239
	L2cTrackDayMissionGetClearReward EL2cType = 240
	L2cTrackEventGazua               EL2cType = 241
	L2cTrackEventSelectSummonItem    EL2cType = 242
	L2cTrackEventGetSummonAccReward  EL2cType = 243
	L2cTrackEventPassDeposit         EL2cType = 244
	L2cTrackFestivalReward           EL2cType = 245
	L2cTrackGuideQuestReward         EL2cType = 246
	L2cTrackHuntWantedQuestReward    EL2cType = 247
	L2cTrackPassGetAccReward         EL2cType = 248
	L2cTrackPassGetReward            EL2cType = 249
	L2cTrackPassRewardQuest          EL2cType = 250
	L2cTrackQuestReward              EL2cType = 251
	L2cTrackQuestGetAccReward        EL2cType = 252
	L2cTrackCouponRedeem             EL2cType = 253
	L2cTrackStatus                   EL2cType = 254
)

const L2cMax EL2cType = 255

var gL2cNames = [...]string{
	"EmailLogin",
	"EmailLink",
	"EmailLinkConfirm",
	"Login",
	"AppleLink",
	"AppleRelink",
	"AuthChangeServer",
	"AuthGetUsers",
	"GoogleLink",
	"GoogleRelink",
	"Verify",
	"Logout",
	"DeleteAccount",
	"Pong",
	"RegisterNickname",
	"ChangeNickname",
	"RegisterChat",
	"ChangeProfile",
	"GetServersForComeback",
	"ConfirmServerForComeback",
	"ServiceStatus",
	"CheatCompletePassQuest",
	"CheatCompleteQuest",
	"CheatItem",
	"CheatNewUniqueItem",
	"CheatDelUniqueItem",
	"CheatNewSeasonPass",
	"CheatDarkLvUp",
	"CheatGuideQuestGoTo",
	"CheatDayMissionOpenAll",
	"CheatServerAge",
	"CheatSet",
	"CheatWasSet",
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
	"DgBuyFacility",
	"DgEnchantFacility",
	"DgEnchantShelter",
	"DgJoinAntCamping",
	"DgAntRewards",
	"DgEstimateAntCampingRewards",
	"DgConfirmAntCampingRewards",
	"DgStatus",
	"DgEnterAnt",
	"DgEnterEvent",
	"DgGuildRaidStatus",
	"DgFetchGuildRaidClearRewards",
	"DgEnterGuildRaid",
	"DgEndGuildRaid",
	"DgEnterMain",
	"DgStartTraining",
	"DgBoostTraining",
	"DgInstantFinishTraining",
	"DgFinishTraining",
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
	"RegisterSkill",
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
	"MailStatus",
	"MailReceiveAllItems",
	"MailReceiveItems",
	"MailDelete",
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

func (this EL2cType) String() string {
	if this >= 0 && this < L2cMax {
		return gL2cNames[this]
	}
	return "EL2cType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FEmailLogin struct {
	Email         string
	RemainTimeSec int32
}

func (this *FEmailLogin) PacketType() EL2cType {
	return L2cEmailLogin
}

type FEmailLink struct {
	Email         string
	RemainTimeSec int32
}

func (this *FEmailLink) PacketType() EL2cType {
	return L2cEmailLink
}

type FEmailLinkConfirm struct {
	Email       string
	AccessToken string
}

func (this *FEmailLinkConfirm) PacketType() EL2cType {
	return L2cEmailLinkConfirm
}

type FLogin struct {
	SessionId              string
	AccountId              cms.FAccountId
	UserId                 cms.FUserId
	AppleId                string
	GoogleId               string
	Email                  string
	AccessToken            string
	Created                bool
	Nickname               string
	NicknameChangeCount    int32
	AccountCreatedUs       cms.FI64Id
	InvitorUserId          cms.FUserId
	Cached                 bool
	SessionTimeoutSec      int32
	TimeZoneUtcOffsetInSec int32
	ResetCycleHour         int32
	ResetCycleWeekday      int32
	ResetCycleDay          int32
	ServersPerCluster      int32
	ServerLocale           string
	ClientCacheJsons       []co.FClientCacheJson
}

func (this *FLogin) PacketType() EL2cType {
	return L2cLogin
}

type FAppleLink struct {
	Token   string
	AppleId string
	Links   []co.FAccountSummary
}

func (this *FAppleLink) PacketType() EL2cType {
	return L2cAppleLink
}

type FAppleRelink struct {
	AccessToken string
	AppleId     string
	Reboot      bool
}

func (this *FAppleRelink) PacketType() EL2cType {
	return L2cAppleRelink
}

type FAuthChangeServer struct {
}

func (this *FAuthChangeServer) PacketType() EL2cType {
	return L2cAuthChangeServer
}

type FAuthGetUsers struct {
	Users       []co.FUser
	ServerId    cms.FServerId
	ClusterId   cms.FClusterId
	PlayServers []co.FPlayServer
}

func (this *FAuthGetUsers) PacketType() EL2cType {
	return L2cAuthGetUsers
}

type FGoogleLink struct {
	Token    string
	GoogleId string
	Links    []co.FAccountSummary
}

func (this *FGoogleLink) PacketType() EL2cType {
	return L2cGoogleLink
}

type FGoogleRelink struct {
	AccessToken string
	GoogleId    string
	Reboot      bool
}

func (this *FGoogleRelink) PacketType() EL2cType {
	return L2cGoogleRelink
}

type FVerify struct {
	Status          string
	SessionId       string
	AccountId       cms.FAccountId
	DevAccount      string
	CreatedDeviceId string
	CreatedTime     string
	CreatedPlatform string
	Cached          bool
}

func (this *FVerify) PacketType() EL2cType {
	return L2cVerify
}

type FLogout struct {
	Status string
}

func (this *FLogout) PacketType() EL2cType {
	return L2cLogout
}

type FDeleteAccount struct {
}

func (this *FDeleteAccount) PacketType() EL2cType {
	return L2cDeleteAccount
}

type FPong struct {
	ClientUs cms.FI64Id
	ServerUs cms.FI64Id
}

func (this *FPong) PacketType() EL2cType {
	return L2cPong
}

type FRegisterNickname struct {
	Nickname            string
	NicknameChangeCount int32
}

func (this *FRegisterNickname) PacketType() EL2cType {
	return L2cRegisterNickname
}

type FChangeNickname struct {
	Nickname            string
	NicknameChangeCount int32
	ItemDiff            []co.FItem
}

func (this *FChangeNickname) PacketType() EL2cType {
	return L2cChangeNickname
}

type FRegisterChat struct {
}

func (this *FRegisterChat) PacketType() EL2cType {
	return L2cRegisterChat
}

type FChangeProfile struct {
}

func (this *FChangeProfile) PacketType() EL2cType {
	return L2cChangeProfile
}

type FGetServersForComeback struct {
	Config         co.FComebackConfig
	IsEventApplied bool
	Servers        []co.FComebackServer
}

func (this *FGetServersForComeback) PacketType() EL2cType {
	return L2cGetServersForComeback
}

type FConfirmServerForComeback struct {
	IsEventApplied bool
	ComebackServer co.FComebackServer
	ItemStatus     []co.FItem
}

func (this *FConfirmServerForComeback) PacketType() EL2cType {
	return L2cConfirmServerForComeback
}

type FServiceStatus struct {
	ToggleContents   []co.FToggleContent
	ClientCacheJsons []co.FClientCacheJson
}

func (this *FServiceStatus) PacketType() EL2cType {
	return L2cServiceStatus
}

type FCheatCompletePassQuest struct {
}

func (this *FCheatCompletePassQuest) PacketType() EL2cType {
	return L2cCheatCompletePassQuest
}

type FCheatCompleteQuest struct {
}

func (this *FCheatCompleteQuest) PacketType() EL2cType {
	return L2cCheatCompleteQuest
}

type FCheatItem struct {
	Reward    co.FRewardEx
	TrackDiff co.FTrackDiff
}

func (this *FCheatItem) PacketType() EL2cType {
	return L2cCheatItem
}

type FCheatNewUniqueItem struct {
	ItemStatus []co.FItem
}

func (this *FCheatNewUniqueItem) PacketType() EL2cType {
	return L2cCheatNewUniqueItem
}

type FCheatDelUniqueItem struct {
	ItemStatus []co.FItem
}

func (this *FCheatDelUniqueItem) PacketType() EL2cType {
	return L2cCheatDelUniqueItem
}

type FCheatNewSeasonPass struct {
	ItemStatus []co.FItem
}

func (this *FCheatNewSeasonPass) PacketType() EL2cType {
	return L2cCheatNewSeasonPass
}

type FCheatDarkLvUp struct {
	Lv int32
}

func (this *FCheatDarkLvUp) PacketType() EL2cType {
	return L2cCheatDarkLvUp
}

type FCheatGuideQuestGoTo struct {
}

func (this *FCheatGuideQuestGoTo) PacketType() EL2cType {
	return L2cCheatGuideQuestGoTo
}

type FCheatDayMissionOpenAll struct {
}

func (this *FCheatDayMissionOpenAll) PacketType() EL2cType {
	return L2cCheatDayMissionOpenAll
}

type FCheatServerAge struct {
	ServerId cms.FServerId
	Age      int32
}

func (this *FCheatServerAge) PacketType() EL2cType {
	return L2cCheatServerAge
}

type FCheatSet struct {
	Msg string
}

func (this *FCheatSet) PacketType() EL2cType {
	return L2cCheatSet
}

type FCheatWasSet struct {
	Lv  int32
	Exp int32
}

func (this *FCheatWasSet) PacketType() EL2cType {
	return L2cCheatWasSet
}

type FCheatLumiSetExp struct {
	Exp int32
}

func (this *FCheatLumiSetExp) PacketType() EL2cType {
	return L2cCheatLumiSetExp
}

type FCheatMaCompleteCreate struct {
}

func (this *FCheatMaCompleteCreate) PacketType() EL2cType {
	return L2cCheatMaCompleteCreate
}

type FCheatMaFinishCreate struct {
	ItemStatus []co.FItem
}

func (this *FCheatMaFinishCreate) PacketType() EL2cType {
	return L2cCheatMaFinishCreate
}

type FCheatMaEnchant struct {
}

func (this *FCheatMaEnchant) PacketType() EL2cType {
	return L2cCheatMaEnchant
}

type FCheatJobCompleteQuest struct {
}

func (this *FCheatJobCompleteQuest) PacketType() EL2cType {
	return L2cCheatJobCompleteQuest
}

type FCheatEventStepForward struct {
	Ok       bool
	Error    string
	ToStep   cms.EEventStep
	DelaySec int32
}

func (this *FCheatEventStepForward) PacketType() EL2cType {
	return L2cCheatEventStepForward
}

type FCheatMateAcademyLv struct {
	Lv int32
}

func (this *FCheatMateAcademyLv) PacketType() EL2cType {
	return L2cCheatMateAcademyLv
}

type FAdvStatus struct {
	Difficulty        int32
	HighestDifficulty int32
	HighestStageUs    cms.FI64Id
	Rank              int32
	CurrentStageUs    cms.FI64Id
	AreaFlag          int8
	SummonStageUs     cms.FI64Id
	SummonRepeatCount int32
	SummonDropMult    int32
}

func (this *FAdvStatus) PacketType() EL2cType {
	return L2cAdvStatus
}

type FAdvCreate struct {
	AdvType    cms.EAdvType
	StageUs    cms.FI64Id
	AreaFlag   int8
	Difficulty int32
}

func (this *FAdvCreate) PacketType() EL2cType {
	return L2cAdvCreate
}

type FAdvWin struct {
	AdvType           cms.EAdvType
	StageUs           cms.FI64Id
	IsNewArea         bool
	AreaFlag          int8
	Difficulty        int32
	HighestStageUs    cms.FI64Id
	HighestDifficulty int32
	Rank              int32
	Reward            co.FReward
	TrackDiff         co.FTrackDiff
}

func (this *FAdvWin) PacketType() EL2cType {
	return L2cAdvWin
}

type FAdvLose struct {
	AdvType    cms.EAdvType
	StageUs    cms.FI64Id
	AreaFlag   int8
	Difficulty int32
}

func (this *FAdvLose) PacketType() EL2cType {
	return L2cAdvLose
}

type FAdvMoveTo struct {
	AdvType    cms.EAdvType
	StageUs    cms.FI64Id
	AreaFlag   int8
	Difficulty int32
}

func (this *FAdvMoveTo) PacketType() EL2cType {
	return L2cAdvMoveTo
}

type FAdvEncounterAreaBoss struct {
	AdvType     cms.EAdvType
	IsNew       bool
	EncounterUs cms.FI64Id
	AreaFlag    int8
}

func (this *FAdvEncounterAreaBoss) PacketType() EL2cType {
	return L2cAdvEncounterAreaBoss
}

type FAdvChallengeAreaBoss struct {
	AdvType  cms.EAdvType
	StageUs  cms.FI64Id
	AreaFlag int8
}

func (this *FAdvChallengeAreaBoss) PacketType() EL2cType {
	return L2cAdvChallengeAreaBoss
}

type FAdvSummonAreaBoss struct {
	StageUs     cms.FI64Id
	RepeatCount int32
	DropMult    int32
}

func (this *FAdvSummonAreaBoss) PacketType() EL2cType {
	return L2cAdvSummonAreaBoss
}

type FAdvWinAreaBoss struct {
	StageUs     cms.FI64Id
	RepeatCount int32
	DropMult    int32
	Reward      co.FReward
	TrackDiff   co.FTrackDiff
}

func (this *FAdvWinAreaBoss) PacketType() EL2cType {
	return L2cAdvWinAreaBoss
}

type FAdvLoseAreaBoss struct {
}

func (this *FAdvLoseAreaBoss) PacketType() EL2cType {
	return L2cAdvLoseAreaBoss
}

type FDgBuyFacility struct {
	ItemStatus []co.FItem
}

func (this *FDgBuyFacility) PacketType() EL2cType {
	return L2cDgBuyFacility
}

type FDgEnchantFacility struct {
	ItemDiff []co.FItem
}

func (this *FDgEnchantFacility) PacketType() EL2cType {
	return L2cDgEnchantFacility
}

type FDgEnchantShelter struct {
	Success       bool
	Concentration int32
	ItemDiff      []co.FItem
}

func (this *FDgEnchantShelter) PacketType() EL2cType {
	return L2cDgEnchantShelter
}

type FDgJoinAntCamping struct {
	TrackDiff co.FTrackDiff
}

func (this *FDgJoinAntCamping) PacketType() EL2cType {
	return L2cDgJoinAntCamping
}

type FDgAntRewards struct {
	ItemDiff []co.FItem
}

func (this *FDgAntRewards) PacketType() EL2cType {
	return L2cDgAntRewards
}

type FDgEstimateAntCampingRewards struct {
	Slot        int32
	RewardInfos []co.FStackDropItem
}

func (this *FDgEstimateAntCampingRewards) PacketType() EL2cType {
	return L2cDgEstimateAntCampingRewards
}

type FDgConfirmAntCampingRewards struct {
	ItemDiff []co.FItem
}

func (this *FDgConfirmAntCampingRewards) PacketType() EL2cType {
	return L2cDgConfirmAntCampingRewards
}

type FDgStatus struct {
}

func (this *FDgStatus) PacketType() EL2cType {
	return L2cDgStatus
}

type FDgEnterAnt struct {
	StageUs cms.FI64Id
}

func (this *FDgEnterAnt) PacketType() EL2cType {
	return L2cDgEnterAnt
}

type FDgEnterEvent struct {
	Step    int32
	StageUs cms.FI64Id
}

func (this *FDgEnterEvent) PacketType() EL2cType {
	return L2cDgEnterEvent
}

type FDgGuildRaidStatus struct {
	GuildId            cms.FGuildId
	WeeklyResetCounter int32
	SupportTokenCnt    int32
	CurAccDamage       float64
	WinAccDamage       float64
	LastWinUs          cms.FI64Id
	UnrewardedBossCnt  int32
}

func (this *FDgGuildRaidStatus) PacketType() EL2cType {
	return L2cDgGuildRaidStatus
}

type FDgFetchGuildRaidClearRewards struct {
	GuildId  cms.FGuildId
	ItemDiff []co.FItem
}

func (this *FDgFetchGuildRaidClearRewards) PacketType() EL2cType {
	return L2cDgFetchGuildRaidClearRewards
}

type FDgEnterGuildRaid struct {
	NeedReEnter bool
	StartDamage float64
}

func (this *FDgEnterGuildRaid) PacketType() EL2cType {
	return L2cDgEnterGuildRaid
}

type FDgEndGuildRaid struct {
	ItemDiff          []co.FItem
	TrackDiff         co.FTrackDiff
	SupportTokenCnt   int32
	IsKiller          bool
	NextStartDamage   float64
	WinAccDamage      float64
	UnrewardedBossCnt int32
}

func (this *FDgEndGuildRaid) PacketType() EL2cType {
	return L2cDgEndGuildRaid
}

type FDgEnterMain struct {
	Step    int32
	StageUs cms.FI64Id
}

func (this *FDgEnterMain) PacketType() EL2cType {
	return L2cDgEnterMain
}

type FDgStartTraining struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FDgStartTraining) PacketType() EL2cType {
	return L2cDgStartTraining
}

type FDgBoostTraining struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FDgBoostTraining) PacketType() EL2cType {
	return L2cDgBoostTraining
}

type FDgInstantFinishTraining struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FDgInstantFinishTraining) PacketType() EL2cType {
	return L2cDgInstantFinishTraining
}

type FDgFinishTraining struct {
	Success    bool
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FDgFinishTraining) PacketType() EL2cType {
	return L2cDgFinishTraining
}

type FDgWinAnt struct {
	StageUs   cms.FI64Id
	Reward    co.FReward
	TrackDiff co.FTrackDiff
}

func (this *FDgWinAnt) PacketType() EL2cType {
	return L2cDgWinAnt
}

type FDgWinEvent struct {
	Step        int32
	HighestStep int32
	StageUs     cms.FI64Id
	Reward      co.FReward
	UiOnce      []co.FStackDropItem
	UiReward    []co.FStackDropItem
	UiDrop      []co.FStackDropItem
	TrackDiff   co.FTrackDiff
}

func (this *FDgWinEvent) PacketType() EL2cType {
	return L2cDgWinEvent
}

type FDgWinMain struct {
	Step        int32
	HighestStep int32
	StageUs     cms.FI64Id
	Reward      co.FReward
	UiOnce      []co.FStackDropItem
	UiReward    []co.FStackDropItem
	UiDrop      []co.FStackDropItem
	TrackDiff   co.FTrackDiff
}

func (this *FDgWinMain) PacketType() EL2cType {
	return L2cDgWinMain
}

type FDgSweepAnt struct {
	Reward    co.FReward
	TrackDiff co.FTrackDiff
}

func (this *FDgSweepAnt) PacketType() EL2cType {
	return L2cDgSweepAnt
}

type FDgSweepEvent struct {
	Step      int32
	Reward    co.FReward
	TrackDiff co.FTrackDiff
	UiReward  []co.FStackDropItem
	UiDrop    []co.FStackDropItem
}

func (this *FDgSweepEvent) PacketType() EL2cType {
	return L2cDgSweepEvent
}

type FDgSweepMain struct {
	Step      int32
	Reward    co.FReward
	TrackDiff co.FTrackDiff
	UiReward  []co.FStackDropItem
	UiDrop    []co.FStackDropItem
}

func (this *FDgSweepMain) PacketType() EL2cType {
	return L2cDgSweepMain
}

type FDgLoseAnt struct {
	StageUs cms.FI64Id
}

func (this *FDgLoseAnt) PacketType() EL2cType {
	return L2cDgLoseAnt
}

type FDgLoseEvent struct {
	StageUs cms.FI64Id
}

func (this *FDgLoseEvent) PacketType() EL2cType {
	return L2cDgLoseEvent
}

type FDgLoseMain struct {
	StageUs cms.FI64Id
}

func (this *FDgLoseMain) PacketType() EL2cType {
	return L2cDgLoseMain
}

type FDgStartReyjaPlay struct {
	StartedUs cms.FI64Id
}

func (this *FDgStartReyjaPlay) PacketType() EL2cType {
	return L2cDgStartReyjaPlay
}

type FDgEnterEventRaid struct {
	StageUs cms.FI64Id
}

func (this *FDgEnterEventRaid) PacketType() EL2cType {
	return L2cDgEnterEventRaid
}

type FDgEnterMainRaid struct {
	StageUs cms.FI64Id
}

func (this *FDgEnterMainRaid) PacketType() EL2cType {
	return L2cDgEnterMainRaid
}

type FDgEndEventRaid struct {
	Score     co.FDgScore
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FDgEndEventRaid) PacketType() EL2cType {
	return L2cDgEndEventRaid
}

type FDgEndMainRaid struct {
	Score     co.FDgScore
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FDgEndMainRaid) PacketType() EL2cType {
	return L2cDgEndMainRaid
}

type FDgEndReyjaPlay struct {
	Score     co.FDgScore
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FDgEndReyjaPlay) PacketType() EL2cType {
	return L2cDgEndReyjaPlay
}

type FDgEndFreyja struct {
	Score     co.FDgScore
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FDgEndFreyja) PacketType() EL2cType {
	return L2cDgEndFreyja
}

type FDgEstimateFreyjaRewards struct {
}

func (this *FDgEstimateFreyjaRewards) PacketType() EL2cType {
	return L2cDgEstimateFreyjaRewards
}

type FDgConfirmFreyjaRewards struct {
	ItemDiff []co.FItem
}

func (this *FDgConfirmFreyjaRewards) PacketType() EL2cType {
	return L2cDgConfirmFreyjaRewards
}

type FDgMainConvertAdTicket struct {
	ItemStatus []co.FItem
}

func (this *FDgMainConvertAdTicket) PacketType() EL2cType {
	return L2cDgMainConvertAdTicket
}

type FEquipEnchant struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FEquipEnchant) PacketType() EL2cType {
	return L2cEquipEnchant
}

type FEquipEnchantWithCommon struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FEquipEnchantWithCommon) PacketType() EL2cType {
	return L2cEquipEnchantWithCommon
}

type FEquipMaxLvEnchant struct {
	ItemStatus []co.FItem
}

func (this *FEquipMaxLvEnchant) PacketType() EL2cType {
	return L2cEquipMaxLvEnchant
}

type FEquipRewards struct {
	ItemStatus []co.FItem
}

func (this *FEquipRewards) PacketType() EL2cType {
	return L2cEquipRewards
}

type FEquipSet struct {
	SlotType cms.EEquipSlotType
	CpSub    co.FCpSub
}

func (this *FEquipSet) PacketType() EL2cType {
	return L2cEquipSet
}

type FEquipUnset struct {
	SlotType cms.EEquipSlotType
	CpSub    co.FCpSub
}

func (this *FEquipUnset) PacketType() EL2cType {
	return L2cEquipUnset
}

type FHeroStatus struct {
	RegServer       co.FRegServer
	Lv              int32
	GirlCombatPower float64
	LordCombatPower float64
	DarkLv          int32
	PaidInstallment int32
	LumiLv          co.FLumiLv
	CombatPresets   []co.FCombatPreset
	LumiPresets     []co.FLumiPreset
	CpContents      []int32
}

func (this *FHeroStatus) PacketType() EL2cType {
	return L2cHeroStatus
}

type FItemStatus struct {
	Items              []co.FItem
	DpTransformedItems []cms.FItemNo
}

func (this *FItemStatus) PacketType() EL2cType {
	return L2cItemStatus
}

type FItemCombine struct {
	ItemDiff []co.FItem
}

func (this *FItemCombine) PacketType() EL2cType {
	return L2cItemCombine
}

type FItemChangeLock struct {
	ItemStatus []co.FItem
}

func (this *FItemChangeLock) PacketType() EL2cType {
	return L2cItemChangeLock
}

type FItemEnchantOpt struct {
	ItemStatus []co.FItem
}

func (this *FItemEnchantOpt) PacketType() EL2cType {
	return L2cItemEnchantOpt
}

type FItemDpTransform struct {
	ItemNo cms.FItemNo
}

func (this *FItemDpTransform) PacketType() EL2cType {
	return L2cItemDpTransform
}

type FItemCancelDpTransform struct {
	ItemNo cms.FItemNo
}

func (this *FItemCancelDpTransform) PacketType() EL2cType {
	return L2cItemCancelDpTransform
}

type FItemUnbox struct {
	FromItemNo cms.FItemNo
	FromAmount int32
	ItemStatus []co.FItem
}

func (this *FItemUnbox) PacketType() EL2cType {
	return L2cItemUnbox
}

type FMateStatus struct {
	Lv              int32
	DuelLv          int32
	MateSkillsCount int32
}

func (this *FMateStatus) PacketType() EL2cType {
	return L2cMateStatus
}

type FMateSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FMateSetPresetName) PacketType() EL2cType {
	return L2cMateSetPresetName
}

type FMateSetPresetFlag struct {
	Preset int32
	Flag   int8
}

func (this *FMateSetPresetFlag) PacketType() EL2cType {
	return L2cMateSetPresetFlag
}

type FMateSetPresetSlots struct {
	Preset int32
}

func (this *FMateSetPresetSlots) PacketType() EL2cType {
	return L2cMateSetPresetSlots
}

type FMateWearCos struct {
}

func (this *FMateWearCos) PacketType() EL2cType {
	return L2cMateWearCos
}

type FMateBuyCos struct {
	ItemDiff []co.FItem
}

func (this *FMateBuyCos) PacketType() EL2cType {
	return L2cMateBuyCos
}

type FMateSetSpCoolSec struct {
	SpCoolSec int32
}

func (this *FMateSetSpCoolSec) PacketType() EL2cType {
	return L2cMateSetSpCoolSec
}

type FMateSetPlacement struct {
	Placement int32
}

func (this *FMateSetPlacement) PacketType() EL2cType {
	return L2cMateSetPlacement
}

type FMateLearnSkill struct {
	MateSkillsCount int32
	ItemDiff        []co.FItem
	TrackDiff       co.FTrackDiff
}

func (this *FMateLearnSkill) PacketType() EL2cType {
	return L2cMateLearnSkill
}

type FMateEnchantSkill struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FMateEnchantSkill) PacketType() EL2cType {
	return L2cMateEnchantSkill
}

type FMateResetSkill struct {
	ItemStatus []co.FItem
}

func (this *FMateResetSkill) PacketType() EL2cType {
	return L2cMateResetSkill
}

type FMateResetSkillAll struct {
	ItemStatus []co.FItem
}

func (this *FMateResetSkillAll) PacketType() EL2cType {
	return L2cMateResetSkillAll
}

type FMateSetSkillSlot struct {
	Slot      int32
	FromSlot  int32
	TrackDiff co.FTrackDiff
}

func (this *FMateSetSkillSlot) PacketType() EL2cType {
	return L2cMateSetSkillSlot
}

type FMateUnsetSkillSlot struct {
	Slot int32
}

func (this *FMateUnsetSkillSlot) PacketType() EL2cType {
	return L2cMateUnsetSkillSlot
}

type FMateEnchantGear struct {
	SlotType   cms.EMateGearSlotType
	Lv         int32
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FMateEnchantGear) PacketType() EL2cType {
	return L2cMateEnchantGear
}

type FMateResetGear struct {
	SlotType   cms.EMateGearSlotType
	Lv         int32
	ItemStatus []co.FItem
}

func (this *FMateResetGear) PacketType() EL2cType {
	return L2cMateResetGear
}

type FMateResetGearAll struct {
	ItemStatus []co.FItem
}

func (this *FMateResetGearAll) PacketType() EL2cType {
	return L2cMateResetGearAll
}

type FMateEnchant struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FMateEnchant) PacketType() EL2cType {
	return L2cMateEnchant
}

type FMateEnchantMaxLv struct {
	ItemStatus []co.FItem
}

func (this *FMateEnchantMaxLv) PacketType() EL2cType {
	return L2cMateEnchantMaxLv
}

type FMateCommonLvUp struct {
	Lv         int32
	ItemStatus []co.FItem
}

func (this *FMateCommonLvUp) PacketType() EL2cType {
	return L2cMateCommonLvUp
}

type FMateDuelLvUp struct {
	Lv         int32
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FMateDuelLvUp) PacketType() EL2cType {
	return L2cMateDuelLvUp
}

type FHuntStatus struct {
	CurrentStageUs  cms.FI64Id
	AccRewards      []co.FItem
	TotalStageCount int32
	ResetCounter    int32
	RemainTimeSec   int32
	HuntState       cms.EHuntState
}

func (this *FHuntStatus) PacketType() EL2cType {
	return L2cHuntStatus
}

type FHuntCreate struct {
	ResetCounter  int32
	Items         []co.FItem
	RemainTimeSec int32
	HuntState     cms.EHuntState
	TrackDiff     co.FTrackDiff
}

func (this *FHuntCreate) PacketType() EL2cType {
	return L2cHuntCreate
}

type FHuntChange struct {
	StageUs       cms.FI64Id
	RemainTimeSec int32
	HuntState     cms.EHuntState
}

func (this *FHuntChange) PacketType() EL2cType {
	return L2cHuntChange
}

type FHuntWin struct {
	StageUs       cms.FI64Id
	Reward        co.FReward
	RemainTimeSec int32
	HuntState     cms.EHuntState
	TrackDiff     co.FTrackDiff
}

func (this *FHuntWin) PacketType() EL2cType {
	return L2cHuntWin
}

type FHuntLose struct {
	StageUs       cms.FI64Id
	RemainTimeSec int32
	HuntState     cms.EHuntState
	TrackDiff     co.FTrackDiff
}

func (this *FHuntLose) PacketType() EL2cType {
	return L2cHuntLose
}

type FHuntPause struct {
	RemainTimeSec int32
	HuntState     cms.EHuntState
}

func (this *FHuntPause) PacketType() EL2cType {
	return L2cHuntPause
}

type FHuntResume struct {
	StageUs       cms.FI64Id
	RemainTimeSec int32
	HuntState     cms.EHuntState
}

func (this *FHuntResume) PacketType() EL2cType {
	return L2cHuntResume
}

type FHuntTrain struct {
	Grade    int32
	Lv       int32
	ItemDiff []co.FItem
}

func (this *FHuntTrain) PacketType() EL2cType {
	return L2cHuntTrain
}

type FRegisterSkill struct {
}

func (this *FRegisterSkill) PacketType() EL2cType {
	return L2cRegisterSkill
}

type FSummonStatus struct {
	ResetCounter int32
}

func (this *FSummonStatus) PacketType() EL2cType {
	return L2cSummonStatus
}

type FSummonWasGazua struct {
	BtnCount        int32
	BtnAccCount     int32
	DisplayResults  []co.FStackDropItem
	ExchagedResults []co.FExchangedSummonItem
	ItemDiff        []co.FItem
	Lv              int32
	Exp             int32
	TrackDiff       co.FTrackDiff
}

func (this *FSummonWasGazua) PacketType() EL2cType {
	return L2cSummonWasGazua
}

type FSummonWasExchange struct {
	ItemDiff []co.FItem
}

func (this *FSummonWasExchange) PacketType() EL2cType {
	return L2cSummonWasExchange
}

type FSummonGlobalGazua struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FSummonGlobalGazua) PacketType() EL2cType {
	return L2cSummonGlobalGazua
}

type FSummonGlobalSelectSummonItem struct {
}

func (this *FSummonGlobalSelectSummonItem) PacketType() EL2cType {
	return L2cSummonGlobalSelectSummonItem
}

type FShopHotDealOpen struct {
}

func (this *FShopHotDealOpen) PacketType() EL2cType {
	return L2cShopHotDealOpen
}

type FShopDominoDealOpen struct {
}

func (this *FShopDominoDealOpen) PacketType() EL2cType {
	return L2cShopDominoDealOpen
}

type FShopStatus struct {
	IapCanceled  []co.FIapPurchaseInfo
	IapFinalized []co.FIapPurchaseInfo
}

func (this *FShopStatus) PacketType() EL2cType {
	return L2cShopStatus
}

type FShopBuy struct {
	ItemStatus []co.FItem
	RefeshMail bool
	IapReceipt co.FIapReceipt
	TrackDiff  co.FTrackDiff
	UseDiamond bool
}

func (this *FShopBuy) PacketType() EL2cType {
	return L2cShopBuy
}

type FCheckInStatus struct {
	NextCheckInSec    int32
	ItemTicketStatus  []co.FItem
	RefreshMail       bool
	TrackDiff         co.FTrackDiff
	ToggleContents    []co.FToggleContent
	MateAdvAttackMult []float64
	Friends           []co.FFriend
}

func (this *FCheckInStatus) PacketType() EL2cType {
	return L2cCheckInStatus
}

type FCheckInGetDailyReward struct {
	ItemDiff []co.FItem
}

func (this *FCheckInGetDailyReward) PacketType() EL2cType {
	return L2cCheckInGetDailyReward
}

type FCheckInGetOnlineReward struct {
	ItemDiff    []co.FItem
	DurationSec int32
	TrackDiff   co.FTrackDiff
}

func (this *FCheckInGetOnlineReward) PacketType() EL2cType {
	return L2cCheckInGetOnlineReward
}

type FCheckInGetOnlineAdReward struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FCheckInGetOnlineAdReward) PacketType() EL2cType {
	return L2cCheckInGetOnlineAdReward
}

type FCheckInGetOfflineAdReward struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FCheckInGetOfflineAdReward) PacketType() EL2cType {
	return L2cCheckInGetOfflineAdReward
}

type FCheckInSpinRoulette struct {
	Lucky          bool
	DisplayResults []co.FStackDropItem
	ItemStatus     []co.FItem
	RouletteIndex  int32
	TryCount       int32
}

func (this *FCheckInSpinRoulette) PacketType() EL2cType {
	return L2cCheckInSpinRoulette
}

type FJobStatus struct {
	AwakEnchantCount int32
	AwakEnchantCost  int32
}

func (this *FJobStatus) PacketType() EL2cType {
	return L2cJobStatus
}

type FJobRewardQuest struct {
	Rewards []co.FItem
}

func (this *FJobRewardQuest) PacketType() EL2cType {
	return L2cJobRewardQuest
}

type FJobPromote struct {
	Stance cms.EHeroStance
}

func (this *FJobPromote) PacketType() EL2cType {
	return L2cJobPromote
}

type FJobReset struct {
	Stance          cms.EHeroStance
	ItemDiff        []co.FItem
	AwakEnchantCost int32
}

func (this *FJobReset) PacketType() EL2cType {
	return L2cJobReset
}

type FJobOpenAwak struct {
	ItemDiff []co.FItem
}

func (this *FJobOpenAwak) PacketType() EL2cType {
	return L2cJobOpenAwak
}

type FJobEnchantAwak struct {
	ItemDiff     []co.FItem
	EnchantCount int32
	EnchantCost  int32
}

func (this *FJobEnchantAwak) PacketType() EL2cType {
	return L2cJobEnchantAwak
}

type FJobExchangeAwak struct {
	ItemDiff []co.FItem
}

func (this *FJobExchangeAwak) PacketType() EL2cType {
	return L2cJobExchangeAwak
}

type FMailStatus struct {
	MoreMailsAvailable bool
}

func (this *FMailStatus) PacketType() EL2cType {
	return L2cMailStatus
}

type FMailReceiveAllItems struct {
	MoreMailsAvailable bool
	ItemStatus         []co.FItem
}

func (this *FMailReceiveAllItems) PacketType() EL2cType {
	return L2cMailReceiveAllItems
}

type FMailReceiveItems struct {
	RewardedUs cms.FI64Id
	ItemStatus []co.FItem
}

func (this *FMailReceiveItems) PacketType() EL2cType {
	return L2cMailReceiveItems
}

type FMailDelete struct {
	MoreMailsAvailable bool
}

func (this *FMailDelete) PacketType() EL2cType {
	return L2cMailDelete
}

type FPresetSetCpSubType struct {
	Sub co.FCpSub
}

func (this *FPresetSetCpSubType) PacketType() EL2cType {
	return L2cPresetSetCpSubType
}

type FPresetSetCpContent struct {
	Content      co.FCpContent
	CombatPreset co.FCombatPreset
}

func (this *FPresetSetCpContent) PacketType() EL2cType {
	return L2cPresetSetCpContent
}

type FPresetSetCpName struct {
	Preset int32
	Name   string
}

func (this *FPresetSetCpName) PacketType() EL2cType {
	return L2cPresetSetCpName
}

type FPresetSetMasekiName struct {
	Preset int32
	Name   string
}

func (this *FPresetSetMasekiName) PacketType() EL2cType {
	return L2cPresetSetMasekiName
}

type FPresetBindMaseki struct {
	Preset    int32
	SlotIndex int32
	ItemId    cms.FItemId
}

func (this *FPresetBindMaseki) PacketType() EL2cType {
	return L2cPresetBindMaseki
}

type FPresetUnbindMaseki struct {
	Preset    int32
	SlotIndex int32
}

func (this *FPresetUnbindMaseki) PacketType() EL2cType {
	return L2cPresetUnbindMaseki
}

type FPresetDecomposeMaseki struct {
	RemovedAt      []co.FMasekiPos
	DisplayResults []co.FStackDropItem
	ItemStatus     []co.FItem
}

func (this *FPresetDecomposeMaseki) PacketType() EL2cType {
	return L2cPresetDecomposeMaseki
}

type FSkillEnchant struct {
	ItemStatus []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FSkillEnchant) PacketType() EL2cType {
	return L2cSkillEnchant
}

type FSkillMaxLvEnchant struct {
	ItemStatus []co.FItem
}

func (this *FSkillMaxLvEnchant) PacketType() EL2cType {
	return L2cSkillMaxLvEnchant
}

type FSkillSetPreset struct {
}

func (this *FSkillSetPreset) PacketType() EL2cType {
	return L2cSkillSetPreset
}

type FSkillSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FSkillSetPresetName) PacketType() EL2cType {
	return L2cSkillSetPresetName
}

type FSkillUnsetPresetName struct {
	Preset int32
}

func (this *FSkillUnsetPresetName) PacketType() EL2cType {
	return L2cSkillUnsetPresetName
}

type FSkillRewards struct {
	ItemStatus []co.FItem
}

func (this *FSkillRewards) PacketType() EL2cType {
	return L2cSkillRewards
}

type FSocialBattlefieldGetHistory struct {
}

func (this *FSocialBattlefieldGetHistory) PacketType() EL2cType {
	return L2cSocialBattlefieldGetHistory
}

type FSocialBattlefieldStatus struct {
	PvpAttackMults co.FPvpAttackMults
}

func (this *FSocialBattlefieldStatus) PacketType() EL2cType {
	return L2cSocialBattlefieldStatus
}

type FSocialBattlefieldZoneStatus struct {
}

func (this *FSocialBattlefieldZoneStatus) PacketType() EL2cType {
	return L2cSocialBattlefieldZoneStatus
}

type FSocialBattlefieldTryPlace struct {
	ItemDiff           []co.FItem
	IsRvR              bool
	AttackerMagicHp    float64
	AttackerPhysicalHp float64
	DefenderMagicHp    float64
	DefenderPhysicalHp float64
	Basic              co.FLookupBasic
	Mate               co.FLookupMate
}

func (this *FSocialBattlefieldTryPlace) PacketType() EL2cType {
	return L2cSocialBattlefieldTryPlace
}

type FSocialBattlefieldApplyResult struct {
	SpotIndex int32
	Win       bool
	Stance    cms.EStanceType
}

func (this *FSocialBattlefieldApplyResult) PacketType() EL2cType {
	return L2cSocialBattlefieldApplyResult
}

type FSocialBattlefieldWithdrawMate struct {
	ItemDiff []co.FItem
}

func (this *FSocialBattlefieldWithdrawMate) PacketType() EL2cType {
	return L2cSocialBattlefieldWithdrawMate
}

type FSocialRegisterRanking struct {
	RegServer co.FRegServer
}

func (this *FSocialRegisterRanking) PacketType() EL2cType {
	return L2cSocialRegisterRanking
}

type FSocialGetAdvRanking struct {
	AdvType    cms.EAdvType
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerStageRank
	MyRank     co.FPlayerStageRank
}

func (this *FSocialGetAdvRanking) PacketType() EL2cType {
	return L2cSocialGetAdvRanking
}

type FSocialGetAntRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerRank
	MyRank     co.FPlayerRank
}

func (this *FSocialGetAntRanking) PacketType() EL2cType {
	return L2cSocialGetAntRanking
}

type FSocialGetDgMainRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerRank
	MyRank     co.FPlayerRank
}

func (this *FSocialGetDgMainRanking) PacketType() EL2cType {
	return L2cSocialGetDgMainRanking
}

type FSocialGetGuildRaidUserRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerRank
	MyRank     co.FPlayerRank
}

func (this *FSocialGetGuildRaidUserRanking) PacketType() EL2cType {
	return L2cSocialGetGuildRaidUserRanking
}

type FSocialGetEventRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerRank
	MyRank     co.FPlayerRank
}

func (this *FSocialGetEventRanking) PacketType() EL2cType {
	return L2cSocialGetEventRanking
}

type FSocialGetFestivalRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerRank
	MyRank     co.FPlayerRank
}

func (this *FSocialGetFestivalRanking) PacketType() EL2cType {
	return L2cSocialGetFestivalRanking
}

type FSocialGetFestivalStageRanking struct {
	TopTimeUs  cms.FI64Id
	TopRanking []co.FPlayerStageRank
	MyRank     co.FPlayerStageRank
}

func (this *FSocialGetFestivalStageRanking) PacketType() EL2cType {
	return L2cSocialGetFestivalStageRanking
}

type FSocialGetArenaRanking struct {
	RankingType cms.ERankingType
	TopTimeUs   cms.FI64Id
}

func (this *FSocialGetArenaRanking) PacketType() EL2cType {
	return L2cSocialGetArenaRanking
}

type FSocialGuildApprove struct {
	Member co.FGuildMember
}

func (this *FSocialGuildApprove) PacketType() EL2cType {
	return L2cSocialGuildApprove
}

type FSocialGuildBulkBuy struct {
	Guild     co.FGuild
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FSocialGuildBulkBuy) PacketType() EL2cType {
	return L2cSocialGuildBulkBuy
}

type FSocialGuildBulkGetCashback struct {
	ItemDiff []co.FItem
}

func (this *FSocialGuildBulkGetCashback) PacketType() EL2cType {
	return L2cSocialGuildBulkGetCashback
}

type FSocialGuildBulkNego struct {
	Guild     co.FGuild
	TrackDiff co.FTrackDiff
}

func (this *FSocialGuildBulkNego) PacketType() EL2cType {
	return L2cSocialGuildBulkNego
}

type FSocialGuildChangeJoinPolicy struct {
	JoinPolicy cms.EGuildJoinPolicy
}

func (this *FSocialGuildChangeJoinPolicy) PacketType() EL2cType {
	return L2cSocialGuildChangeJoinPolicy
}

type FSocialGuildChangeMaster struct {
	UserId cms.FUserId
}

func (this *FSocialGuildChangeMaster) PacketType() EL2cType {
	return L2cSocialGuildChangeMaster
}

type FSocialGuildChangeNotice struct {
	Notice string
}

func (this *FSocialGuildChangeNotice) PacketType() EL2cType {
	return L2cSocialGuildChangeNotice
}

type FSocialGuildChangeVice struct {
	GuildId     cms.FGuildId
	ViceUserIds []cms.FUserId
}

func (this *FSocialGuildChangeVice) PacketType() EL2cType {
	return L2cSocialGuildChangeVice
}

type FSocialGuildCreate struct {
	Guild     co.FGuild
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FSocialGuildCreate) PacketType() EL2cType {
	return L2cSocialGuildCreate
}

type FSocialGuildDisband struct {
}

func (this *FSocialGuildDisband) PacketType() EL2cType {
	return L2cSocialGuildDisband
}

type FSocialGuildDonate struct {
	Guild         co.FGuild
	ItemDiff      []co.FItem
	DonationCount int32
	TrackDiff     co.FTrackDiff
}

func (this *FSocialGuildDonate) PacketType() EL2cType {
	return L2cSocialGuildDonate
}

type FSocialGuildGetContribs struct {
	Contribs []co.FGuildMemberContrib
}

func (this *FSocialGuildGetContribs) PacketType() EL2cType {
	return L2cSocialGuildGetContribs
}

type FSocialGuildGetNotice struct {
	Notice string
}

func (this *FSocialGuildGetNotice) PacketType() EL2cType {
	return L2cSocialGuildGetNotice
}

type FSocialGuildJoin struct {
	Guild co.FGuild
}

func (this *FSocialGuildJoin) PacketType() EL2cType {
	return L2cSocialGuildJoin
}

type FSocialGuildKick struct {
	UserId cms.FUserId
}

func (this *FSocialGuildKick) PacketType() EL2cType {
	return L2cSocialGuildKick
}

type FSocialGuildLeave struct {
}

func (this *FSocialGuildLeave) PacketType() EL2cType {
	return L2cSocialGuildLeave
}

type FSocialLookupGuild struct {
	Guild co.FGuild
}

func (this *FSocialLookupGuild) PacketType() EL2cType {
	return L2cSocialLookupGuild
}

type FSocialGuildGetRanking struct {
	TopTimeUs cms.FI64Id
}

func (this *FSocialGuildGetRanking) PacketType() EL2cType {
	return L2cSocialGuildGetRanking
}

type FSocialGuildGetMemberRanking struct {
	GuildId cms.FGuildId
	Scores  []co.FGuildMemberScore
}

func (this *FSocialGuildGetMemberRanking) PacketType() EL2cType {
	return L2cSocialGuildGetMemberRanking
}

type FSocialGuildRecommend struct {
	Guilds []co.FGuild
}

func (this *FSocialGuildRecommend) PacketType() EL2cType {
	return L2cSocialGuildRecommend
}

type FSocialGuildRename struct {
	Name string
}

func (this *FSocialGuildRename) PacketType() EL2cType {
	return L2cSocialGuildRename
}

type FSocialGuildChangeEmblem struct {
}

func (this *FSocialGuildChangeEmblem) PacketType() EL2cType {
	return L2cSocialGuildChangeEmblem
}

type FSocialGuildReject struct {
	UserId cms.FUserId
}

func (this *FSocialGuildReject) PacketType() EL2cType {
	return L2cSocialGuildReject
}

type FSocialGuildSearch struct {
	Guilds []co.FGuild
}

func (this *FSocialGuildSearch) PacketType() EL2cType {
	return L2cSocialGuildSearch
}

type FSocialGuildStatus struct {
	Guild         co.FGuild
	DonationCount int32
	JoinedToday   bool
	BulkCashback  int32
	AssumedMaster bool
}

func (this *FSocialGuildStatus) PacketType() EL2cType {
	return L2cSocialGuildStatus
}

type FSocialFriendAccept struct {
	InvitorUserId cms.FUserId
	ItemStatus    []co.FItem
}

func (this *FSocialFriendAccept) PacketType() EL2cType {
	return L2cSocialFriendAccept
}

type FSocialLookupPlayer struct {
	UserId    cms.FUserId
	RegServer co.FRegServer
	IsOnline  bool
	GuildName string
	Basic     co.FLookupBasic
	Mate      co.FLookupMate
}

func (this *FSocialLookupPlayer) PacketType() EL2cType {
	return L2cSocialLookupPlayer
}

type FSocialTranslateChat struct {
	ClientKey     string
	TargetMessage string
	TargetLang    cms.EClientLanguage
}

func (this *FSocialTranslateChat) PacketType() EL2cType {
	return L2cSocialTranslateChat
}

type FTalentCreate struct {
}

func (this *FTalentCreate) PacketType() EL2cType {
	return L2cTalentCreate
}

type FTalentCreateAuto struct {
}

func (this *FTalentCreateAuto) PacketType() EL2cType {
	return L2cTalentCreateAuto
}

type FTalentCreateAutoSet struct {
	Grade    cms.ETalentGradeType
	Batch    int32
	Property co.FTalentAutoCfgProperty
}

func (this *FTalentCreateAutoSet) PacketType() EL2cType {
	return L2cTalentCreateAutoSet
}

type FTalentConfirm struct {
	TargetPreset     int32
	Reward           co.FReward
	NeedTalentUpdate bool
	TrackDiff        co.FTrackDiff
}

func (this *FTalentConfirm) PacketType() EL2cType {
	return L2cTalentConfirm
}

type FTalentDarkLvUp struct {
	DarkLv          int32
	PaidInstallment int32
	Reward          co.FReward
}

func (this *FTalentDarkLvUp) PacketType() EL2cType {
	return L2cTalentDarkLvUp
}

type FTalentPresetNameSet struct {
	Preset int32
	Name   string
}

func (this *FTalentPresetNameSet) PacketType() EL2cType {
	return L2cTalentPresetNameSet
}

type FTalentPresetNameUnset struct {
	Preset int32
}

func (this *FTalentPresetNameUnset) PacketType() EL2cType {
	return L2cTalentPresetNameUnset
}

type FWeaponMasteryEnchant struct {
	MasteryType     cms.EWeaponMasteryType
	MasterySlot     int32
	Step            int32
	Lv              int32
	PaidInstallment int32
	ItemDiff        []co.FItem
	TrackDiff       co.FTrackDiff
}

func (this *FWeaponMasteryEnchant) PacketType() EL2cType {
	return L2cWeaponMasteryEnchant
}

type FWeaponMasteryReset struct {
	MasteryType cms.EWeaponMasteryType
	ItemDiff    []co.FItem
}

func (this *FWeaponMasteryReset) PacketType() EL2cType {
	return L2cWeaponMasteryReset
}

type FHeroMasekiAlchemyStartCreate struct {
}

func (this *FHeroMasekiAlchemyStartCreate) PacketType() EL2cType {
	return L2cHeroMasekiAlchemyStartCreate
}

type FHeroMasekiAlchemyFinishCreate struct {
	ItemStatus []co.FItem
}

func (this *FHeroMasekiAlchemyFinishCreate) PacketType() EL2cType {
	return L2cHeroMasekiAlchemyFinishCreate
}

type FHeroMasekiAlchemyEnchant struct {
	ItemStatus []co.FItem
}

func (this *FHeroMasekiAlchemyEnchant) PacketType() EL2cType {
	return L2cHeroMasekiAlchemyEnchant
}

type FHeroLumiSetPresetName struct {
	Preset int32
	Name   string
}

func (this *FHeroLumiSetPresetName) PacketType() EL2cType {
	return L2cHeroLumiSetPresetName
}

type FHeroLumiGazua struct {
	LumiLv     co.FLumiLv
	LumiPreset co.FLumiPreset
	ItemDiff   []co.FItem
	TrackDiff  co.FTrackDiff
}

func (this *FHeroLumiGazua) PacketType() EL2cType {
	return L2cHeroLumiGazua
}

type FHeroLumiChangeLock struct {
	Preset    int32
	SlotIndex int32
	Locked    bool
}

func (this *FHeroLumiChangeLock) PacketType() EL2cType {
	return L2cHeroLumiChangeLock
}

type FHeroLumiGetLvReward struct {
	LumiLv   co.FLumiLv
	ItemDiff []co.FItem
}

func (this *FHeroLumiGetLvReward) PacketType() EL2cType {
	return L2cHeroLumiGetLvReward
}

type FHeroCollectionUnlock struct {
	ItemStatus []co.FItem
}

func (this *FHeroCollectionUnlock) PacketType() EL2cType {
	return L2cHeroCollectionUnlock
}

type FHeroCollectionEnchantStar struct {
	ItemStatus []co.FItem
}

func (this *FHeroCollectionEnchantStar) PacketType() EL2cType {
	return L2cHeroCollectionEnchantStar
}

type FHeroCollectionEnchantLv struct {
	ItemStatus []co.FItem
}

func (this *FHeroCollectionEnchantLv) PacketType() EL2cType {
	return L2cHeroCollectionEnchantLv
}

type FPvpArenaRegister struct {
	RegServer co.FRegServer
}

func (this *FPvpArenaRegister) PacketType() EL2cType {
	return L2cPvpArenaRegister
}

type FPvpArenaHome struct {
	RegServer               co.FRegServer
	PreSettlementMarginSec  int32
	PostSettlementMarginSec int32
	PvpAttackMults          co.FPvpAttackMults
}

func (this *FPvpArenaHome) PacketType() EL2cType {
	return L2cPvpArenaHome
}

type FPvpArenaGetCandidates struct {
	TopTimeUs cms.FI64Id
}

func (this *FPvpArenaGetCandidates) PacketType() EL2cType {
	return L2cPvpArenaGetCandidates
}

type FPvpArenaEnter struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
	UserId    cms.FUserId
	Basic     co.FLookupBasic
	Mate      co.FLookupMate
}

func (this *FPvpArenaEnter) PacketType() EL2cType {
	return L2cPvpArenaEnter
}

type FPvpArenaWin struct {
	UserId     cms.FUserId
	ItemStatus []co.FItem
}

func (this *FPvpArenaWin) PacketType() EL2cType {
	return L2cPvpArenaWin
}

type FPvpArenaLose struct {
	UserId     cms.FUserId
	ItemStatus []co.FItem
}

func (this *FPvpArenaLose) PacketType() EL2cType {
	return L2cPvpArenaLose
}

type FTrackAchievementReward struct {
	ItemDiff []co.FItem
	Lv       int32
}

func (this *FTrackAchievementReward) PacketType() EL2cType {
	return L2cTrackAchievementReward
}

type FTrackDayMissionGetClearReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackDayMissionGetClearReward) PacketType() EL2cType {
	return L2cTrackDayMissionGetClearReward
}

type FTrackEventGazua struct {
	ItemDiff []co.FItem
}

func (this *FTrackEventGazua) PacketType() EL2cType {
	return L2cTrackEventGazua
}

type FTrackEventSelectSummonItem struct {
}

func (this *FTrackEventSelectSummonItem) PacketType() EL2cType {
	return L2cTrackEventSelectSummonItem
}

type FTrackEventGetSummonAccReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackEventGetSummonAccReward) PacketType() EL2cType {
	return L2cTrackEventGetSummonAccReward
}

type FTrackEventPassDeposit struct {
	TrackDiff co.FTrackDiff
	ItemDiff  []co.FItem
}

func (this *FTrackEventPassDeposit) PacketType() EL2cType {
	return L2cTrackEventPassDeposit
}

type FTrackFestivalReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackFestivalReward) PacketType() EL2cType {
	return L2cTrackFestivalReward
}

type FTrackGuideQuestReward struct {
	Rewarded bool
	ItemDiff []co.FItem
}

func (this *FTrackGuideQuestReward) PacketType() EL2cType {
	return L2cTrackGuideQuestReward
}

type FTrackHuntWantedQuestReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackHuntWantedQuestReward) PacketType() EL2cType {
	return L2cTrackHuntWantedQuestReward
}

type FTrackPassGetAccReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackPassGetAccReward) PacketType() EL2cType {
	return L2cTrackPassGetAccReward
}

type FTrackPassGetReward struct {
	LastRewardedLv int32
	ItemDiff       []co.FItem
}

func (this *FTrackPassGetReward) PacketType() EL2cType {
	return L2cTrackPassGetReward
}

type FTrackPassRewardQuest struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FTrackPassRewardQuest) PacketType() EL2cType {
	return L2cTrackPassRewardQuest
}

type FTrackQuestReward struct {
	ItemDiff  []co.FItem
	TrackDiff co.FTrackDiff
}

func (this *FTrackQuestReward) PacketType() EL2cType {
	return L2cTrackQuestReward
}

type FTrackQuestGetAccReward struct {
	ItemDiff []co.FItem
}

func (this *FTrackQuestGetAccReward) PacketType() EL2cType {
	return L2cTrackQuestGetAccReward
}

type FTrackCouponRedeem struct {
	RedeemCode string
	ItemDiff   []co.FItem
}

func (this *FTrackCouponRedeem) PacketType() EL2cType {
	return L2cTrackCouponRedeem
}

type FTrackStatus struct {
	DailyResetTimer int32
	PlayTracks      []co.FPlayTrack
	RegServer       co.FRegServer
}

func (this *FTrackStatus) PacketType() EL2cType {
	return L2cTrackStatus
}
