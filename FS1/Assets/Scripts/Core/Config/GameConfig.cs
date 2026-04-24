using FS1.Game.Ocean;
using UnityEngine;

namespace FS1.Core.Config
{
    public enum ControlMode { Manual, Auto }

    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject, IOceanConfig
    {
        public ControlMode controlMode = ControlMode.Manual;

        [Header("Ocean Settings")]
        public OceanSpeedMode oceanSpeedMode = OceanSpeedMode.Fixed;

        [Range(1f, 20f)]
        public float oceanFixedSpeed = 5f;

        public OceanRendererMode oceanRendererMode = OceanRendererMode.Shader;

        public bool oceanOnlyCanMoveToPort;

        OceanSpeedMode IOceanConfig.OceanSpeedMode => oceanSpeedMode;
        float IOceanConfig.OceanFixedSpeed => oceanFixedSpeed;
        OceanRendererMode IOceanConfig.OceanRendererMode => oceanRendererMode;
        bool IOceanConfig.OceanOnlyCanMoveToPort => oceanOnlyCanMoveToPort;
    }
}
