using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.E2C
{
    public static class E2cProtocol
    {
        public const int Version = 1;
    }
    public enum EE2cType
    {
    Status = 0,
    }

    public static class EE2cTypeExtensions
    {
        public const int Max = 1;

        public static bool IsValid(this EE2cType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IE2cPacket
    {
        EE2cType PacketType();
    }
    [Serializable]
    public class Status : IE2cPacket
    {
        public string Locale { get; set; }
        public bool NeedUpdate { get; set; }
        public bool ForceUpdate { get; set; }
        public bool NeedReview { get; set; }
        public bool MaintenanceOn { get; set; }
        public long MaintenanceStart { get; set; }
        public long MaintenanceEnd { get; set; }
        public string PatchUrl { get; set; }
        public string ServerUrl { get; set; }
        public string ChatUrl { get; set; }
        public string PreferenceUrl { get; set; }
        public List<KvPair> KvForClient { get; set; }
        public EE2cType PacketType()
        {
            return EE2cType.Status;
        }
    }
    
}
