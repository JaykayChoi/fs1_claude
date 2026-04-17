using UnityEngine;

namespace FS1.Core.Config
{
    public enum ViewMode { TopDown, QuarterView }
    public enum ControlMode { Manual, Auto }

    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject
    {
        public ViewMode viewMode = ViewMode.QuarterView;
        public ControlMode controlMode = ControlMode.Auto;
    }
}
