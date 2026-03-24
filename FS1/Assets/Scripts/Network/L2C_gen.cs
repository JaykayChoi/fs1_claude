using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.L2C
{
    public static class L2cProtocol
    {
        public const int Version = 4;
    }
    public enum EL2cType
    {
    EmailLogin = 0,
    EmailLink = 1,
    EmailLinkConfirm = 2,
    Login = 3,
    AppleLink = 4,
    AppleRelink = 5,
    AuthChangeServer = 6,
    AuthGetUsers = 7,
    GoogleLink = 8,
    GoogleRelink = 9,
    Verify = 10,
    Logout = 11,
    DeleteAccount = 12,
    Pong = 13,
    RegisterNickname = 14,
    ChangeNickname = 15,
    RegisterChat = 16,
    ChangeProfile = 17,
    GetServersForComeback = 18,
    ConfirmServerForComeback = 19,
    ServiceStatus = 20,
    CheatCompletePassQuest = 21,
    CheatCompleteQuest = 22,
    CheatItem = 23,
    CheatNewUniqueItem = 24,
    CheatDelUniqueItem = 25,
    CheatNewSeasonPass = 26,
    CheatDarkLvUp = 27,
    CheatGuideQuestGoTo = 28,
    CheatDayMissionOpenAll = 29,
    CheatServerAge = 30,
    CheatSet = 31,
    CheatWasSet = 32,
    CheatLumiSetExp = 33,
    CheatMaCompleteCreate = 34,
    CheatMaFinishCreate = 35,
    CheatMaEnchant = 36,
    CheatJobCompleteQuest = 37,
    CheatEventStepForward = 38,
    CheatMateAcademyLv = 39,
    AdvStatus = 40,
    AdvCreate = 41,
    AdvWin = 42,
    AdvLose = 43,
    AdvMoveTo = 44,
    AdvEncounterAreaBoss = 45,
    AdvChallengeAreaBoss = 46,
    AdvSummonAreaBoss = 47,
    AdvWinAreaBoss = 48,
    AdvLoseAreaBoss = 49,
    DgBuyFacility = 50,
    DgEnchantFacility = 51,
    DgEnchantShelter = 52,
    DgJoinAntCamping = 53,
    DgAntRewards = 54,
    DgEstimateAntCampingRewards = 55,
    DgConfirmAntCampingRewards = 56,
    DgStatus = 57,
    DgEnterAnt = 58,
    DgEnterEvent = 59,
    DgGuildRaidStatus = 60,
    DgFetchGuildRaidClearRewards = 61,
    DgEnterGuildRaid = 62,
    DgEndGuildRaid = 63,
    DgEnterMain = 64,
    DgStartTraining = 65,
    DgBoostTraining = 66,
    DgInstantFinishTraining = 67,
    DgFinishTraining = 68,
    DgWinAnt = 69,
    DgWinEvent = 70,
    DgWinMain = 71,
    DgSweepAnt = 72,
    DgSweepEvent = 73,
    DgSweepMain = 74,
    DgLoseAnt = 75,
    DgLoseEvent = 76,
    DgLoseMain = 77,
    DgStartReyjaPlay = 78,
    DgEnterEventRaid = 79,
    DgEnterMainRaid = 80,
    DgEndEventRaid = 81,
    DgEndMainRaid = 82,
    DgEndReyjaPlay = 83,
    DgEndFreyja = 84,
    DgEstimateFreyjaRewards = 85,
    DgConfirmFreyjaRewards = 86,
    DgMainConvertAdTicket = 87,
    EquipEnchant = 88,
    EquipEnchantWithCommon = 89,
    EquipMaxLvEnchant = 90,
    EquipRewards = 91,
    EquipSet = 92,
    EquipUnset = 93,
    HeroStatus = 94,
    ItemStatus = 95,
    ItemCombine = 96,
    ItemChangeLock = 97,
    ItemEnchantOpt = 98,
    ItemDpTransform = 99,
    ItemCancelDpTransform = 100,
    ItemUnbox = 101,
    MateStatus = 102,
    MateSetPresetName = 103,
    MateSetPresetFlag = 104,
    MateSetPresetSlots = 105,
    MateWearCos = 106,
    MateBuyCos = 107,
    MateSetSpCoolSec = 108,
    MateSetPlacement = 109,
    MateLearnSkill = 110,
    MateEnchantSkill = 111,
    MateResetSkill = 112,
    MateResetSkillAll = 113,
    MateSetSkillSlot = 114,
    MateUnsetSkillSlot = 115,
    MateEnchantGear = 116,
    MateResetGear = 117,
    MateResetGearAll = 118,
    MateEnchant = 119,
    MateEnchantMaxLv = 120,
    MateCommonLvUp = 121,
    MateDuelLvUp = 122,
    HuntStatus = 123,
    HuntCreate = 124,
    HuntChange = 125,
    HuntWin = 126,
    HuntLose = 127,
    HuntPause = 128,
    HuntResume = 129,
    HuntTrain = 130,
    RegisterSkill = 131,
    SummonStatus = 132,
    SummonWasGazua = 133,
    SummonWasExchange = 134,
    SummonGlobalGazua = 135,
    SummonGlobalSelectSummonItem = 136,
    ShopHotDealOpen = 137,
    ShopDominoDealOpen = 138,
    ShopStatus = 139,
    ShopBuy = 140,
    CheckInStatus = 141,
    CheckInGetDailyReward = 142,
    CheckInGetOnlineReward = 143,
    CheckInGetOnlineAdReward = 144,
    CheckInGetOfflineAdReward = 145,
    CheckInSpinRoulette = 146,
    JobStatus = 147,
    JobRewardQuest = 148,
    JobPromote = 149,
    JobReset = 150,
    JobOpenAwak = 151,
    JobEnchantAwak = 152,
    JobExchangeAwak = 153,
    MailStatus = 154,
    MailReceiveAllItems = 155,
    MailReceiveItems = 156,
    MailDelete = 157,
    PresetSetCpSubType = 158,
    PresetSetCpContent = 159,
    PresetSetCpName = 160,
    PresetSetMasekiName = 161,
    PresetBindMaseki = 162,
    PresetUnbindMaseki = 163,
    PresetDecomposeMaseki = 164,
    SkillEnchant = 165,
    SkillMaxLvEnchant = 166,
    SkillSetPreset = 167,
    SkillSetPresetName = 168,
    SkillUnsetPresetName = 169,
    SkillRewards = 170,
    SocialBattlefieldGetHistory = 171,
    SocialBattlefieldStatus = 172,
    SocialBattlefieldZoneStatus = 173,
    SocialBattlefieldTryPlace = 174,
    SocialBattlefieldApplyResult = 175,
    SocialBattlefieldWithdrawMate = 176,
    SocialRegisterRanking = 177,
    SocialGetAdvRanking = 178,
    SocialGetAntRanking = 179,
    SocialGetDgMainRanking = 180,
    SocialGetGuildRaidUserRanking = 181,
    SocialGetEventRanking = 182,
    SocialGetFestivalRanking = 183,
    SocialGetFestivalStageRanking = 184,
    SocialGetArenaRanking = 185,
    SocialGuildApprove = 186,
    SocialGuildBulkBuy = 187,
    SocialGuildBulkGetCashback = 188,
    SocialGuildBulkNego = 189,
    SocialGuildChangeJoinPolicy = 190,
    SocialGuildChangeMaster = 191,
    SocialGuildChangeNotice = 192,
    SocialGuildChangeVice = 193,
    SocialGuildCreate = 194,
    SocialGuildDisband = 195,
    SocialGuildDonate = 196,
    SocialGuildGetContribs = 197,
    SocialGuildGetNotice = 198,
    SocialGuildJoin = 199,
    SocialGuildKick = 200,
    SocialGuildLeave = 201,
    SocialLookupGuild = 202,
    SocialGuildGetRanking = 203,
    SocialGuildGetMemberRanking = 204,
    SocialGuildRecommend = 205,
    SocialGuildRename = 206,
    SocialGuildChangeEmblem = 207,
    SocialGuildReject = 208,
    SocialGuildSearch = 209,
    SocialGuildStatus = 210,
    SocialFriendAccept = 211,
    SocialLookupPlayer = 212,
    SocialTranslateChat = 213,
    TalentCreate = 214,
    TalentCreateAuto = 215,
    TalentCreateAutoSet = 216,
    TalentConfirm = 217,
    TalentDarkLvUp = 218,
    TalentPresetNameSet = 219,
    TalentPresetNameUnset = 220,
    WeaponMasteryEnchant = 221,
    WeaponMasteryReset = 222,
    HeroMasekiAlchemyStartCreate = 223,
    HeroMasekiAlchemyFinishCreate = 224,
    HeroMasekiAlchemyEnchant = 225,
    HeroLumiSetPresetName = 226,
    HeroLumiGazua = 227,
    HeroLumiChangeLock = 228,
    HeroLumiGetLvReward = 229,
    HeroCollectionUnlock = 230,
    HeroCollectionEnchantStar = 231,
    HeroCollectionEnchantLv = 232,
    PvpArenaRegister = 233,
    PvpArenaHome = 234,
    PvpArenaGetCandidates = 235,
    PvpArenaEnter = 236,
    PvpArenaWin = 237,
    PvpArenaLose = 238,
    TrackAchievementReward = 239,
    TrackDayMissionGetClearReward = 240,
    TrackEventGazua = 241,
    TrackEventSelectSummonItem = 242,
    TrackEventGetSummonAccReward = 243,
    TrackEventPassDeposit = 244,
    TrackFestivalReward = 245,
    TrackGuideQuestReward = 246,
    TrackHuntWantedQuestReward = 247,
    TrackPassGetAccReward = 248,
    TrackPassGetReward = 249,
    TrackPassRewardQuest = 250,
    TrackQuestReward = 251,
    TrackQuestGetAccReward = 252,
    TrackCouponRedeem = 253,
    TrackStatus = 254,
    }

    public static class EL2cTypeExtensions
    {
        public const int Max = 255;

        public static bool IsValid(this EL2cType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IL2cPacket
    {
        EL2cType PacketType();
    }
    [Serializable]
    public class EmailLogin : IL2cPacket
    {
        public string Email { get; set; }
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EmailLogin;
        }
    }
    
    [Serializable]
    public class EmailLink : IL2cPacket
    {
        public string Email { get; set; }
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EmailLink;
        }
    }
    
    [Serializable]
    public class EmailLinkConfirm : IL2cPacket
    {
        public string Email { get; set; }
        public string AccessToken { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EmailLinkConfirm;
        }
    }
    
    [Serializable]
    public class Login : IL2cPacket
    {
        public string SessionId { get; set; }
        public AccountId AccountId { get; set; }
        public UserId UserId { get; set; }
        public string AppleId { get; set; }
        public string GoogleId { get; set; }
        public string Email { get; set; }
        public string AccessToken { get; set; }
        public bool Created { get; set; }
        public string Nickname { get; set; }
        public int NicknameChangeCount { get; set; }
        public I64Id AccountCreatedUs { get; set; }
        public UserId InvitorUserId { get; set; }
        public bool Cached { get; set; }
        public int SessionTimeoutSec { get; set; }
        public int TimeZoneUtcOffsetInSec { get; set; }
        public int ResetCycleHour { get; set; }
        public int ResetCycleWeekday { get; set; }
        public int ResetCycleDay { get; set; }
        public int ServersPerCluster { get; set; }
        public string ServerLocale { get; set; }
        public List<ClientCacheJson> ClientCacheJsons { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.Login;
        }
    }
    
    [Serializable]
    public class AppleLink : IL2cPacket
    {
        public string Token { get; set; }
        public string AppleId { get; set; }
        public List<AccountSummary> Links { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AppleLink;
        }
    }
    
    [Serializable]
    public class AppleRelink : IL2cPacket
    {
        public string AccessToken { get; set; }
        public string AppleId { get; set; }
        public bool Reboot { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AppleRelink;
        }
    }
    
    [Serializable]
    public class AuthChangeServer : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.AuthChangeServer;
        }
    }
    
    [Serializable]
    public class AuthGetUsers : IL2cPacket
    {
        public List<User> Users { get; set; }
        public ServerId ServerId { get; set; }
        public ClusterId ClusterId { get; set; }
        public List<PlayServer> PlayServers { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AuthGetUsers;
        }
    }
    
    [Serializable]
    public class GoogleLink : IL2cPacket
    {
        public string Token { get; set; }
        public string GoogleId { get; set; }
        public List<AccountSummary> Links { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.GoogleLink;
        }
    }
    
    [Serializable]
    public class GoogleRelink : IL2cPacket
    {
        public string AccessToken { get; set; }
        public string GoogleId { get; set; }
        public bool Reboot { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.GoogleRelink;
        }
    }
    
    [Serializable]
    public class Verify : IL2cPacket
    {
        public string Status { get; set; }
        public string SessionId { get; set; }
        public AccountId AccountId { get; set; }
        public string DevAccount { get; set; }
        public string CreatedDeviceId { get; set; }
        public string CreatedTime { get; set; }
        public string CreatedPlatform { get; set; }
        public bool Cached { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.Verify;
        }
    }
    
    [Serializable]
    public class Logout : IL2cPacket
    {
        public string Status { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.Logout;
        }
    }
    
    [Serializable]
    public class DeleteAccount : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.DeleteAccount;
        }
    }
    
    [Serializable]
    public class Pong : IL2cPacket
    {
        public I64Id ClientUs { get; set; }
        public I64Id ServerUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.Pong;
        }
    }
    
    [Serializable]
    public class RegisterNickname : IL2cPacket
    {
        public string Nickname { get; set; }
        public int NicknameChangeCount { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.RegisterNickname;
        }
    }
    
    [Serializable]
    public class ChangeNickname : IL2cPacket
    {
        public string Nickname { get; set; }
        public int NicknameChangeCount { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ChangeNickname;
        }
    }
    
    [Serializable]
    public class RegisterChat : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.RegisterChat;
        }
    }
    
    [Serializable]
    public class ChangeProfile : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.ChangeProfile;
        }
    }
    
    [Serializable]
    public class GetServersForComeback : IL2cPacket
    {
        public ComebackConfig Config { get; set; }
        public bool IsEventApplied { get; set; }
        public List<ComebackServer> Servers { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.GetServersForComeback;
        }
    }
    
    [Serializable]
    public class ConfirmServerForComeback : IL2cPacket
    {
        public bool IsEventApplied { get; set; }
        public ComebackServer ComebackServer { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ConfirmServerForComeback;
        }
    }
    
    [Serializable]
    public class ServiceStatus : IL2cPacket
    {
        public List<ToggleContent> ToggleContents { get; set; }
        public List<ClientCacheJson> ClientCacheJsons { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ServiceStatus;
        }
    }
    
    [Serializable]
    public class CheatCompletePassQuest : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatCompletePassQuest;
        }
    }
    
    [Serializable]
    public class CheatCompleteQuest : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatCompleteQuest;
        }
    }
    
    [Serializable]
    public class CheatItem : IL2cPacket
    {
        public RewardEx Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatItem;
        }
    }
    
    [Serializable]
    public class CheatNewUniqueItem : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatNewUniqueItem;
        }
    }
    
    [Serializable]
    public class CheatDelUniqueItem : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatDelUniqueItem;
        }
    }
    
    [Serializable]
    public class CheatNewSeasonPass : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatNewSeasonPass;
        }
    }
    
    [Serializable]
    public class CheatDarkLvUp : IL2cPacket
    {
        public int Lv { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatDarkLvUp;
        }
    }
    
    [Serializable]
    public class CheatGuideQuestGoTo : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatGuideQuestGoTo;
        }
    }
    
    [Serializable]
    public class CheatDayMissionOpenAll : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatDayMissionOpenAll;
        }
    }
    
    [Serializable]
    public class CheatServerAge : IL2cPacket
    {
        public ServerId ServerId { get; set; }
        public int Age { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatServerAge;
        }
    }
    
    [Serializable]
    public class CheatSet : IL2cPacket
    {
        public string Msg { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatSet;
        }
    }
    
    [Serializable]
    public class CheatWasSet : IL2cPacket
    {
        public int Lv { get; set; }
        public int Exp { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatWasSet;
        }
    }
    
    [Serializable]
    public class CheatLumiSetExp : IL2cPacket
    {
        public int Exp { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatLumiSetExp;
        }
    }
    
    [Serializable]
    public class CheatMaCompleteCreate : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatMaCompleteCreate;
        }
    }
    
    [Serializable]
    public class CheatMaFinishCreate : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatMaFinishCreate;
        }
    }
    
    [Serializable]
    public class CheatMaEnchant : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatMaEnchant;
        }
    }
    
    [Serializable]
    public class CheatJobCompleteQuest : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.CheatJobCompleteQuest;
        }
    }
    
    [Serializable]
    public class CheatEventStepForward : IL2cPacket
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public int DelaySec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatEventStepForward;
        }
    }
    
    [Serializable]
    public class CheatMateAcademyLv : IL2cPacket
    {
        public int Lv { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheatMateAcademyLv;
        }
    }
    
    [Serializable]
    public class AdvStatus : IL2cPacket
    {
        public int Difficulty { get; set; }
        public int HighestDifficulty { get; set; }
        public I64Id HighestStageUs { get; set; }
        public int Rank { get; set; }
        public I64Id CurrentStageUs { get; set; }
        public short AreaFlag { get; set; }
        public I64Id SummonStageUs { get; set; }
        public int SummonRepeatCount { get; set; }
        public int SummonDropMult { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvStatus;
        }
    }
    
    [Serializable]
    public class AdvCreate : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public short AreaFlag { get; set; }
        public int Difficulty { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvCreate;
        }
    }
    
    [Serializable]
    public class AdvWin : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public bool IsNewArea { get; set; }
        public short AreaFlag { get; set; }
        public int Difficulty { get; set; }
        public I64Id HighestStageUs { get; set; }
        public int HighestDifficulty { get; set; }
        public int Rank { get; set; }
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvWin;
        }
    }
    
    [Serializable]
    public class AdvLose : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public short AreaFlag { get; set; }
        public int Difficulty { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvLose;
        }
    }
    
    [Serializable]
    public class AdvMoveTo : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public short AreaFlag { get; set; }
        public int Difficulty { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvMoveTo;
        }
    }
    
    [Serializable]
    public class AdvEncounterAreaBoss : IL2cPacket
    {
        public bool IsNew { get; set; }
        public I64Id EncounterUs { get; set; }
        public short AreaFlag { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvEncounterAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvChallengeAreaBoss : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public short AreaFlag { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvChallengeAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvSummonAreaBoss : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public int RepeatCount { get; set; }
        public int DropMult { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvSummonAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvWinAreaBoss : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public int RepeatCount { get; set; }
        public int DropMult { get; set; }
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.AdvWinAreaBoss;
        }
    }
    
    [Serializable]
    public class AdvLoseAreaBoss : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.AdvLoseAreaBoss;
        }
    }
    
    [Serializable]
    public class DgBuyFacility : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgBuyFacility;
        }
    }
    
    [Serializable]
    public class DgEnchantFacility : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnchantFacility;
        }
    }
    
    [Serializable]
    public class DgEnchantShelter : IL2cPacket
    {
        public bool Success { get; set; }
        public int Concentration { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnchantShelter;
        }
    }
    
    [Serializable]
    public class DgJoinAntCamping : IL2cPacket
    {
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgJoinAntCamping;
        }
    }
    
    [Serializable]
    public class DgAntRewards : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgAntRewards;
        }
    }
    
    [Serializable]
    public class DgEstimateAntCampingRewards : IL2cPacket
    {
        public int Slot { get; set; }
        public List<StackDropItem> RewardInfos { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEstimateAntCampingRewards;
        }
    }
    
    [Serializable]
    public class DgConfirmAntCampingRewards : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgConfirmAntCampingRewards;
        }
    }
    
    [Serializable]
    public class DgStatus : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.DgStatus;
        }
    }
    
    [Serializable]
    public class DgEnterAnt : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterAnt;
        }
    }
    
    [Serializable]
    public class DgEnterEvent : IL2cPacket
    {
        public int Step { get; set; }
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterEvent;
        }
    }
    
    [Serializable]
    public class DgGuildRaidStatus : IL2cPacket
    {
        public GuildId GuildId { get; set; }
        public int WeeklyResetCounter { get; set; }
        public int SupportTokenCnt { get; set; }
        public double CurAccDamage { get; set; }
        public double WinAccDamage { get; set; }
        public I64Id LastWinUs { get; set; }
        public int UnrewardedBossCnt { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgGuildRaidStatus;
        }
    }
    
    [Serializable]
    public class DgFetchGuildRaidClearRewards : IL2cPacket
    {
        public GuildId GuildId { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgFetchGuildRaidClearRewards;
        }
    }
    
    [Serializable]
    public class DgEnterGuildRaid : IL2cPacket
    {
        public bool NeedReEnter { get; set; }
        public double StartDamage { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterGuildRaid;
        }
    }
    
    [Serializable]
    public class DgEndGuildRaid : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public int SupportTokenCnt { get; set; }
        public bool IsKiller { get; set; }
        public double NextStartDamage { get; set; }
        public double WinAccDamage { get; set; }
        public int UnrewardedBossCnt { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEndGuildRaid;
        }
    }
    
    [Serializable]
    public class DgEnterMain : IL2cPacket
    {
        public int Step { get; set; }
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterMain;
        }
    }
    
    [Serializable]
    public class DgStartTraining : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgStartTraining;
        }
    }
    
    [Serializable]
    public class DgBoostTraining : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgBoostTraining;
        }
    }
    
    [Serializable]
    public class DgInstantFinishTraining : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgInstantFinishTraining;
        }
    }
    
    [Serializable]
    public class DgFinishTraining : IL2cPacket
    {
        public bool Success { get; set; }
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgFinishTraining;
        }
    }
    
    [Serializable]
    public class DgWinAnt : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgWinAnt;
        }
    }
    
    [Serializable]
    public class DgWinEvent : IL2cPacket
    {
        public int Step { get; set; }
        public int HighestStep { get; set; }
        public I64Id StageUs { get; set; }
        public Reward Reward { get; set; }
        public List<StackDropItem> UiOnce { get; set; }
        public List<StackDropItem> UiReward { get; set; }
        public List<StackDropItem> UiDrop { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgWinEvent;
        }
    }
    
    [Serializable]
    public class DgWinMain : IL2cPacket
    {
        public int Step { get; set; }
        public int HighestStep { get; set; }
        public I64Id StageUs { get; set; }
        public Reward Reward { get; set; }
        public List<StackDropItem> UiOnce { get; set; }
        public List<StackDropItem> UiReward { get; set; }
        public List<StackDropItem> UiDrop { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgWinMain;
        }
    }
    
    [Serializable]
    public class DgSweepAnt : IL2cPacket
    {
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgSweepAnt;
        }
    }
    
    [Serializable]
    public class DgSweepEvent : IL2cPacket
    {
        public int Step { get; set; }
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public List<StackDropItem> UiReward { get; set; }
        public List<StackDropItem> UiDrop { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgSweepEvent;
        }
    }
    
    [Serializable]
    public class DgSweepMain : IL2cPacket
    {
        public int Step { get; set; }
        public Reward Reward { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public List<StackDropItem> UiReward { get; set; }
        public List<StackDropItem> UiDrop { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgSweepMain;
        }
    }
    
    [Serializable]
    public class DgLoseAnt : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgLoseAnt;
        }
    }
    
    [Serializable]
    public class DgLoseEvent : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgLoseEvent;
        }
    }
    
    [Serializable]
    public class DgLoseMain : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgLoseMain;
        }
    }
    
    [Serializable]
    public class DgStartReyjaPlay : IL2cPacket
    {
        public I64Id StartedUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgStartReyjaPlay;
        }
    }
    
    [Serializable]
    public class DgEnterEventRaid : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterEventRaid;
        }
    }
    
    [Serializable]
    public class DgEnterMainRaid : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEnterMainRaid;
        }
    }
    
    [Serializable]
    public class DgEndEventRaid : IL2cPacket
    {
        public DgScore Score { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEndEventRaid;
        }
    }
    
    [Serializable]
    public class DgEndMainRaid : IL2cPacket
    {
        public DgScore Score { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEndMainRaid;
        }
    }
    
    [Serializable]
    public class DgEndReyjaPlay : IL2cPacket
    {
        public DgScore Score { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEndReyjaPlay;
        }
    }
    
    [Serializable]
    public class DgEndFreyja : IL2cPacket
    {
        public DgScore Score { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgEndFreyja;
        }
    }
    
    [Serializable]
    public class DgEstimateFreyjaRewards : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.DgEstimateFreyjaRewards;
        }
    }
    
    [Serializable]
    public class DgConfirmFreyjaRewards : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgConfirmFreyjaRewards;
        }
    }
    
    [Serializable]
    public class DgMainConvertAdTicket : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.DgMainConvertAdTicket;
        }
    }
    
    [Serializable]
    public class EquipEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipEnchant;
        }
    }
    
    [Serializable]
    public class EquipEnchantWithCommon : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipEnchantWithCommon;
        }
    }
    
    [Serializable]
    public class EquipMaxLvEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipMaxLvEnchant;
        }
    }
    
    [Serializable]
    public class EquipRewards : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipRewards;
        }
    }
    
    [Serializable]
    public class EquipSet : IL2cPacket
    {
        public CpSub CpSub { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipSet;
        }
    }
    
    [Serializable]
    public class EquipUnset : IL2cPacket
    {
        public CpSub CpSub { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.EquipUnset;
        }
    }
    
    [Serializable]
    public class HeroStatus : IL2cPacket
    {
        public RegServer RegServer { get; set; }
        public int Lv { get; set; }
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public int DarkLv { get; set; }
        public int PaidInstallment { get; set; }
        public LumiLv LumiLv { get; set; }
        public List<CombatPreset> CombatPresets { get; set; }
        public List<LumiPreset> LumiPresets { get; set; }
        public List<int> CpContents { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroStatus;
        }
    }
    
    [Serializable]
    public class ItemStatus : IL2cPacket
    {
        public List<Item> Items { get; set; }
        public List<ItemNo> DpTransformedItems { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemStatus;
        }
    }
    
    [Serializable]
    public class ItemCombine : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemCombine;
        }
    }
    
    [Serializable]
    public class ItemChangeLock : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemChangeLock;
        }
    }
    
    [Serializable]
    public class ItemEnchantOpt : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemEnchantOpt;
        }
    }
    
    [Serializable]
    public class ItemDpTransform : IL2cPacket
    {
        public ItemNo ItemNo { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemDpTransform;
        }
    }
    
    [Serializable]
    public class ItemCancelDpTransform : IL2cPacket
    {
        public ItemNo ItemNo { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemCancelDpTransform;
        }
    }
    
    [Serializable]
    public class ItemUnbox : IL2cPacket
    {
        public ItemNo FromItemNo { get; set; }
        public int FromAmount { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ItemUnbox;
        }
    }
    
    [Serializable]
    public class MateStatus : IL2cPacket
    {
        public int Lv { get; set; }
        public int DuelLv { get; set; }
        public int MateSkillsCount { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateStatus;
        }
    }
    
    [Serializable]
    public class MateSetPresetName : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetPresetName;
        }
    }
    
    [Serializable]
    public class MateSetPresetFlag : IL2cPacket
    {
        public int Preset { get; set; }
        public short Flag { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetPresetFlag;
        }
    }
    
    [Serializable]
    public class MateSetPresetSlots : IL2cPacket
    {
        public int Preset { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetPresetSlots;
        }
    }
    
    [Serializable]
    public class MateWearCos : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.MateWearCos;
        }
    }
    
    [Serializable]
    public class MateBuyCos : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateBuyCos;
        }
    }
    
    [Serializable]
    public class MateSetSpCoolSec : IL2cPacket
    {
        public int SpCoolSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetSpCoolSec;
        }
    }
    
    [Serializable]
    public class MateSetPlacement : IL2cPacket
    {
        public int Placement { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetPlacement;
        }
    }
    
    [Serializable]
    public class MateLearnSkill : IL2cPacket
    {
        public int MateSkillsCount { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateLearnSkill;
        }
    }
    
    [Serializable]
    public class MateEnchantSkill : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateEnchantSkill;
        }
    }
    
    [Serializable]
    public class MateResetSkill : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateResetSkill;
        }
    }
    
    [Serializable]
    public class MateResetSkillAll : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateResetSkillAll;
        }
    }
    
    [Serializable]
    public class MateSetSkillSlot : IL2cPacket
    {
        public int Slot { get; set; }
        public int FromSlot { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateSetSkillSlot;
        }
    }
    
    [Serializable]
    public class MateUnsetSkillSlot : IL2cPacket
    {
        public int Slot { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateUnsetSkillSlot;
        }
    }
    
    [Serializable]
    public class MateEnchantGear : IL2cPacket
    {
        public int Lv { get; set; }
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateEnchantGear;
        }
    }
    
    [Serializable]
    public class MateResetGear : IL2cPacket
    {
        public int Lv { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateResetGear;
        }
    }
    
    [Serializable]
    public class MateResetGearAll : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateResetGearAll;
        }
    }
    
    [Serializable]
    public class MateEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateEnchant;
        }
    }
    
    [Serializable]
    public class MateEnchantMaxLv : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateEnchantMaxLv;
        }
    }
    
    [Serializable]
    public class MateCommonLvUp : IL2cPacket
    {
        public int Lv { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateCommonLvUp;
        }
    }
    
    [Serializable]
    public class MateDuelLvUp : IL2cPacket
    {
        public int Lv { get; set; }
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MateDuelLvUp;
        }
    }
    
    [Serializable]
    public class HuntStatus : IL2cPacket
    {
        public I64Id CurrentStageUs { get; set; }
        public List<Item> AccRewards { get; set; }
        public int TotalStageCount { get; set; }
        public int ResetCounter { get; set; }
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntStatus;
        }
    }
    
    [Serializable]
    public class HuntCreate : IL2cPacket
    {
        public int ResetCounter { get; set; }
        public List<Item> Items { get; set; }
        public int RemainTimeSec { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntCreate;
        }
    }
    
    [Serializable]
    public class HuntChange : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntChange;
        }
    }
    
    [Serializable]
    public class HuntWin : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public Reward Reward { get; set; }
        public int RemainTimeSec { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntWin;
        }
    }
    
    [Serializable]
    public class HuntLose : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public int RemainTimeSec { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntLose;
        }
    }
    
    [Serializable]
    public class HuntPause : IL2cPacket
    {
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntPause;
        }
    }
    
    [Serializable]
    public class HuntResume : IL2cPacket
    {
        public I64Id StageUs { get; set; }
        public int RemainTimeSec { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntResume;
        }
    }
    
    [Serializable]
    public class HuntTrain : IL2cPacket
    {
        public int Grade { get; set; }
        public int Lv { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HuntTrain;
        }
    }
    
    [Serializable]
    public class RegisterSkill : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.RegisterSkill;
        }
    }
    
    [Serializable]
    public class SummonStatus : IL2cPacket
    {
        public int ResetCounter { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SummonStatus;
        }
    }
    
    [Serializable]
    public class SummonWasGazua : IL2cPacket
    {
        public int BtnCount { get; set; }
        public int BtnAccCount { get; set; }
        public List<StackDropItem> DisplayResults { get; set; }
        public List<ExchangedSummonItem> ExchagedResults { get; set; }
        public List<Item> ItemDiff { get; set; }
        public int Lv { get; set; }
        public int Exp { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SummonWasGazua;
        }
    }
    
    [Serializable]
    public class SummonWasExchange : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SummonWasExchange;
        }
    }
    
    [Serializable]
    public class SummonGlobalGazua : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SummonGlobalGazua;
        }
    }
    
    [Serializable]
    public class SummonGlobalSelectSummonItem : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SummonGlobalSelectSummonItem;
        }
    }
    
    [Serializable]
    public class ShopHotDealOpen : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.ShopHotDealOpen;
        }
    }
    
    [Serializable]
    public class ShopDominoDealOpen : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.ShopDominoDealOpen;
        }
    }
    
    [Serializable]
    public class ShopStatus : IL2cPacket
    {
        public List<IapPurchaseInfo> IapCanceled { get; set; }
        public List<IapPurchaseInfo> IapFinalized { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ShopStatus;
        }
    }
    
    [Serializable]
    public class ShopBuy : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public bool RefeshMail { get; set; }
        public IapReceipt IapReceipt { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public bool UseDiamond { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.ShopBuy;
        }
    }
    
    [Serializable]
    public class CheckInStatus : IL2cPacket
    {
        public int NextCheckInSec { get; set; }
        public List<Item> ItemTicketStatus { get; set; }
        public bool RefreshMail { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public List<ToggleContent> ToggleContents { get; set; }
        public List<double> MateAdvAttackMult { get; set; }
        public List<Friend> Friends { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInStatus;
        }
    }
    
    [Serializable]
    public class CheckInGetDailyReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInGetDailyReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOnlineReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public int DurationSec { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInGetOnlineReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOnlineAdReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInGetOnlineAdReward;
        }
    }
    
    [Serializable]
    public class CheckInGetOfflineAdReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInGetOfflineAdReward;
        }
    }
    
    [Serializable]
    public class CheckInSpinRoulette : IL2cPacket
    {
        public bool Lucky { get; set; }
        public List<StackDropItem> DisplayResults { get; set; }
        public List<Item> ItemStatus { get; set; }
        public int RouletteIndex { get; set; }
        public int TryCount { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.CheckInSpinRoulette;
        }
    }
    
    [Serializable]
    public class JobStatus : IL2cPacket
    {
        public int AwakEnchantCount { get; set; }
        public int AwakEnchantCost { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobStatus;
        }
    }
    
    [Serializable]
    public class JobRewardQuest : IL2cPacket
    {
        public List<Item> Rewards { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobRewardQuest;
        }
    }
    
    [Serializable]
    public class JobPromote : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.JobPromote;
        }
    }
    
    [Serializable]
    public class JobReset : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public int AwakEnchantCost { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobReset;
        }
    }
    
    [Serializable]
    public class JobOpenAwak : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobOpenAwak;
        }
    }
    
    [Serializable]
    public class JobEnchantAwak : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public int EnchantCount { get; set; }
        public int EnchantCost { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobEnchantAwak;
        }
    }
    
    [Serializable]
    public class JobExchangeAwak : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.JobExchangeAwak;
        }
    }
    
    [Serializable]
    public class MailStatus : IL2cPacket
    {
        public bool MoreMailsAvailable { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MailStatus;
        }
    }
    
    [Serializable]
    public class MailReceiveAllItems : IL2cPacket
    {
        public bool MoreMailsAvailable { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MailReceiveAllItems;
        }
    }
    
    [Serializable]
    public class MailReceiveItems : IL2cPacket
    {
        public I64Id RewardedUs { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MailReceiveItems;
        }
    }
    
    [Serializable]
    public class MailDelete : IL2cPacket
    {
        public bool MoreMailsAvailable { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.MailDelete;
        }
    }
    
    [Serializable]
    public class PresetSetCpSubType : IL2cPacket
    {
        public CpSub Sub { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetSetCpSubType;
        }
    }
    
    [Serializable]
    public class PresetSetCpContent : IL2cPacket
    {
        public CpContent Content { get; set; }
        public CombatPreset CombatPreset { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetSetCpContent;
        }
    }
    
    [Serializable]
    public class PresetSetCpName : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetSetCpName;
        }
    }
    
    [Serializable]
    public class PresetSetMasekiName : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetSetMasekiName;
        }
    }
    
    [Serializable]
    public class PresetBindMaseki : IL2cPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public ItemId ItemId { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetBindMaseki;
        }
    }
    
    [Serializable]
    public class PresetUnbindMaseki : IL2cPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetUnbindMaseki;
        }
    }
    
    [Serializable]
    public class PresetDecomposeMaseki : IL2cPacket
    {
        public List<MasekiPos> RemovedAt { get; set; }
        public List<StackDropItem> DisplayResults { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PresetDecomposeMaseki;
        }
    }
    
    [Serializable]
    public class SkillEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SkillEnchant;
        }
    }
    
    [Serializable]
    public class SkillMaxLvEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SkillMaxLvEnchant;
        }
    }
    
    [Serializable]
    public class SkillSetPreset : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SkillSetPreset;
        }
    }
    
    [Serializable]
    public class SkillSetPresetName : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SkillSetPresetName;
        }
    }
    
    [Serializable]
    public class SkillUnsetPresetName : IL2cPacket
    {
        public int Preset { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SkillUnsetPresetName;
        }
    }
    
    [Serializable]
    public class SkillRewards : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SkillRewards;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldGetHistory : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldGetHistory;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldStatus : IL2cPacket
    {
        public PvpAttackMults PvpAttackMults { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldStatus;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldZoneStatus : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldZoneStatus;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldTryPlace : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public bool IsRvR { get; set; }
        public double AttackerMagicHp { get; set; }
        public double AttackerPhysicalHp { get; set; }
        public double DefenderMagicHp { get; set; }
        public double DefenderPhysicalHp { get; set; }
        public LookupBasic Basic { get; set; }
        public LookupMate Mate { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldTryPlace;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldApplyResult : IL2cPacket
    {
        public int SpotIndex { get; set; }
        public bool Win { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldApplyResult;
        }
    }
    
    [Serializable]
    public class SocialBattlefieldWithdrawMate : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialBattlefieldWithdrawMate;
        }
    }
    
    [Serializable]
    public class SocialRegisterRanking : IL2cPacket
    {
        public RegServer RegServer { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialRegisterRanking;
        }
    }
    
    [Serializable]
    public class SocialGetAdvRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerStageRank> TopRanking { get; set; }
        public PlayerStageRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetAdvRanking;
        }
    }
    
    [Serializable]
    public class SocialGetAntRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerRank> TopRanking { get; set; }
        public PlayerRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetAntRanking;
        }
    }
    
    [Serializable]
    public class SocialGetDgMainRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerRank> TopRanking { get; set; }
        public PlayerRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetDgMainRanking;
        }
    }
    
    [Serializable]
    public class SocialGetGuildRaidUserRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerRank> TopRanking { get; set; }
        public PlayerRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetGuildRaidUserRanking;
        }
    }
    
    [Serializable]
    public class SocialGetEventRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerRank> TopRanking { get; set; }
        public PlayerRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetEventRanking;
        }
    }
    
    [Serializable]
    public class SocialGetFestivalRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerRank> TopRanking { get; set; }
        public PlayerRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetFestivalRanking;
        }
    }
    
    [Serializable]
    public class SocialGetFestivalStageRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public List<PlayerStageRank> TopRanking { get; set; }
        public PlayerStageRank MyRank { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetFestivalStageRanking;
        }
    }
    
    [Serializable]
    public class SocialGetArenaRanking : IL2cPacket
    {
        public ERankingType RankingType { get; set; }
        public I64Id TopTimeUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGetArenaRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildApprove : IL2cPacket
    {
        public GuildMember Member { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildApprove;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkBuy : IL2cPacket
    {
        public Guild Guild { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildBulkBuy;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkGetCashback : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildBulkGetCashback;
        }
    }
    
    [Serializable]
    public class SocialGuildBulkNego : IL2cPacket
    {
        public Guild Guild { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildBulkNego;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeJoinPolicy : IL2cPacket
    {
        public EGuildJoinPolicy JoinPolicy { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildChangeJoinPolicy;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeMaster : IL2cPacket
    {
        public UserId UserId { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildChangeMaster;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeNotice : IL2cPacket
    {
        public string Notice { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildChangeNotice;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeVice : IL2cPacket
    {
        public GuildId GuildId { get; set; }
        public List<UserId> ViceUserIds { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildChangeVice;
        }
    }
    
    [Serializable]
    public class SocialGuildCreate : IL2cPacket
    {
        public Guild Guild { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildCreate;
        }
    }
    
    [Serializable]
    public class SocialGuildDisband : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildDisband;
        }
    }
    
    [Serializable]
    public class SocialGuildDonate : IL2cPacket
    {
        public Guild Guild { get; set; }
        public List<Item> ItemDiff { get; set; }
        public int DonationCount { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildDonate;
        }
    }
    
    [Serializable]
    public class SocialGuildGetContribs : IL2cPacket
    {
        public List<GuildMemberContrib> Contribs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildGetContribs;
        }
    }
    
    [Serializable]
    public class SocialGuildGetNotice : IL2cPacket
    {
        public string Notice { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildGetNotice;
        }
    }
    
    [Serializable]
    public class SocialGuildJoin : IL2cPacket
    {
        public Guild Guild { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildJoin;
        }
    }
    
    [Serializable]
    public class SocialGuildKick : IL2cPacket
    {
        public UserId UserId { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildKick;
        }
    }
    
    [Serializable]
    public class SocialGuildLeave : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildLeave;
        }
    }
    
    [Serializable]
    public class SocialLookupGuild : IL2cPacket
    {
        public Guild Guild { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialLookupGuild;
        }
    }
    
    [Serializable]
    public class SocialGuildGetRanking : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildGetRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildGetMemberRanking : IL2cPacket
    {
        public GuildId GuildId { get; set; }
        public List<GuildMemberScore> Scores { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildGetMemberRanking;
        }
    }
    
    [Serializable]
    public class SocialGuildRecommend : IL2cPacket
    {
        public List<Guild> Guilds { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildRecommend;
        }
    }
    
    [Serializable]
    public class SocialGuildRename : IL2cPacket
    {
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildRename;
        }
    }
    
    [Serializable]
    public class SocialGuildChangeEmblem : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildChangeEmblem;
        }
    }
    
    [Serializable]
    public class SocialGuildReject : IL2cPacket
    {
        public UserId UserId { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildReject;
        }
    }
    
    [Serializable]
    public class SocialGuildSearch : IL2cPacket
    {
        public List<Guild> Guilds { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildSearch;
        }
    }
    
    [Serializable]
    public class SocialGuildStatus : IL2cPacket
    {
        public Guild Guild { get; set; }
        public int DonationCount { get; set; }
        public bool JoinedToday { get; set; }
        public int BulkCashback { get; set; }
        public bool AssumedMaster { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialGuildStatus;
        }
    }
    
    [Serializable]
    public class SocialFriendAccept : IL2cPacket
    {
        public UserId InvitorUserId { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialFriendAccept;
        }
    }
    
    [Serializable]
    public class SocialLookupPlayer : IL2cPacket
    {
        public UserId UserId { get; set; }
        public RegServer RegServer { get; set; }
        public bool IsOnline { get; set; }
        public string GuildName { get; set; }
        public LookupBasic Basic { get; set; }
        public LookupMate Mate { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialLookupPlayer;
        }
    }
    
    [Serializable]
    public class SocialTranslateChat : IL2cPacket
    {
        public string ClientKey { get; set; }
        public string TargetMessage { get; set; }
        public EClientLanguage TargetLang { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.SocialTranslateChat;
        }
    }
    
    [Serializable]
    public class TalentCreate : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.TalentCreate;
        }
    }
    
    [Serializable]
    public class TalentCreateAuto : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.TalentCreateAuto;
        }
    }
    
    [Serializable]
    public class TalentCreateAutoSet : IL2cPacket
    {
        public int Batch { get; set; }
        public TalentAutoCfgProperty Property { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TalentCreateAutoSet;
        }
    }
    
    [Serializable]
    public class TalentConfirm : IL2cPacket
    {
        public int TargetPreset { get; set; }
        public Reward Reward { get; set; }
        public bool NeedTalentUpdate { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TalentConfirm;
        }
    }
    
    [Serializable]
    public class TalentDarkLvUp : IL2cPacket
    {
        public int DarkLv { get; set; }
        public int PaidInstallment { get; set; }
        public Reward Reward { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TalentDarkLvUp;
        }
    }
    
    [Serializable]
    public class TalentPresetNameSet : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TalentPresetNameSet;
        }
    }
    
    [Serializable]
    public class TalentPresetNameUnset : IL2cPacket
    {
        public int Preset { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TalentPresetNameUnset;
        }
    }
    
    [Serializable]
    public class WeaponMasteryEnchant : IL2cPacket
    {
        public int MasterySlot { get; set; }
        public int Step { get; set; }
        public int Lv { get; set; }
        public int PaidInstallment { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.WeaponMasteryEnchant;
        }
    }
    
    [Serializable]
    public class WeaponMasteryReset : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.WeaponMasteryReset;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyStartCreate : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.HeroMasekiAlchemyStartCreate;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyFinishCreate : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroMasekiAlchemyFinishCreate;
        }
    }
    
    [Serializable]
    public class HeroMasekiAlchemyEnchant : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroMasekiAlchemyEnchant;
        }
    }
    
    [Serializable]
    public class HeroLumiSetPresetName : IL2cPacket
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroLumiSetPresetName;
        }
    }
    
    [Serializable]
    public class HeroLumiGazua : IL2cPacket
    {
        public LumiLv LumiLv { get; set; }
        public LumiPreset LumiPreset { get; set; }
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroLumiGazua;
        }
    }
    
    [Serializable]
    public class HeroLumiChangeLock : IL2cPacket
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
        public bool Locked { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroLumiChangeLock;
        }
    }
    
    [Serializable]
    public class HeroLumiGetLvReward : IL2cPacket
    {
        public LumiLv LumiLv { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroLumiGetLvReward;
        }
    }
    
    [Serializable]
    public class HeroCollectionUnlock : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroCollectionUnlock;
        }
    }
    
    [Serializable]
    public class HeroCollectionEnchantStar : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroCollectionEnchantStar;
        }
    }
    
    [Serializable]
    public class HeroCollectionEnchantLv : IL2cPacket
    {
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.HeroCollectionEnchantLv;
        }
    }
    
    [Serializable]
    public class PvpArenaRegister : IL2cPacket
    {
        public RegServer RegServer { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaRegister;
        }
    }
    
    [Serializable]
    public class PvpArenaHome : IL2cPacket
    {
        public RegServer RegServer { get; set; }
        public int PreSettlementMarginSec { get; set; }
        public int PostSettlementMarginSec { get; set; }
        public PvpAttackMults PvpAttackMults { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaHome;
        }
    }
    
    [Serializable]
    public class PvpArenaGetCandidates : IL2cPacket
    {
        public I64Id TopTimeUs { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaGetCandidates;
        }
    }
    
    [Serializable]
    public class PvpArenaEnter : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public UserId UserId { get; set; }
        public LookupBasic Basic { get; set; }
        public LookupMate Mate { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaEnter;
        }
    }
    
    [Serializable]
    public class PvpArenaWin : IL2cPacket
    {
        public UserId UserId { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaWin;
        }
    }
    
    [Serializable]
    public class PvpArenaLose : IL2cPacket
    {
        public UserId UserId { get; set; }
        public List<Item> ItemStatus { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.PvpArenaLose;
        }
    }
    
    [Serializable]
    public class TrackAchievementReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public int Lv { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackAchievementReward;
        }
    }
    
    [Serializable]
    public class TrackDayMissionGetClearReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackDayMissionGetClearReward;
        }
    }
    
    [Serializable]
    public class TrackEventGazua : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackEventGazua;
        }
    }
    
    [Serializable]
    public class TrackEventSelectSummonItem : IL2cPacket
    {
        public EL2cType PacketType()
        {
            return EL2cType.TrackEventSelectSummonItem;
        }
    }
    
    [Serializable]
    public class TrackEventGetSummonAccReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackEventGetSummonAccReward;
        }
    }
    
    [Serializable]
    public class TrackEventPassDeposit : IL2cPacket
    {
        public TrackDiff TrackDiff { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackEventPassDeposit;
        }
    }
    
    [Serializable]
    public class TrackFestivalReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackFestivalReward;
        }
    }
    
    [Serializable]
    public class TrackGuideQuestReward : IL2cPacket
    {
        public bool Rewarded { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackGuideQuestReward;
        }
    }
    
    [Serializable]
    public class TrackHuntWantedQuestReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackHuntWantedQuestReward;
        }
    }
    
    [Serializable]
    public class TrackPassGetAccReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackPassGetAccReward;
        }
    }
    
    [Serializable]
    public class TrackPassGetReward : IL2cPacket
    {
        public int LastRewardedLv { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackPassGetReward;
        }
    }
    
    [Serializable]
    public class TrackPassRewardQuest : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackPassRewardQuest;
        }
    }
    
    [Serializable]
    public class TrackQuestReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public TrackDiff TrackDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackQuestReward;
        }
    }
    
    [Serializable]
    public class TrackQuestGetAccReward : IL2cPacket
    {
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackQuestGetAccReward;
        }
    }
    
    [Serializable]
    public class TrackCouponRedeem : IL2cPacket
    {
        public string RedeemCode { get; set; }
        public List<Item> ItemDiff { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackCouponRedeem;
        }
    }
    
    [Serializable]
    public class TrackStatus : IL2cPacket
    {
        public int DailyResetTimer { get; set; }
        public List<PlayTrack> PlayTracks { get; set; }
        public RegServer RegServer { get; set; }
        public EL2cType PacketType()
        {
            return EL2cType.TrackStatus;
        }
    }
    
}
