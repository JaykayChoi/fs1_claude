using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.C2Pf
{
    public static class C2pfProtocol
    {
        public const int Version = 1;
    }
    public enum EC2pfType
    {
    Read = 0,
    Write = 1,
    Delete = 2,
    }

    public static class EC2pfTypeExtensions
    {
        public const int Max = 3;

        public static bool IsValid(this EC2pfType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IC2pfPacket
    {
        EC2pfType PacketType();
    }
    [Serializable]
    public class Read : IC2pfPacket
    {
        public EC2pfType PacketType()
        {
            return EC2pfType.Read;
        }
    }
    
    [Serializable]
    public class Write : IC2pfPacket
    {
        public string Preference { get; set; }
        public EC2pfType PacketType()
        {
            return EC2pfType.Write;
        }
    }
    
    [Serializable]
    public class Delete : IC2pfPacket
    {
        public EC2pfType PacketType()
        {
            return EC2pfType.Delete;
        }
    }
    
}
