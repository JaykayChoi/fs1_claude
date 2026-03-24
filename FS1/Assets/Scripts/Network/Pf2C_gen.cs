using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.Pf2C
{
    public static class Pf2cProtocol
    {
        public const int Version = 1;
    }
    public enum EPf2cType
    {
    Read = 0,
    Write = 1,
    Delete = 2,
    }

    public static class EPf2cTypeExtensions
    {
        public const int Max = 3;

        public static bool IsValid(this EPf2cType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IPf2cPacket
    {
        EPf2cType PacketType();
    }
    [Serializable]
    public class Read : IPf2cPacket
    {
        public string Preference { get; set; }
        public long LastModifiedInSec { get; set; }
        public EPf2cType PacketType()
        {
            return EPf2cType.Read;
        }
    }
    
    [Serializable]
    public class Write : IPf2cPacket
    {
        public long LastModifiedInSec { get; set; }
        public EPf2cType PacketType()
        {
            return EPf2cType.Write;
        }
    }
    
    [Serializable]
    public class Delete : IPf2cPacket
    {
        public EPf2cType PacketType()
        {
            return EPf2cType.Delete;
        }
    }
    
}
