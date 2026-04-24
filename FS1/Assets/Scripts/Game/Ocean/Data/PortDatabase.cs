using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.Ocean.Data
{
    [CreateAssetMenu(fileName = "PortDatabase", menuName = "FS1/Ocean/PortDatabase")]
    public sealed class PortDatabase : ScriptableObject
    {
        public List<PortEntry> ports = new List<PortEntry>();
    }
}
