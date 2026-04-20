using UnityEngine;

namespace FS1.Core.Config
{
    public enum ControlMode { Manual, Auto }

    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject
    {
        public ControlMode controlMode = ControlMode.Manual;
    }
}
