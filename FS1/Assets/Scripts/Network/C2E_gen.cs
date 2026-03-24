using System;
using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Network;




namespace FS1.Network.C2E
{
    public static class C2eProtocol
    {
        public const int Version = 1;
    }
    public enum EC2eType
    {
    Status = 0,
    }

    public static class EC2eTypeExtensions
    {
        public const int Max = 1;

        public static bool IsValid(this EC2eType val)
        {
            return (int)val >= 0 && (int)val < Max;
        }
    }

    public interface IC2ePacket
    {
        EC2eType PacketType();
    }
    [Serializable]
    public class Status : IC2ePacket
    {
        public string Platform { get; set; }
        public string Version { get; set; }
        public EC2eType PacketType()
        {
            return EC2eType.Status;
        }
    }
    
}
