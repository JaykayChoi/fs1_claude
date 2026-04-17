using UnityEngine;

namespace FS1.Game.Player
{
    // HayDay 모드 자동이동 placeholder.
    // TODO: patrol 또는 task-based 이동 로직으로 교체.
    public sealed class AutoCharacterMover : MonoBehaviour, ICharacterMover
    {
        public Vector2 GetMoveDirection() => Vector2.zero;
    }
}
