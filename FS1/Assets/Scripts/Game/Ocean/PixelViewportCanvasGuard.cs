using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Enforces the coordinate-system contract of the Ocean scene's UGUI canvas.
    ///
    /// This canvas is NOT a UI-layout canvas — it is a pixel-true world viewport that hosts
    /// the screen-space ocean shader (a stretched RawImage) plus world-following overlays
    /// (port markers, the ship). Those overlays are positioned every frame in real device
    /// pixels via OceanCoordConverter.WorldToScreen and written straight to
    /// RectTransform.anchoredPosition / sizeDelta. For that pixel math to land exactly where
    /// the shader draws the coastline, one canvas unit must equal one device pixel — i.e. the
    /// CanvasScaler must run in Constant Pixel Size with scaleFactor 1.
    ///
    /// If the scaler is switched to Scale With Screen Size (or scaleFactor != 1), the overlays
    /// are silently rescaled by the canvas and drift off their world positions at every
    /// resolution except the reference one. That regression is expensive to diagnose because
    /// the shader itself stays correct — only the overlays move. This guard fails loudly the
    /// moment the contract is broken, in the editor (OnValidate) and at runtime (Awake), so the
    /// mistake surfaces at author time instead of as a "markers drift" bug report.
    ///
    /// Corollary: do not parent ordinary scaling UI (HUD, popups, menus) under this canvas —
    /// those belong on the UI Toolkit layer, which scales independently.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    [RequireComponent(typeof(CanvasScaler))]
    public sealed class PixelViewportCanvasGuard : MonoBehaviour
    {
        private void Awake()
        {
            Validate();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            Validate();
        }
#endif

        private void Validate()
        {
            Canvas canvas = GetComponent<Canvas>();
            CanvasScaler scaler = GetComponent<CanvasScaler>();

            // OnValidate can fire during component construction/import before [RequireComponent]
            // has materialized these dependencies, where GetComponent transiently returns null.
            // Bail instead of throwing an NRE in the inspector — Validate re-runs once they exist.
            if (canvas == null || scaler == null)
            {
                return;
            }

            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                Debug.LogError(
                    $"[{nameof(PixelViewportCanvasGuard)}] '{name}' must be Screen Space - "
                    + "Overlay. This canvas is a pixel-true world viewport, not UI layout.",
                    this);
            }

            if (scaler.uiScaleMode != CanvasScaler.ScaleMode.ConstantPixelSize)
            {
                Debug.LogError(
                    $"[{nameof(PixelViewportCanvasGuard)}] '{name}' must use Constant Pixel "
                    + "Size. World overlays (port markers, ship) are positioned in device "
                    + "pixels; Scale With Screen Size makes them drift off-world at every "
                    + "non-reference resolution.",
                    this);
            }

            if (!Mathf.Approximately(scaler.scaleFactor, 1f))
            {
                Debug.LogError(
                    $"[{nameof(PixelViewportCanvasGuard)}] '{name}' must have CanvasScaler "
                    + $"scaleFactor = 1 (was {scaler.scaleFactor}). World-overlay positions "
                    + "are expressed in viewport pixels.",
                    this);
            }
        }
    }
}
