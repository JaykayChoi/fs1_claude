using System.IO;
using FS1.Game.World;
using UnityEditor;

namespace FS1.Editor
{
    /// <summary>
    /// Editor-only invalidation hooks for SpriteHitTest's static outline cache.
    ///
    /// The cache assumes sprite physics shapes are immutable, which holds in a
    /// player build but not in the editor:
    /// - Editing a Custom Physics Shape in the Sprite Editor triggers a texture
    ///   reimport that refreshes the SAME managed Sprite instance in place, so
    ///   the stale cache entry keeps matching and would serve pre-edit geometry
    ///   to both the hit test and the Scene-view gizmo.
    /// - With "Enter Play Mode Options" set to skip domain reload, statics
    ///   survive into the play session, so a cache built in edit mode would be
    ///   judged against during play.
    ///
    /// Both hooks simply drop the whole cache — it refills lazily on the next
    /// query, and a full rebuild is one GetPhysicsShape pass per visible sprite.
    /// Per-entry eviction is not possible anyway: reimport preserves instance
    /// identity, so there is no "old key" to remove.
    /// </summary>
    public sealed class SpriteHitTestCacheInvalidator : AssetPostprocessor
    {
        // Texture source extensions whose reimport can change a sprite's physics
        // shape. Script or prefab imports cannot, so they are ignored (script
        // recompiles reset statics via domain reload regardless).
        private static readonly string[] TextureExtensions =
        {
            ".png", ".jpg", ".jpeg", ".psd", ".tga",
        };

        [InitializeOnEnterPlayMode]
        private static void OnEnterPlayMode(EnterPlayModeOptions options)
        {
            SpriteHitTest.ClearCache();
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths)
        {
            foreach (string path in importedAssets)
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                foreach (string textureExtension in TextureExtensions)
                {
                    if (extension == textureExtension)
                    {
                        SpriteHitTest.ClearCache();
                        return;
                    }
                }
            }
        }
    }
}
