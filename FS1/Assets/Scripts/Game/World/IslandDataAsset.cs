using UnityEngine;

namespace FS1.Game.World
{
    [CreateAssetMenu(
        fileName = "IslandData",
        menuName = "FS1/World/Island Data")]
    public sealed class IslandDataAsset : ScriptableObject
    {
        [SerializeField]
        private IslandData data;

        public IslandData Data
        {
            get => data;
            set => data = value;
        }
    }
}
