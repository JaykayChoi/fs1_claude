using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Errors;




namespace FS1.Network
{
    [Serializable]
    public class Error
    {
        public Proto Info { get; set; }
    }
    
    [Serializable]
    public class KvPair
    {
        public string Key { get; set; }
        public string Value { get; set; }
    }
    
    [Serializable]
    public class LoginClient
    {
        public int C2LVersion { get; set; }
        public int L2CVersion { get; set; }
        public string DeviceId { get; set; }
        public string Platform { get; set; }
        public string AppVersion { get; set; }
        public EClientLanguage Lang { get; set; }
        public string Region { get; set; }
    }
    
    [Serializable]
    public class AccountSummary
    {
        public AccountId AccountId { get; set; }
        public UserId UserId { get; set; }
        public string Nickname { get; set; }
        public int StageDifficulty { get; set; }
        public int HeroLv { get; set; }
    }
    
    [Serializable]
    public class ToggleContent
    {
        public EToggleContent Content { get; set; }
        public bool Enabled { get; set; }
    }
    
    [Serializable]
    public class ClientCacheJson
    {
        public EClientCacheJson Name { get; set; }
        public string JsonStr { get; set; }
    }
    
    [Serializable]
    public class DgScore
    {
        public double HighestScore { get; set; }
        public int HighestLv { get; set; }
        public int Rank { get; set; }
        public int ResetCounter { get; set; }
        public bool HasPendingRewards { get; set; }
    }
    
    [Serializable]
    public class Item
    {
        public ItemId Id { get; set; }
        public ItemNo No { get; set; }
        public I64Id Amount { get; set; }
        public int Lv { get; set; }
        public string Opt { get; set; }
    }
    
    [Serializable]
    public class StackDropItem
    {
        public ItemNo No { get; set; }
        public I64Id Amount { get; set; }
    }
    
    [Serializable]
    public class ExchangedSummonItem
    {
        public int Slot { get; set; }
    }
    
    [Serializable]
    public class LvItem
    {
        public ItemNo No { get; set; }
        public int Lv { get; set; }
    }
    
    [Serializable]
    public class OptItem
    {
        public ItemNo No { get; set; }
        public string Opt { get; set; }
    }
    
    [Serializable]
    public class MonDropInfo
    {
        public List<Item> Items { get; set; }
    }
    
    [Serializable]
    public class HeroStat
    {
        public double StatVal { get; set; }
    }
    
    [Serializable]
    public class LumiSlot
    {
        public bool Locked { get; set; }
        public HeroStat Stat { get; set; }
        public double MaxStatVal { get; set; }
    }
    
    [Serializable]
    public class LumiPreset
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public List<LumiSlot> Slots { get; set; }
    }
    
    [Serializable]
    public class LumiLv
    {
        public int Exp { get; set; }
        public int RewardedLv { get; set; }
    }
    
    [Serializable]
    public class MasekiPos
    {
        public int Preset { get; set; }
        public int SlotIndex { get; set; }
    }
    
    [Serializable]
    public class IapReceipt
    {
        public EIapStore IapStore { get; set; }
        public string TransactionId { get; set; }
    }
    
    [Serializable]
    public class IapPurchaseInfo
    {
        public IapReceipt Receipt { get; set; }
    }
    
    [Serializable]
    public class Reward
    {
        public List<Item> OkItems { get; set; }
        public List<ItemNo> NgItems { get; set; }
        public int Lv { get; set; }
    }
    
    [Serializable]
    public class RewardEx
    {
        public List<Item> OkItemStatus { get; set; }
        public List<ItemNo> NgItems { get; set; }
        public int Lv { get; set; }
    }
    
    [Serializable]
    public class UniqueItemOptTc
    {
        public I64Id StartUs { get; set; }
        public I64Id EndUs { get; set; }
    }
    
    [Serializable]
    public class UniqueItemOptMs
    {
        public bool DecomposeLocked { get; set; }
        public bool EnchantLocked { get; set; }
        public List<HeroStat> Native { get; set; }
        public List<HeroStat> Bonus { get; set; }
        public List<HeroStat> Enchant { get; set; }
    }
    
    [Serializable]
    public class LocalText
    {
        public string Locale { get; set; }
        public string Content { get; set; }
    }
    
    [Serializable]
    public class TalentAutoCfgProperty
    {
        public int Preset { get; set; }
        public bool Use { get; set; }
    }
    
    [Serializable]
    public class CpSub
    {
        public int Preset { get; set; }
        public int SubPreset { get; set; }
    }
    
    [Serializable]
    public class CpContent
    {
        public int Preset { get; set; }
    }
    
    [Serializable]
    public class CombatPreset
    {
        public int Preset { get; set; }
        public string Name { get; set; }
        public List<int> SubPresets { get; set; }
    }
    
    [Serializable]
    public class RegServer
    {
        public ServerId ServerId { get; set; }
        public ClusterId ClusterId { get; set; }
        public short ServerFlag { get; set; }
        public int ServerAge { get; set; }
    }
    
    [Serializable]
    public class PlayServer
    {
        public ServerId ServerId { get; set; }
        public ClusterId ClusterId { get; set; }
    }
    
    [Serializable]
    public class PlayerStageRank
    {
        public UserId UserId { get; set; }
        public string Nickname { get; set; }
        public int Lv { get; set; }
        public int Rank { get; set; }
        public int Difficulty { get; set; }
        public I64Id WinTimeUs { get; set; }
    }
    
    [Serializable]
    public class PlayerRank
    {
        public UserId UserId { get; set; }
        public string Nickname { get; set; }
        public int Lv { get; set; }
        public int Rank { get; set; }
        public double Score { get; set; }
        public I64Id WinTimeUs { get; set; }
    }
    
    [Serializable]
    public class PvpAttackMults
    {
        public List<double> Girl { get; set; }
        public List<double> Lord { get; set; }
        public List<double> Mate { get; set; }
    }
    
    [Serializable]
    public class ChatChannel
    {
        public ChannelId ChanId { get; set; }
        public string ChanName { get; set; }
    }
    
    [Serializable]
    public class ChatMsg
    {
        public ChannelId ChanId { get; set; }
        public UserId UserId { get; set; }
        public string UserName { get; set; }
        public string Payload { get; set; }
    }
    
    [Serializable]
    public class PushdEvent
    {
        public EPushdEventType Type { get; set; }
        public ChatMsg Msg { get; set; }
    }
    
    [Serializable]
    public class WeaponMasterySlot
    {
        public int MasterySlot { get; set; }
        public int Step { get; set; }
        public int Lv { get; set; }
        public int PaidInstallment { get; set; }
    }
    
    [Serializable]
    public class PlayTrack
    {
        public string Key { get; set; }
        public int Value { get; set; }
    }
    
    [Serializable]
    public class TrackDiff
    {
    }
    
    [Serializable]
    public class SystemItemMsg
    {
        public string UserName { get; set; }
        public ItemNo ItemNo { get; set; }
        public I64Id ItemAmount { get; set; }
        public ServerId ServerId { get; set; }
    }
    
    [Serializable]
    public class AssumeGuildMasterMsg
    {
        public UserId OldMasterId { get; set; }
        public string OldMasterName { get; set; }
    }
    
    [Serializable]
    public class L10NMsg
    {
        public List<LocalText> Content { get; set; }
    }
    
    [Serializable]
    public class ComebackConfig
    {
        public double NormalDiamondRate { get; set; }
        public bool EventEnabled { get; set; }
        public double EventDiamondRate { get; set; }
        public int InactiveDays { get; set; }
        public I64Id EventStartUs { get; set; }
        public I64Id EventEndUs { get; set; }
    }
    
    [Serializable]
    public class ComebackServer
    {
        public UserId UserId { get; set; }
        public ServerId ServerId { get; set; }
        public EUserBanStatus BanStatus { get; set; }
        public string Nickname { get; set; }
        public int Level { get; set; }
        public I64Id LastLoginUs { get; set; }
        public int PaidCash { get; set; }
        public int RebateDiamond { get; set; }
    }
    
    [Serializable]
    public class User
    {
        public UserId UserId { get; set; }
        public ServerId ServerId { get; set; }
        public ClusterId ClusterId { get; set; }
        public int Level { get; set; }
        public I64Id LastLoginUs { get; set; }
        public EUserBanStatus BanStatus { get; set; }
    }
    
    [Serializable]
    public class Friend
    {
        public UserId UserId { get; set; }
        public int Lv { get; set; }
    }
    
    [Serializable]
    public class UserGuild
    {
        public GuildId GuildId { get; set; }
        public int GuildDonationCount { get; set; }
        public int GuildDonationResetCounter { get; set; }
        public int GuildBulkCashback { get; set; }
        public int GuildBulkCashbackResetCounter { get; set; }
    }
    
    [Serializable]
    public class GuildMember
    {
        public UserId UserId { get; set; }
        public string Nickname { get; set; }
        public int Lv { get; set; }
        public bool IsOnline { get; set; }
        public I64Id LastLogoutUs { get; set; }
        public int BulkNegoPrice { get; set; }
        public int BulkBuyPrice { get; set; }
    }
    
    [Serializable]
    public class Guild
    {
        public GuildId GuildId { get; set; }
        public ServerId ServerId { get; set; }
        public string Name { get; set; }
        public int Exp { get; set; }
        public int Level { get; set; }
        public UserId MasterUserId { get; set; }
        public EGuildJoinPolicy JoinPolicy { get; set; }
        public List<UserId> ViceUserIds { get; set; }
        public int BulkPrice { get; set; }
        public int BulkDailyResetCounter { get; set; }
        public List<GuildMember> Members { get; set; }
        public List<GuildMember> Applicants { get; set; }
    }
    
    [Serializable]
    public class GuildMemberContrib
    {
        public UserId UserId { get; set; }
        public int Total { get; set; }
        public int Weekly { get; set; }
    }
    
    [Serializable]
    public class GuildMemberScore
    {
        public UserId UserId { get; set; }
        public double Score { get; set; }
    }
    
    [Serializable]
    public class LookupBasic
    {
        public string Nickname { get; set; }
        public ServerId ServerId { get; set; }
        public short ServerFlag { get; set; }
        public int Lv { get; set; }
        public double GirlCombatPower { get; set; }
        public double LordCombatPower { get; set; }
        public GuildId GuildId { get; set; }
        public I64Id LastLogoutUs { get; set; }
    }
    
    [Serializable]
    public class LookupMate
    {
        public int Lv { get; set; }
        public int DuelLv { get; set; }
    }
    
    [Serializable]
    public class VersionRedirection
    {
        public string Review { get; set; }
        public string Required { get; set; }
        public string Recommended { get; set; }
    }
    
    [Serializable]
    public class VersionInfo
    {
        public VersionRedirection Ios { get; set; }
        public VersionRedirection Aos { get; set; }
        public VersionRedirection Etc { get; set; }
    }
    
}
