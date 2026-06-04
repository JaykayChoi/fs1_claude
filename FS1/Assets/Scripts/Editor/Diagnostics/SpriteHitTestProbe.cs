using FS1.Game.World;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    /// <summary>
    /// One-shot functional probe for SpriteHitTest, fired from the menu so it
    /// runs without Play mode. Loads a real facility sprite, builds a temporary
    /// SpriteRenderer at the origin, and asserts the alpha-outline judgment:
    /// transparent AABB corners reject, the opaque building body accepts, and
    /// flipX mirrors the judgment exactly. Logs a PASS/FAIL summary with the
    /// [SpriteHitTestProbe] prefix.
    /// </summary>
    public static class SpriteHitTestProbe
    {
        private const string SpritePath =
            "Assets/Content/Homestead/Art/Facility/Facility_Mill.png";

        [MenuItem("FS1/Test/Run SpriteHitTest Probe")]
        public static void Run()
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
            if (sprite == null)
            {
                Debug.LogError($"[SpriteHitTestProbe] sprite not found at {SpritePath}");
                return;
            }

            int shapeCount = sprite.GetPhysicsShapeCount();
            Debug.Log(
                $"[SpriteHitTestProbe] sprite={sprite.name}, physicsShapes={shapeCount}, "
                + $"boundsSize={sprite.bounds.size}, pivot={sprite.pivot}, ppu={sprite.pixelsPerUnit}");

            // A probe against a sprite with no outline would silently pass everything
            // (bounds fallback), which is not what this probe verifies — fail loudly.
            if (shapeCount == 0)
            {
                Debug.LogError("[SpriteHitTestProbe] FAIL: no physics shape on facility sprite.");
                return;
            }

            GameObject go = new GameObject("SpriteHitTestProbe_Temp");
            try
            {
                SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                go.transform.position = Vector3.zero;

                // Transform sits at the origin, so world == sprite-local space and
                // points can be derived directly from the local bounds.
                Bounds b = sprite.bounds;
                float w = b.size.x;
                float h = b.size.y;

                // Bottom corners of the AABB: an isometric building narrows to its
                // south vertex at bottom-center, so both bottom corners of the
                // rectangle are transparent padding.
                Vector2 bottomLeft = new Vector2(b.min.x + w * 0.02f, b.min.y + h * 0.02f);
                Vector2 bottomRight = new Vector2(b.max.x - w * 0.02f, b.min.y + h * 0.02f);

                // Geometric center of the bounds: the building body — opaque.
                Vector2 center = b.center;

                int passed = 0;
                int failed = 0;

                Check(sr, bottomLeft, false, "bottom-left corner (transparent)", ref passed, ref failed);
                Check(sr, bottomRight, false, "bottom-right corner (transparent)", ref passed, ref failed);
                Check(sr, center, true, "bounds center (opaque body)", ref passed, ref failed);

                // flipX equivalence: mirroring the renderer must equal mirroring the
                // query point about the pivot axis (x = 0 here). Verify on several
                // points: Contains(flipX, p) == Contains(noflip, mirror(p)).
                Vector2[] samples =
                {
                    bottomLeft,
                    bottomRight,
                    center,
                    new Vector2(b.min.x + w * 0.25f, b.min.y + h * 0.5f),
                    new Vector2(b.max.x - w * 0.1f, b.min.y + h * 0.75f),
                };
                bool mirrorOk = true;
                foreach (Vector2 p in samples)
                {
                    sr.flipX = false;
                    bool mirrored = SpriteHitTest.Contains(sr, new Vector2(-p.x, p.y));
                    sr.flipX = true;
                    bool flipped = SpriteHitTest.Contains(sr, p);
                    if (flipped != mirrored)
                    {
                        mirrorOk = false;
                        Debug.LogError(
                            $"[SpriteHitTestProbe] FAIL flipX mismatch at {p}: "
                            + $"flipped={flipped}, mirrored={mirrored}");
                    }
                }
                sr.flipX = false;
                if (mirrorOk)
                {
                    passed++;
                    Debug.Log("[SpriteHitTestProbe] PASS flipX mirror equivalence (5 samples)");
                }
                else
                {
                    failed++;
                }

                Debug.Log($"[SpriteHitTestProbe] === {passed} passed, {failed} failed ===");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static void Check(
            SpriteRenderer sr, Vector2 point, bool expected, string label,
            ref int passed, ref int failed)
        {
            bool actual = SpriteHitTest.Contains(sr, point);
            if (actual == expected)
            {
                passed++;
                Debug.Log($"[SpriteHitTestProbe] PASS {label}: Contains={actual}");
            }
            else
            {
                failed++;
                Debug.LogError(
                    $"[SpriteHitTestProbe] FAIL {label}: expected {expected}, got {actual} at {point}");
            }
        }
    }
}
