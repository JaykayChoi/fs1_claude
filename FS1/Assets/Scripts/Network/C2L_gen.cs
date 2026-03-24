using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.C2L
{
    public static class C2lProtocol
    {
        public const int Version = 5;
    }
    public enum EC2lType
    {
    EmailLoginAuto = 0,
    EmailLogin = 1,
    EmailLoginConfirm = 2,
    EmailLink = 3,
    EmailLinkConfirm = 4,
    AppleLogin = 5,
    AppleLoginAuto = 6,
    AppleLink = 7,
    AppleRelink = 8,
    AuthChangeServer = 9,
    AuthGetUsers = 10,
    GoogleLogin = 11,
    GoogleLoginAuto = 12,
    GoogleLink = 13,
    GoogleRelink = 14,
    DevLogin = 15,
    GuestLogin = 16,
    Verify = 17,
    Logout = 18,
    DeleteAccount = 19,
    Ping = 20,
    RegisterNickname = 21,
    ChangeNickname = 22,
    RegisterChat = 23,
    ChangeProfile = 24,
    GetServersForComeback = 25,
    ConfirmServerForComeback = 26,
    ServiceStatus = 27,
    CheatItem = 28,
    CheatNewUniqueItem = 29,
    CheatDelUniqueItem = 30,
    CheatNewSeasonPass = 31,
    CheatDarkLvUp = 32,
    CheatAdvGoTo = 33,
    CheatClearHunt = 34,
    CheatCompletePassQuest = 35,
    CheatCompleteQuest = 36,
    CheatFinishHunt = 37,
    CheatMail = 38,
    CheatGuideQuestGoTo = 39,
    CheatDayMissionOpenAll = 40,
    CheatServerAge = 41,
    CheatSetBoolVar = 42,
    CheatResetContent = 43,
    CheatRefreshContent = 44,
    CheatWasSetExp = 45,
    CheatWasSetPity = 46,
    CheatLumiSetExp = 47,
    CheatMaCompleteCreate = 48,
    CheatMaFinishCreate = 49,
    CheatMaEnchant = 50,
    CheatJobCompleteQuest = 51,
    CheatEventStepForward = 52,
    CheatMateAcademyLv = 53,
    AdvStatus = 54,
    AdvCreate = 55,
    AdvWin = 56,
    AdvLose = 57,
    AdvMoveTo = 58,
    AdvEncounterAreaBoss = 59,
    AdvChallengeAreaBoss = 60,
    AdvSummonAreaBoss = 61,
    AdvWinAreaBoss = 62,
    AdvLoseAreaBoss = 63,
    DgStatus = 64,
    DgStartTraining = 65,
    DgBoostTraining = 66,
    DgInstantFinishTraining = 67,
    DgFinishTraining = 68,
    DgEnterAnt = 69,
    DgEnterEvent = 70,
    DgGuildRaidStatus = 71,
    DgFetchGuildRaidClearRewards = 72,
    DgEnterGuildRaid = 73,
    DgEndGuildRaid = 74,
    DgEnterMain = 75,
    DgWinAnt = 76,
    DgWinEvent = 77,
    DgWinMain = 78,
    DgSweepAnt = 79,
    DgSweepEvent = 80,
    DgSweepMain = 81,
    DgLoseAnt = 82,
    DgLoseEvent = 83,
    DgLoseMain = 84,
    DgStartReyjaPlay = 85,
    DgEnterEventRaid = 86,
    DgEnterMainRaid = 87,
    DgEndEventRaid = 88,
    DgEndMainRaid = 89,
    DgEndReyjaPlay = 90,
    DgEndFreyja = 91,
    DgEstimateFreyjaRewards = 92,
    DgConfirmFreyjaRewards = 93,
    DgBuyFacility = 94,
    DgEnchantFacility = 95,
    DgEnchantShelter = 96,
    DgJoinAntCamping = 97,
    DgAntRewards = 98,
    DgEstimateAntCampingRewards = 99,
    DgConfirmAntCampingRewards = 100,
    DgMainConvertAdTicket = 101,
    EquipEnchant = 102,
    EquipEnchantWithCommon = 103,
    EquipMaxLvEnchant = 104,
    EquipRewards = 105,
    EquipSet = 106,
    EquipUnset = 107,
    HeroStatus = 108,
    ItemStatus = 109,
    ItemCombine = 110,
    ItemChangeLock = 111,
    ItemEnchantOpt = 112,
    ItemDpTransform = 113,
    ItemCancelDpTransform = 114,
    ItemUnbox = 115,
    MateStatus = 116,
    MateSetPresetName = 117,
    MateSetPresetFlag = 118,
    MateSetPresetSlots = 119,
    MateWearCos = 120,
    MateBuyCos = 121,
    MateSetSpCoolSec = 122,
    MateSetPlacement = 123,
    MateLearnSkill = 124,
    MateEnchantSkill = 125,
    MateResetSkill = 126,
    MateResetSkillAll = 127,
    MateSetSkillSlot = 128,
    MateUnsetSkillSlot = 129,
    MateEnchantGear = 130,
    MateResetGear = 131,
    MateResetGearAll = 132,
    MateEnchant = 133,
    MateEnchantMaxLv = 134,
    MateCommonLvUp = 135,
    MateDuelLvUp = 136,
    HuntStatus = 137,
    HuntCreate = 138,
    HuntChange = 139,
    HuntWin = 140,
    HuntLose = 141,
    HuntPause = 142,
    HuntResume = 143,
    HuntTrain = 144,
    MailStatus = 145,
    MailReceiveAllItems = 146,
    MailReceiveItems = 147,
    MailDelete = 148,
    SummonStatus = 149,
    SummonWasGazua = 150,
    SummonWasExchange = 151,
    SummonGlobalGazua = 152,
    SummonGlobalSelectSummonItem = 153,
    ShopHotDealOpen = 154,
    ShopDominoDealOpen = 155,
    ShopStatus = 156,
    ShopBuy = 157,
    CheckInStatus = 158,
    CheckInGetDailyReward = 159,
    CheckInGetOnlineReward = 160,
    CheckInGetOnlineAdReward = 161,
    CheckInGetOfflineAdReward = 162,
    CheckInSpinRoulette = 163,
    JobStatus = 164,
    JobRewardQuest = 165,
    JobPromote = 166,
    JobReset = 167,
    JobOpenAwak = 168,
    JobEnchantAwak = 169,
    JobExchangeAwak = 170,
    PresetSetCpSubType = 171,
    PresetSetCpContent = 172,
    PresetSetCpName = 173,
    PresetSetMasekiName = 174,
    PresetBindMaseki = 175,
    PresetUnbindMaseki = 176,
    PresetDecomposeMaseki = 177,
    SkillEnchant = 178,
    SkillMaxLvEnchant = 179,
    SkillSetPreset = 180,
    SkillSetPresetName = 181,
    SkillUnsetPresetName = 182,
    SkillRewards = 183,
    SocialBattlefieldGetHistory = 184,
    SocialBattlefieldStatus = 185,
    SocialBattlefieldZoneStatus = 186,
    SocialBattlefieldTryPlace = 187,
    SocialBattlefieldApplyResult = 188,
    SocialBattlefieldWithdrawMate = 189,
    SocialRegisterRanking = 190,
    SocialGetAdvRanking = 191,
    SocialGetAntRanking = 192,
    SocialGetDgMainRanking = 193,
    SocialGetGuildRaidUserRanking = 194,
    SocialGetEventRanking = 195,
    SocialGetFestivalRanking = 196,
    SocialGetFestivalStageRanking = 197,
    SocialGetArenaRanking = 198,
    SocialGuildApprove = 199,
    SocialGuildBulkBuy = 200,
    SocialGuildBulkGetCashback = 201,
    SocialGuildBulkNego = 202,
    SocialGuildChangeJoinPolicy = 203,
    SocialGuildChangeMaster = 204,
    SocialGuildChangeNotice = 205,
    SocialGuildChangeVice = 206,
    SocialGuildCreate = 207,
    SocialGuildDisband = 208,
    SocialGuildDonate = 209,
    SocialGuildGetContribs = 210,
    SocialGuildGetNotice = 211,
    SocialGuildJoin = 212,
    SocialGuildKick = 213,
    SocialGuildLeave = 214,
    SocialLookupGuild = 215,
    SocialGuildGetRanking = 216,
    SocialGuildGetMemberRanking = 217,
    SocialGuildRecommend = 218,
    SocialGuildRename = 219,
    SocialGuildChangeEmblem = 220,
    SocialGuildReject = 221,
    SocialGuildSearch = 222,
    SocialGuildStatus = 223,
    SocialFriendAccept = 224,
    SocialLookupPlayer = 225,
    SocialLookupPlayerByNickname = 226,
    SocialTranslateChat = 227,
    TalentCreate = 228,
    TalentCreateAuto = 229,
    TalentCreateAutoSet = 230,
    TalentConfirm = 231,
    TalentDarkLvUp = 232,
    TalentPresetNameSet = 233,
    TalentPresetNameUnset = 234,
    WeaponMasteryEnchant = 235,
    WeaponMasteryReset = 236,
    HeroMasekiAlchemyStartCreate = 237,
    HeroMasekiAlchemyFinishCreate = 238,
    HeroMasekiAlchemyEnchant = 239,
    HeroLumiSetPresetName = 240,
    HeroLumiGazua = 241,
    HeroLumiChangeLock = 242,
    HeroLumiGetLvReward = 243,
    HeroCollectionUnlock = 244,
    HeroCollectionEnchantStar = 245,
    HeroCollectionEnchantLv = 246,
    PvpArenaRegister = 247,
    PvpArenaHome = 248,
    PvpArenaGetCandidates = 249,
    PvpArenaEnter = 250,
    PvpArenaWin = 251,
    PvpArenaLose = 252,
    TrackAchievementReward = 253,
    TrackDayMissionGetClearReward = 254,
    TrackEventGazua = 255,
    TrackEventSelectSummonItem = 256,
    TrackEventGetSummonAccReward = 257,
    TrackEventPassDeposit = 258,
    TrackFestivalReward = 259,
    TrackGuideQuestReward = 260,
    TrackHuntWantedQuestReward = 261,
    TrackPassGetAccReward = 262,
    TrackPassGetReward = 263,
    TrackPassRewardQuest = 264,
    TrackQuestReward = 265,
    TrackQuestGetAccReward = 266,
    TrackCouponRedeem = 267,
    TrackStatus = 268,
    }

    public static class EC2lTypeExtensions
    {
        public const int Max = 269;

        public static bool IsValid(this EC2lType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IC2lPacket
    {
        EC2lType PacketType();
    }
    [Serializable]
    public class EmailLoginAuto : IC2lPacket
    {
        public string AccessToken { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EmailLoginAuto;
        }
    }
    
    [Serializable]
    public class EmailLogin : IC2lPacket
    {
        public string Email { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EmailLogin;
        }
    }
    
    [Serializable]
    public class EmailLoginConfirm : IC2lPacket
    {
        public string Email { get; set; }
        public string Code { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EmailLoginConfirm;
        }
    }
    
    [Serializable]
    public class EmailLink : IC2lPacket
    {
        public string Email { get; set; }
        public EClientLanguage Lang { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EmailLink;
        }
    }
    
    [Serializable]
    public class EmailLinkConfirm : IC2lPacket
    {
        public string Email { get; set; }
        public string Code { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EmailLinkConfirm;
        }
    }
    
    [Serializable]
    public class AppleLogin : IC2lPacket
    {
        public string IdToken { get; set; }
        public string Credential { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AppleLogin;
        }
    }
    
    [Serializable]
    public class AppleLoginAuto : IC2lPacket
    {
        public string AccessToken { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AppleLoginAuto;
        }
    }
    
    [Serializable]
    public class AppleLink : IC2lPacket
    {
        public string IdToken { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AppleLink;
        }
    }
    
    [Serializable]
    public class AppleRelink : IC2lPacket
    {
        public string IdToken { get; set; }
        public AccountId AccountId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AppleRelink;
        }
    }
    
    [Serializable]
    public class AuthChangeServer : IC2lPacket
    {
        public ServerId ServerId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AuthChangeServer;
        }
    }
    
    [Serializable]
    public class AuthGetUsers : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.AuthGetUsers;
        }
    }
    
    [Serializable]
    public class GoogleLogin : IC2lPacket
    {
        public string IdToken { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.GoogleLogin;
        }
    }
    
    [Serializable]
    public class GoogleLoginAuto : IC2lPacket
    {
        public string AccessToken { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.GoogleLoginAuto;
        }
    }
    
    [Serializable]
    public class GoogleLink : IC2lPacket
    {
        public string IdToken { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.GoogleLink;
        }
    }
    
    [Serializable]
    public class GoogleRelink : IC2lPacket
    {
        public string IdToken { get; set; }
        public AccountId AccountId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.GoogleRelink;
        }
    }
    
    [Serializable]
    public class DevLogin : IC2lPacket
    {
        public string Account { get; set; }
        public string Password { get; set; }
        public string Credential { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DevLogin;
        }
    }
    
    [Serializable]
    public class GuestLogin : IC2lPacket
    {
        public string Credential { get; set; }
        public LoginClient Client { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.GuestLogin;
        }
    }
    
    [Serializable]
    public class Verify : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.Verify;
        }
    }
    
    [Serializable]
    public class Logout : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.Logout;
        }
    }
    
    [Serializable]
    public class DeleteAccount : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DeleteAccount;
        }
    }
    
    [Serializable]
    public class Ping : IC2lPacket
    {
        public I64Id CurrentUs { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.Ping;
        }
    }
    
    [Serializable]
    public class RegisterNickname : IC2lPacket
    {
        public string Nickname { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.RegisterNickname;
        }
    }
    
    [Serializable]
    public class ChangeNickname : IC2lPacket
    {
        public string Nickname { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ChangeNickname;
        }
    }
    
    [Serializable]
    public class RegisterChat : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.RegisterChat;
        }
    }
    
    [Serializable]
    public class ChangeProfile : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.ChangeProfile;
        }
    }
    
    [Serializable]
    public class GetServersForComeback : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.GetServersForComeback;
        }
    }
    
    [Serializable]
    public class ConfirmServerForComeback : IC2lPacket
    {
        public bool IsEventApplied { get; set; }
        public ServerId ServerId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ConfirmServerForComeback;
        }
    }
    
    [Serializable]
    public class ServiceStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.ServiceStatus;
        }
    }
    
    [Serializable]
    public class CheatItem : IC2lPacket
    {
        public ItemNo No { get; set; }
        public I64Id Amount { get; set; }
        public int Lv { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatItem;
        }
    }
    
    [Serializable]
    public class CheatNewUniqueItem : IC2lPacket
    {
        public ItemNo No { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatNewUniqueItem;
        }
    }
    
    [Serializable]
    public class CheatDelUniqueItem : IC2lPacket
    {
        public ItemId Id { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatDelUniqueItem;
        }
    }
    
    [Serializable]
    public class CheatNewSeasonPass : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatNewSeasonPass;
        }
    }
    
    [Serializable]
    public class CheatDarkLvUp : IC2lPacket
    {
        public int Lv { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatDarkLvUp;
        }
    }
    
    [Serializable]
    public class CheatAdvGoTo : IC2lPacket
    {
        public int Difficulty { get; set; }
        public int AreaSeq { get; set; }
        public int StageSeq { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatAdvGoTo;
        }
    }
    
    [Serializable]
    public class CheatClearHunt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatClearHunt;
        }
    }
    
    [Serializable]
    public class CheatCompletePassQuest : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatCompletePassQuest;
        }
    }
    
    [Serializable]
    public class CheatCompleteQuest : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatCompleteQuest;
        }
    }
    
    [Serializable]
    public class CheatFinishHunt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatFinishHunt;
        }
    }
    
    [Serializable]
    public class CheatMail : IC2lPacket
    {
        public int MailNo { get; set; }
        public int SendCnt { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatMail;
        }
    }
    
    [Serializable]
    public class CheatGuideQuestGoTo : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatGuideQuestGoTo;
        }
    }
    
    [Serializable]
    public class CheatDayMissionOpenAll : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatDayMissionOpenAll;
        }
    }
    
    [Serializable]
    public class CheatServerAge : IC2lPacket
    {
        public ServerId ServerId { get; set; }
        public int Age { get; set; }
        public int DelaySec { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatServerAge;
        }
    }
    
    [Serializable]
    public class CheatSetBoolVar : IC2lPacket
    {
        public string Var { get; set; }
        public bool On { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatSetBoolVar;
        }
    }
    
    [Serializable]
    public class CheatResetContent : IC2lPacket
    {
        public EResetContent Content { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatResetContent;
        }
    }
    
    [Serializable]
    public class CheatRefreshContent : IC2lPacket
    {
        public EResetContent Content { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatRefreshContent;
        }
    }
    
    [Serializable]
    public class CheatWasSetExp : IC2lPacket
    {
        public int Exp { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatWasSetExp;
        }
    }
    
    [Serializable]
    public class CheatWasSetPity : IC2lPacket
    {
        public int PityLv { get; set; }
        public int PityCount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatWasSetPity;
        }
    }
    
    [Serializable]
    public class CheatLumiSetExp : IC2lPacket
    {
        public int Exp { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatLumiSetExp;
        }
    }
    
    [Serializable]
    public class CheatMaCompleteCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatMaCompleteCreate;
        }
    }
    
    [Serializable]
    public class CheatMaFinishCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatMaFinishCreate;
        }
    }
    
    [Serializable]
    public class CheatMaEnchant : IC2lPacket
    {
        public int Grade { get; set; }
        public int Lv { get; set; }
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatMaEnchant;
        }
    }
    
    [Serializable]
    public class CheatJobCompleteQuest : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheatJobCompleteQuest;
        }
    }
    
    [Serializable]
    public class CheatEventStepForward : IC2lPacket
    {
        public int DelaySec { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatEventStepForward;
        }
    }
    
    [Serializable]
    public class CheatMateAcademyLv : IC2lPacket
    {
        public int Lv { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheatMateAcademyLv;
        }
    }
    
    [Serializable]
    public class AdvStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.AdvStatus;
        }
    }
    
    [Serializable]
    public class AdvCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.AdvCreate;
        }
    }
    
    [Serializable]
    public class AdvWin : IC2lPacket
    {
        public bool Stay { get; set; }
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public bool RepeatArea { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvWin;
        }
    }
    
    [Serializable]
    public class AdvLose : IC2lPacket
    {
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public bool RepeatArea { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvLose;
        }
    }
    
    [Serializable]
    public class AdvMoveTo : IC2lPacket
    {
        public int Difficulty { get; set; }
        public bool GoToLast { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvMoveTo;
        }
    }
    
    [Serializable]
    public class AdvEncounterAreaBoss : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.AdvEncounterAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvChallengeAreaBoss : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.AdvChallengeAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvSummonAreaBoss : IC2lPacket
    {
        public int RepeatCount { get; set; }
        public int DropMult { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvSummonAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvWinAreaBoss : IC2lPacket
    {
        public bool Stay { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvWinAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvLoseAreaBoss : IC2lPacket
    {
        public bool IsCanceled { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.AdvLoseAreaBoss;
        }
    }
    
    [Serializable]
    public class DgStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgStatus;
        }
    }
    
    [Serializable]
    public class DgStartTraining : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgStartTraining;
        }
    }
    
    [Serializable]
    public class DgBoostTraining : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgBoostTraining;
        }
    }
    
    [Serializable]
    public class DgInstantFinishTraining : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgInstantFinishTraining;
        }
    }
    
    [Serializable]
    public class DgFinishTraining : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgFinishTraining;
        }
    }
    
    [Serializable]
    public class DgEnterAnt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterAnt;
        }
    }
    
    [Serializable]
    public class DgEnterEvent : IC2lPacket
    {
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterEvent;
        }
    }
    
    [Serializable]
    public class DgGuildRaidStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgGuildRaidStatus;
        }
    }
    
    [Serializable]
    public class DgFetchGuildRaidClearRewards : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgFetchGuildRaidClearRewards;
        }
    }
    
    [Serializable]
    public class DgEnterGuildRaid : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public int WeeklyResetCounter { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterGuildRaid;
        }
    }
    
    [Serializable]
    public class DgEndGuildRaid : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public int WeeklyResetCounter { get; set; }
        public double Damage { get; set; }
        public bool KilledByMe { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEndGuildRaid;
        }
    }
    
    [Serializable]
    public class DgEnterMain : IC2lPacket
    {
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterMain;
        }
    }
    
    [Serializable]
    public class DgWinAnt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgWinAnt;
        }
    }
    
    [Serializable]
    public class DgWinEvent : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgWinEvent;
        }
    }
    
    [Serializable]
    public class DgWinMain : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgWinMain;
        }
    }
    
    [Serializable]
    public class DgSweepAnt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgSweepAnt;
        }
    }
    
    [Serializable]
    public class DgSweepEvent : IC2lPacket
    {
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgSweepEvent;
        }
    }
    
    [Serializable]
    public class DgSweepMain : IC2lPacket
    {
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgSweepMain;
        }
    }
    
    [Serializable]
    public class DgLoseAnt : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgLoseAnt;
        }
    }
    
    [Serializable]
    public class DgLoseEvent : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgLoseEvent;
        }
    }
    
    [Serializable]
    public class DgLoseMain : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgLoseMain;
        }
    }
    
    [Serializable]
    public class DgStartReyjaPlay : IC2lPacket
    {
        public I64Id StartedUs { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgStartReyjaPlay;
        }
    }
    
    [Serializable]
    public class DgEnterEventRaid : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterEventRaid;
        }
    }
    
    [Serializable]
    public class DgEnterMainRaid : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEnterMainRaid;
        }
    }
    
    [Serializable]
    public class DgEndEventRaid : IC2lPacket
    {
        public int BossLv { get; set; }
        public double Damage { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEndEventRaid;
        }
    }
    
    [Serializable]
    public class DgEndMainRaid : IC2lPacket
    {
        public int BossLv { get; set; }
        public double Damage { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEndMainRaid;
        }
    }
    
    [Serializable]
    public class DgEndReyjaPlay : IC2lPacket
    {
        public int RewardCount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEndReyjaPlay;
        }
    }
    
    [Serializable]
    public class DgEndFreyja : IC2lPacket
    {
        public int BossLv { get; set; }
        public double Damage { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEndFreyja;
        }
    }
    
    [Serializable]
    public class DgEstimateFreyjaRewards : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEstimateFreyjaRewards;
        }
    }
    
    [Serializable]
    public class DgConfirmFreyjaRewards : IC2lPacket
    {
        public bool ReceiveAll { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgConfirmFreyjaRewards;
        }
    }
    
    [Serializable]
    public class DgBuyFacility : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgBuyFacility;
        }
    }
    
    [Serializable]
    public class DgEnchantFacility : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEnchantFacility;
        }
    }
    
    [Serializable]
    public class DgEnchantShelter : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgEnchantShelter;
        }
    }
    
    [Serializable]
    public class DgJoinAntCamping : IC2lPacket
    {
        public int Slot { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgJoinAntCamping;
        }
    }
    
    [Serializable]
    public class DgAntRewards : IC2lPacket
    {
        public int QuestState { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgAntRewards;
        }
    }
    
    [Serializable]
    public class DgEstimateAntCampingRewards : IC2lPacket
    {
        public int Slot { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgEstimateAntCampingRewards;
        }
    }
    
    [Serializable]
    public class DgConfirmAntCampingRewards : IC2lPacket
    {
        public List<int> Slots { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.DgConfirmAntCampingRewards;
        }
    }
    
    [Serializable]
    public class DgMainConvertAdTicket : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.DgMainConvertAdTicket;
        }
    }
    
    [Serializable]
    public class EquipEnchant : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EquipEnchant;
        }
    }
    
    [Serializable]
    public class EquipEnchantWithCommon : IC2lPacket
    {
        public ItemId ItemId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EquipEnchantWithCommon;
        }
    }
    
    [Serializable]
    public class EquipMaxLvEnchant : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EquipMaxLvEnchant;
        }
    }
    
    [Serializable]
    public class EquipRewards : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.EquipRewards;
        }
    }
    
    [Serializable]
    public class EquipSet : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.EquipSet;
        }
    }
    
    [Serializable]
    public class EquipUnset : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.EquipUnset;
        }
    }
    
    [Serializable]
    public class HeroStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroStatus;
        }
    }
    
    [Serializable]
    public class ItemStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.ItemStatus;
        }
    }
    
    [Serializable]
    public class ItemCombine : IC2lPacket
    {
        public int Recipe { get; set; }
        public int TryCnt { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemCombine;
        }
    }
    
    [Serializable]
    public class ItemChangeLock : IC2lPacket
    {
        public ItemId ItemId { get; set; }
        public bool Locked { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemChangeLock;
        }
    }
    
    [Serializable]
    public class ItemEnchantOpt : IC2lPacket
    {
        public ItemId ItemId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemEnchantOpt;
        }
    }
    
    [Serializable]
    public class ItemDpTransform : IC2lPacket
    {
        public ItemNo ItemNo { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemDpTransform;
        }
    }
    
    [Serializable]
    public class ItemCancelDpTransform : IC2lPacket
    {
        public ItemNo ItemNo { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemCancelDpTransform;
        }
    }
    
    [Serializable]
    public class ItemUnbox : IC2lPacket
    {
        public ItemNo FromItemNo { get; set; }
        public int FromAmount { get; set; }
        public ItemNo ToItemNo { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ItemUnbox;
        }
    }
    
    [Serializable]
    public class MateStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateStatus;
        }
    }
    
    [Serializable]
    public class MateSetPresetName : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetPresetName;
        }
    }
    
    [Serializable]
    public class MateSetPresetFlag : IC2lPacket
    {
        public int Preset { get; set; }
        public short Flag { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetPresetFlag;
        }
    }
    
    [Serializable]
    public class MateSetPresetSlots : IC2lPacket
    {
        public int Preset { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetPresetSlots;
        }
    }
    
    [Serializable]
    public class MateWearCos : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateWearCos;
        }
    }
    
    [Serializable]
    public class MateBuyCos : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateBuyCos;
        }
    }
    
    [Serializable]
    public class MateSetSpCoolSec : IC2lPacket
    {
        public int SpCoolSec { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetSpCoolSec;
        }
    }
    
    [Serializable]
    public class MateSetPlacement : IC2lPacket
    {
        public int Placement { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetPlacement;
        }
    }
    
    [Serializable]
    public class MateLearnSkill : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateLearnSkill;
        }
    }
    
    [Serializable]
    public class MateEnchantSkill : IC2lPacket
    {
        public ItemId ItemId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateEnchantSkill;
        }
    }
    
    [Serializable]
    public class MateResetSkill : IC2lPacket
    {
        public ItemId ItemId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateResetSkill;
        }
    }
    
    [Serializable]
    public class MateResetSkillAll : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateResetSkillAll;
        }
    }
    
    [Serializable]
    public class MateSetSkillSlot : IC2lPacket
    {
        public int Slot { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateSetSkillSlot;
        }
    }
    
    [Serializable]
    public class MateUnsetSkillSlot : IC2lPacket
    {
        public int Slot { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateUnsetSkillSlot;
        }
    }
    
    [Serializable]
    public class MateEnchantGear : IC2lPacket
    {
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateEnchantGear;
        }
    }
    
    [Serializable]
    public class MateResetGear : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateResetGear;
        }
    }
    
    [Serializable]
    public class MateResetGearAll : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateResetGearAll;
        }
    }
    
    [Serializable]
    public class MateEnchant : IC2lPacket
    {
        public bool UseCommonItem { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateEnchant;
        }
    }
    
    [Serializable]
    public class MateEnchantMaxLv : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MateEnchantMaxLv;
        }
    }
    
    [Serializable]
    public class MateCommonLvUp : IC2lPacket
    {
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateCommonLvUp;
        }
    }
    
    [Serializable]
    public class MateDuelLvUp : IC2lPacket
    {
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MateDuelLvUp;
        }
    }
    
    [Serializable]
    public class HuntStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntStatus;
        }
    }
    
    [Serializable]
    public class HuntCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntCreate;
        }
    }
    
    [Serializable]
    public class HuntChange : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntChange;
        }
    }
    
    [Serializable]
    public class HuntWin : IC2lPacket
    {
        public bool Finish { get; set; }
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HuntWin;
        }
    }
    
    [Serializable]
    public class HuntLose : IC2lPacket
    {
        public bool Finish { get; set; }
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HuntLose;
        }
    }
    
    [Serializable]
    public class HuntPause : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntPause;
        }
    }
    
    [Serializable]
    public class HuntResume : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntResume;
        }
    }
    
    [Serializable]
    public class HuntTrain : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HuntTrain;
        }
    }
    
    [Serializable]
    public class MailStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MailStatus;
        }
    }
    
    [Serializable]
    public class MailReceiveAllItems : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MailReceiveAllItems;
        }
    }
    
    [Serializable]
    public class MailReceiveItems : IC2lPacket
    {
        public MailId MailId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.MailReceiveItems;
        }
    }
    
    [Serializable]
    public class MailDelete : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.MailDelete;
        }
    }
    
    [Serializable]
    public class SummonStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SummonStatus;
        }
    }
    
    [Serializable]
    public class SummonWasGazua : IC2lPacket
    {
        public int ResetCounter { get; set; }
        public int BtnCount { get; set; }
        public int CostAmount { get; set; }
        public int CostAmount2 { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SummonWasGazua;
        }
    }
    
    [Serializable]
    public class SummonWasExchange : IC2lPacket
    {
        public int ResetCounter { get; set; }
        public StackDropItem From { get; set; }
        public StackDropItem To { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SummonWasExchange;
        }
    }
    
    [Serializable]
    public class SummonGlobalGazua : IC2lPacket
    {
        public ItemNo CostItemNo { get; set; }
        public int CostAmount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SummonGlobalGazua;
        }
    }
    
    [Serializable]
    public class SummonGlobalSelectSummonItem : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SummonGlobalSelectSummonItem;
        }
    }
    
    [Serializable]
    public class ShopHotDealOpen : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.ShopHotDealOpen;
        }
    }
    
    [Serializable]
    public class ShopDominoDealOpen : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.ShopDominoDealOpen;
        }
    }
    
    [Serializable]
    public class ShopStatus : IC2lPacket
    {
        public List<IapPurchaseInfo> IapPurchaseInfos { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ShopStatus;
        }
    }
    
    [Serializable]
    public class ShopBuy : IC2lPacket
    {
        public int ResetCounter { get; set; }
        public int FromBuyCount { get; set; }
        public int ToBuyCount { get; set; }
        public IapReceipt IapReceipt { get; set; }
        public bool UseDiamond { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.ShopBuy;
        }
    }
    
    [Serializable]
    public class CheckInStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheckInStatus;
        }
    }
    
    [Serializable]
    public class CheckInGetDailyReward : IC2lPacket
    {
        public int ResetCounter { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.CheckInGetDailyReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOnlineReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheckInGetOnlineReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOnlineAdReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheckInGetOnlineAdReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOfflineAdReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheckInGetOfflineAdReward;
        }
    }
    
    [Serializable]
    public class CheckInSpinRoulette : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.CheckInSpinRoulette;
        }
    }
    
    [Serializable]
    public class JobStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobStatus;
        }
    }
    
    [Serializable]
    public class JobRewardQuest : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobRewardQuest;
        }
    }
    
    [Serializable]
    public class JobPromote : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobPromote;
        }
    }
    
    [Serializable]
    public class JobReset : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobReset;
        }
    }
    
    [Serializable]
    public class JobOpenAwak : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobOpenAwak;
        }
    }
    
    [Serializable]
    public class JobEnchantAwak : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.JobEnchantAwak;
        }
    }
    
    [Serializable]
    public class JobExchangeAwak : IC2lPacket
    {
        public StackDropItem From { get; set; }
        public StackDropItem To { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.JobExchangeAwak;
        }
    }
    
    [Serializable]
    public class PresetSetCpSubType : IC2lPacket
    {
        public CpSub Sub { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetSetCpSubType;
        }
    }
    
    [Serializable]
    public class PresetSetCpContent : IC2lPacket
    {
        public CpContent Content { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetSetCpContent;
        }
    }
    
    [Serializable]
    public class PresetSetCpName : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetSetCpName;
        }
    }
    
    [Serializable]
    public class PresetSetMasekiName : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetSetMasekiName;
        }
    }
    
    [Serializable]
    public class PresetBindMaseki : IC2lPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public ItemId ItemId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetBindMaseki;
        }
    }
    
    [Serializable]
    public class PresetUnbindMaseki : IC2lPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetUnbindMaseki;
        }
    }
    
    [Serializable]
    public class PresetDecomposeMaseki : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PresetDecomposeMaseki;
        }
    }
    
    [Serializable]
    public class SkillEnchant : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SkillEnchant;
        }
    }
    
    [Serializable]
    public class SkillMaxLvEnchant : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public bool TillEnd { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SkillMaxLvEnchant;
        }
    }
    
    [Serializable]
    public class SkillSetPreset : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SkillSetPreset;
        }
    }
    
    [Serializable]
    public class SkillSetPresetName : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SkillSetPresetName;
        }
    }
    
    [Serializable]
    public class SkillUnsetPresetName : IC2lPacket
    {
        public int Preset { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SkillUnsetPresetName;
        }
    }
    
    [Serializable]
    public class SkillRewards : IC2lPacket
    {
        public List<ItemId> ItemIds { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SkillRewards;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldGetHistory : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldGetHistory;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldStatus;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldZoneStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldZoneStatus;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldTryPlace : IC2lPacket
    {
        public int SpotIndex { get; set; }
        public UserId DefenderUserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldTryPlace;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldApplyResult : IC2lPacket
    {
        public int SpotIndex { get; set; }
        public bool Win { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldApplyResult;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldWithdrawMate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialBattlefieldWithdrawMate;
        }
    }
    
    [Serializable]
    public class SocialRegisterRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialRegisterRanking;
        }
    }
    
    [Serializable]
    public class SocialGetAdvRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetAdvRanking;
        }
    }
    
    [Serializable]
    public class SocialGetAntRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetAntRanking;
        }
    }
    
    [Serializable]
    public class SocialGetDgMainRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetDgMainRanking;
        }
    }
    
    [Serializable]
    public class SocialGetGuildRaidUserRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetGuildRaidUserRanking;
        }
    }
    
    [Serializable]
    public class SocialGetEventRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetEventRanking;
        }
    }
    
    [Serializable]
    public class SocialGetFestivalRanking : IC2lPacket
    {
        public ERankingType RankingType { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetFestivalRanking;
        }
    }
    
    [Serializable]
    public class SocialGetFestivalStageRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetFestivalStageRanking;
        }
    }
    
    [Serializable]
    public class SocialGetArenaRanking : IC2lPacket
    {
        public ERankingType RankingType { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGetArenaRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildApprove : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildApprove;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkBuy : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildBulkBuy;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkGetCashback : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildBulkGetCashback;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkNego : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildBulkNego;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeJoinPolicy : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EGuildJoinPolicy JoinPolicy { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildChangeJoinPolicy;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeMaster : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildChangeMaster;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeNotice : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public string Notice { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildChangeNotice;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeVice : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public UserId AddUserId { get; set; }
        public UserId RemoveUserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildChangeVice;
        }
    }
    
    [Serializable]
    public class SocialGuildCreate : IC2lPacket
    {
        public string GuildName { get; set; }
        public EGuildJoinPolicy JoinPolicy { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildCreate;
        }
    }
    
    [Serializable]
    public class SocialGuildDisband : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildDisband;
        }
    }
    
    [Serializable]
    public class SocialGuildDonate : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildDonate;
        }
    }
    
    [Serializable]
    public class SocialGuildGetContribs : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildGetContribs;
        }
    }
    
    [Serializable]
    public class SocialGuildGetNotice : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildGetNotice;
        }
    }
    
    [Serializable]
    public class SocialGuildJoin : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildJoin;
        }
    }
    
    [Serializable]
    public class SocialGuildKick : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildKick;
        }
    }
    
    [Serializable]
    public class SocialGuildLeave : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildLeave;
        }
    }
    
    [Serializable]
    public class SocialLookupGuild : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialLookupGuild;
        }
    }
    
    [Serializable]
    public class SocialGuildGetRanking : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildGetRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildGetMemberRanking : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildGetMemberRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildRecommend : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildRecommend;
        }
    }
    
    [Serializable]
    public class SocialGuildRename : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildRename;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeEmblem : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildChangeEmblem;
        }
    }
    
    [Serializable]
    public class SocialGuildReject : IC2lPacket
    {
        public GuildId GuildId { get; set; }
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildReject;
        }
    }
    
    [Serializable]
    public class SocialGuildSearch : IC2lPacket
    {
        public string Text { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildSearch;
        }
    }
    
    [Serializable]
    public class SocialGuildStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.SocialGuildStatus;
        }
    }
    
    [Serializable]
    public class SocialFriendAccept : IC2lPacket
    {
        public UserId InvitorUserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialFriendAccept;
        }
    }
    
    [Serializable]
    public class SocialLookupPlayer : IC2lPacket
    {
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialLookupPlayer;
        }
    }
    
    [Serializable]
    public class SocialLookupPlayerByNickname : IC2lPacket
    {
        public string Nickname { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialLookupPlayerByNickname;
        }
    }
    
    [Serializable]
    public class SocialTranslateChat : IC2lPacket
    {
        public string ClientKey { get; set; }
        public string Message { get; set; }
        public EClientLanguage TargetLang { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.SocialTranslateChat;
        }
    }
    
    [Serializable]
    public class TalentCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TalentCreate;
        }
    }
    
    [Serializable]
    public class TalentCreateAuto : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TalentCreateAuto;
        }
    }
    
    [Serializable]
    public class TalentCreateAutoSet : IC2lPacket
    {
        public int Batch { get; set; }
        public TalentAutoCfgProperty Property { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TalentCreateAutoSet;
        }
    }
    
    [Serializable]
    public class TalentConfirm : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TalentConfirm;
        }
    }
    
    [Serializable]
    public class TalentDarkLvUp : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TalentDarkLvUp;
        }
    }
    
    [Serializable]
    public class TalentPresetNameSet : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TalentPresetNameSet;
        }
    }
    
    [Serializable]
    public class TalentPresetNameUnset : IC2lPacket
    {
        public int Preset { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TalentPresetNameUnset;
        }
    }
    
    [Serializable]
    public class WeaponMasteryEnchant : IC2lPacket
    {
        public int MasterySlot { get; set; }
        public int ItemAmount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.WeaponMasteryEnchant;
        }
    }
    
    [Serializable]
    public class WeaponMasteryReset : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.WeaponMasteryReset;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyStartCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroMasekiAlchemyStartCreate;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyFinishCreate : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroMasekiAlchemyFinishCreate;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyEnchant : IC2lPacket
    {
        public int CurGrade { get; set; }
        public int CurLv { get; set; }
        public int CurStep { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HeroMasekiAlchemyEnchant;
        }
    }
    
    [Serializable]
    public class HeroLumiSetPresetName : IC2lPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HeroLumiSetPresetName;
        }
    }
    
    [Serializable]
    public class HeroLumiGazua : IC2lPacket
    {
        public int Preset { get; set; }
        public int NumUnlockedSlots { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HeroLumiGazua;
        }
    }
    
    [Serializable]
    public class HeroLumiChangeLock : IC2lPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public bool Locked { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HeroLumiChangeLock;
        }
    }
    
    [Serializable]
    public class HeroLumiGetLvReward : IC2lPacket
    {
        public int LvToReward { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.HeroLumiGetLvReward;
        }
    }
    
    [Serializable]
    public class HeroCollectionUnlock : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroCollectionUnlock;
        }
    }
    
    [Serializable]
    public class HeroCollectionEnchantStar : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroCollectionEnchantStar;
        }
    }
    
    [Serializable]
    public class HeroCollectionEnchantLv : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.HeroCollectionEnchantLv;
        }
    }
    
    [Serializable]
    public class PvpArenaRegister : IC2lPacket
    {
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaRegister;
        }
    }
    
    [Serializable]
    public class PvpArenaHome : IC2lPacket
    {
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaHome;
        }
    }
    
    [Serializable]
    public class PvpArenaGetCandidates : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaGetCandidates;
        }
    }
    
    [Serializable]
    public class PvpArenaEnter : IC2lPacket
    {
        public UserId UserId { get; set; }
        public bool IsRevenge { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaEnter;
        }
    }
    
    [Serializable]
    public class PvpArenaWin : IC2lPacket
    {
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaWin;
        }
    }
    
    [Serializable]
    public class PvpArenaLose : IC2lPacket
    {
        public UserId UserId { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.PvpArenaLose;
        }
    }
    
    [Serializable]
    public class TrackAchievementReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackAchievementReward;
        }
    }
    
    [Serializable]
    public class TrackDayMissionGetClearReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackDayMissionGetClearReward;
        }
    }
    
    [Serializable]
    public class TrackEventGazua : IC2lPacket
    {
        public ItemNo CostItemNo { get; set; }
        public int CostAmount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TrackEventGazua;
        }
    }
    
    [Serializable]
    public class TrackEventSelectSummonItem : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackEventSelectSummonItem;
        }
    }
    
    [Serializable]
    public class TrackEventGetSummonAccReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackEventGetSummonAccReward;
        }
    }
    
    [Serializable]
    public class TrackEventPassDeposit : IC2lPacket
    {
        public int Amount { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TrackEventPassDeposit;
        }
    }
    
    [Serializable]
    public class TrackFestivalReward : IC2lPacket
    {
        public int Step { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TrackFestivalReward;
        }
    }
    
    [Serializable]
    public class TrackGuideQuestReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackGuideQuestReward;
        }
    }
    
    [Serializable]
    public class TrackHuntWantedQuestReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackHuntWantedQuestReward;
        }
    }
    
    [Serializable]
    public class TrackPassGetAccReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackPassGetAccReward;
        }
    }
    
    [Serializable]
    public class TrackPassGetReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackPassGetReward;
        }
    }
    
    [Serializable]
    public class TrackPassRewardQuest : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackPassRewardQuest;
        }
    }
    
    [Serializable]
    public class TrackQuestReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackQuestReward;
        }
    }
    
    [Serializable]
    public class TrackQuestGetAccReward : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackQuestGetAccReward;
        }
    }
    
    [Serializable]
    public class TrackCouponRedeem : IC2lPacket
    {
        public string RedeemCode { get; set; }
        public EC2lType PacketType()
        {
            return EC2lType.TrackCouponRedeem;
        }
    }
    
    [Serializable]
    public class TrackStatus : IC2lPacket
    {
        public EC2lType PacketType()
        {
            return EC2lType.TrackStatus;
        }
    }
    
}
