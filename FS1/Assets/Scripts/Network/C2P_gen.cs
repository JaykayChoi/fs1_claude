using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.C2P
{
    public static class C2pProtocol
    {
        public const int Version = 1;
    }
    public enum EC2pType
    {
    Status = 0,
    Fetch = 1,
    Message = 2,
    Channels = 3,
    Join = 4,
    Leave = 5,
    }

    public static class EC2pTypeExtensions
    {
        public const int Max = 6;

        public static bool IsValid(this EC2pType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IC2pPacket
    {
        EC2pType PacketType();
    }
    [Serializable]
    public class Status : IC2pPacket
    {
        public EC2pType PacketType()
        {
            return EC2pType.Status;
        }
    }
    
    [Serializable]
    public class Fetch : IC2pPacket
    {
        public long ReqTime { get; set; }
        public EC2pType PacketType()
        {
            return EC2pType.Fetch;
        }
    }
    
    [Serializable]
    public class Message : IC2pPacket
    {
        public ChannelId ChanId { get; set; }
        public string Msg { get; set; }
        public EC2pType PacketType()
        {
            return EC2pType.Message;
        }
    }
    
    [Serializable]
    public class Channels : IC2pPacket
    {
        public bool All { get; set; }
        public EC2pType PacketType()
        {
            return EC2pType.Channels;
        }
    }
    
    [Serializable]
    public class Join : IC2pPacket
    {
        public ChannelId ChanId { get; set; }
        public EC2pType PacketType()
        {
            return EC2pType.Join;
        }
    }
    
    [Serializable]
    public class Leave : IC2pPacket
    {
        public ChannelId ChanId { get; set; }
        public EC2pType PacketType()
        {
            return EC2pType.Leave;
        }
    }
    
}
