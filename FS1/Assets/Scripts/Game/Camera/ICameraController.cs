using UnityEngine;

namespace FS1.Game.Camera
{
    public interface ICameraController
    {
        Vector3 Position { get; }
        float ZoomScale { get; }
        void ResetPan();
    }
}
