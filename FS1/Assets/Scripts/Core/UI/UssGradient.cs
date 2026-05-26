using UnityEngine;

namespace FS1.Core.UI
{
    /// <summary>
    /// Runtime gradient texture factory for UI Toolkit elements.
    /// USS does not support <c>linear-gradient()</c>, so gradients must be
    /// applied as <c>Texture2D</c> background images from C#.
    /// Callers MUST <c>Object.Destroy</c> returned textures when no longer
    /// needed (typically in <c>OnDestroy</c>) to avoid GPU memory leaks.
    /// </summary>
    public static class UssGradient
    {
        /// <summary>
        /// Creates a horizontal 1-pixel-tall gradient texture that lerps
        /// from <paramref name="left"/> to <paramref name="right"/>.
        /// The texture uses <c>Clamp</c> wrap mode and <c>Bilinear</c>
        /// filtering so it stretches cleanly across any element width.
        /// </summary>
        /// <param name="left">Color at the left edge (u = 0).</param>
        /// <param name="right">Color at the right edge (u = 1).</param>
        /// <param name="width">
        /// Texture width in pixels. 128 is sufficient for a smooth
        /// perceptual gradient; higher values waste memory with no
        /// visible benefit.
        /// </param>
        /// <returns>
        /// A new <see cref="Texture2D"/> owned by the caller. Must be
        /// destroyed via <c>Object.Destroy</c> when done.
        /// </returns>
        public static Texture2D CreateHorizontal(Color left, Color right, int width = 128)
        {
            var tex = new Texture2D(width, 1, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            for (int x = 0; x < width; x++)
            {
                // Normalize x to [0, 1] for the lerp parameter.
                float t = width > 1 ? (float)x / (width - 1) : 0f;
                tex.SetPixel(x, 0, Color.Lerp(left, right, t));
            }

            tex.Apply();
            return tex;
        }
    }
}
