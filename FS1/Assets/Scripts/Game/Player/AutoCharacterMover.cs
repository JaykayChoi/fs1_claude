using UnityEngine;

namespace FS1.Game.Player
{
    /// <summary>
    /// Option B Auto mode: continuous steer toward a clicked world target.
    /// Returns a unit direction vector for PlayerController to consume; physics
    /// blocking is handled by the collider tilemap so no path planning is needed.
    /// Subscribe SetTarget / ClearTarget from the click handler.
    /// </summary>
    public sealed class AutoCharacterMover : MonoBehaviour, ICharacterMover
    {
        [SerializeField]
        private Transform body;

        [Tooltip("World-space distance at which Mari is considered arrived.")]
        [SerializeField]
        private float arriveEpsilon = 0.1f;

        private Vector3? targetWorld;

        public bool HasTarget => targetWorld.HasValue;

        public void SetTarget(Vector3 worldPosition)
        {
            targetWorld = worldPosition;
        }

        public void ClearTarget()
        {
            targetWorld = null;
        }

        public Vector2 GetMoveDirection()
        {
            if (!targetWorld.HasValue)
            {
                return Vector2.zero;
            }

            Transform t = body != null ? body : transform;
            Vector2 delta = (Vector2)(targetWorld.Value - t.position);
            if (delta.sqrMagnitude <= arriveEpsilon * arriveEpsilon)
            {
                targetWorld = null;
                return Vector2.zero;
            }
            return delta.normalized;
        }
    }
}
