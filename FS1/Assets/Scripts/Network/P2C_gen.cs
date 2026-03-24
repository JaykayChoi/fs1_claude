using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.P2C
{
    public static class P2cProtocol
    {
        public const int Version = 1;
    }
    public enum EP2cType
    {
    Status = 0,
    Fetch = 1,
    Msg = 2,
    Channels = 3,
    Join = 4,
    Leave = 5,
    }

    public static class EP2cTypeExtensions
    {
        public const int Max = 6;

        public static bool IsValid(this EP2cType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IP2cPacket
    {
        EP2cType PacketType();
    }
    [Serializable]
    public class Status : IP2cPacket
    {
        public int FetchIntervalInSec { get; set; }
        public List<ChatChannel> Channels { get; set; }
        public EP2cType PacketType()
        {
            return EP2cType.Status;
        }
    }
    
    [Serializable]
    public class Fetch : IP2cPacket
    {
        public long ReqTime { get; set; }
        public List<PushdEvent> Events { get; set; }
        public EP2cType PacketType()
        {
            return EP2cType.Fetch;
        }
    }
    
    [Serializable]
    public class Msg : IP2cPacket
    {
        public EP2cType PacketType()
        {
            return EP2cType.Msg;
        }
    }
    
    [Serializable]
    public class Channels : IP2cPacket
    {
        public List<ChatChannel> ChannelList { get; set; }
        public EP2cType PacketType()
        {
            return EP2cType.Channels;
        }
    }
    
    [Serializable]
    public class Join : IP2cPacket
    {
        public ChatChannel Channel { get; set; }
        public EP2cType PacketType()
        {
            return EP2cType.Join;
        }
    }
    
    [Serializable]
    public class Leave : IP2cPacket
    {
        public ChannelId ChanId { get; set; }
        public EP2cType PacketType()
        {
            return EP2cType.Leave;
        }
    }
    
}
