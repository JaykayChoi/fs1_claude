using UnityEngine;

namespace FS1.Game.Camera
{
    /// <summary>
    /// Runtime safety net that forces TransparencySortMode.CustomAxis with axis
    /// (0, 1, 0) on the camera. Belt-and-braces in case the URP 2D Renderer Data
    /// asset's sort setting is overridden by a build-time renderer override.
    /// </summary>
    [RequireComponent(typeof(UnityEngine.Camera))]
    public sealed class CameraTransparencySortSetup : MonoBehaviour
    {
        private void Awake()
        {
            UnityEngine.Camera cam = GetComponent<UnityEngine.Camera>();
            cam.transparencySortMode = TransparencySortMode.CustomAxis;
            cam.transparencySortAxis = new Vector3(0f, 1f, 0f);
        }
    }
}
