using FS1.Game.Ocean.Rendering;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Drives the active IWorldRenderer each frame.
    /// Added at runtime by OceanSceneManager to avoid MonoBehaviour dependency on the interface.
    /// </summary>
    public sealed class WorldTilemapRendererDriver : MonoBehaviour
    {
        private IWorldRenderer worldRenderer;
        private OceanCamera oceanCamera;

        public void Init(IWorldRenderer wr, OceanCamera cam)
        {
            worldRenderer = wr;
            oceanCamera = cam;
        }

        private void LateUpdate()
        {
            if (worldRenderer == null || oceanCamera == null) return;

            float zoom = oceanCamera.ZoomScale;
            int viewW = Mathf.CeilToInt(oceanCamera.ViewW) + 2;
            int viewH = Mathf.CeilToInt(oceanCamera.ViewH) + 2;

            worldRenderer.Render(oceanCamera.CameraWorldPos, oceanCamera.SubPixelOffset, viewW, viewH, zoom);
        }
    }
}
