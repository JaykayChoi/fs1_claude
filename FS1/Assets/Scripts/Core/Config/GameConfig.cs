using FS1.Game.Ocean;
using UnityEngine;

namespace FS1.Core.Config
{
    public enum ControlMode { Manual, Auto }

    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject, IOceanConfig
    {
        public ControlMode controlMode = ControlMode.Manual;

        [Header("Homestead Expansion (temporary; will move to server data)")]
        [Tooltip("Number of times the homestead area has been expanded. 0 = initial HomesteadInitialOwnedAreaSideLengthInTiles.")]
        public int expansionCount;

        [Header("Homestead Map Settings")]
        public int HomesteadMapSideLengthInTiles = 200;
        public int HomesteadSeaBandWidth = 49;
        public int HomesteadSandSeaBandWidth = 1;
        public int HomesteadSandBandWidth = 1;
        public int HomesteadGrassSandBandWidth = 1;

        [Header("Ocean Settings")]
        public OceanSpeedMode oceanSpeedMode = OceanSpeedMode.Fixed;

        [Range(1f, 20f)]
        public float oceanFixedSpeed = 5f;

        public bool oceanOnlyCanMoveToPort;

        [Range(0.05f, 1f)]
        public float minZoom = 0.05f;

        [Range(1f, 16f)]
        public float maxZoom = 4f;

        OceanSpeedMode IOceanConfig.OceanSpeedMode => oceanSpeedMode;
        float IOceanConfig.OceanFixedSpeed => oceanFixedSpeed;
        bool IOceanConfig.OceanOnlyCanMoveToPort => oceanOnlyCanMoveToPort;
        float IOceanConfig.MinZoom => minZoom;
        float IOceanConfig.MaxZoom => maxZoom;
    }
}
