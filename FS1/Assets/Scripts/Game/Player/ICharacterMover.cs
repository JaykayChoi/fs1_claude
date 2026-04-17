using UnityEngine;

namespace FS1.Game.Player
{
    // HayDay 모드에서 캐릭터 자동 이동 방향을 제공하는 인터페이스.
    // 실제 AI 로직(patrol, task-based)은 이 인터페이스를 구현해 교체한다.
    public interface ICharacterMover
    {
        Vector2 GetMoveDirection();
    }
}
