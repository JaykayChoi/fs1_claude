using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World
{
    /// <summary>
    /// Alpha-aware point-in-sprite hit test driven by a sprite's physics-shape
    /// outline. Facility sprites import with `spriteGenerateFallbackPhysicsShape`
    /// on, so every imported asset already carries an alpha-fitted polygon outline
    /// in sprite-local (pivot-relative, world-unit) space — we reuse it instead of
    /// GetPixel, which is impossible here because the sprites are `isReadable: 0`.
    ///
    /// Runs only on press frames, AFTER the caller's cheap AABB broad-phase
    /// (`SpriteRenderer.bounds.Contains`) has already passed, so the polygon test
    /// is the precise narrow-phase that rejects clicks landing on transparent
    /// corners of the bounding box.
    ///
    /// Main thread only. After cache warm-up there is zero per-call heap
    /// allocation: the build path uses one shared static buffer and the test path
    /// reads cached arrays by index. Pattern mirrors FS1.Core.Ocean.OceanPathfinder
    /// (pure static class with reusable static buffers).
    /// </summary>
    public static class SpriteHitTest
    {
        // Cache invariant: Sprites are immutable imported assets (or immutable
        // runtime placeholders created once). A Sprite instance's physics shape
        // never changes for the life of that instance, so the cache is never
        // invalidated at runtime — each Sprite is built exactly once and read
        // thereafter. Animator-driven facilities swap `sr.sprite` per frame, so
        // callers must pass the CURRENT sprite each call; each distinct Sprite
        // instance gets its own entry.
        //
        // Holding Sprite keys does NOT extend native asset lifetime (Unity
        // destroys native objects on Addressables release regardless of managed
        // references), and facility art stays resident for the scene's lifetime
        // anyway, so entries are bounded by the loaded art set. The immutability
        // assumption breaks only in the EDITOR — Custom Physics Shape reimports
        // refresh the SAME managed Sprite instance in place, and play sessions
        // without domain reload keep statics alive — so the editor-side
        // SpriteHitTestCacheInvalidator clears the cache on those events.
        private static readonly Dictionary<Sprite, List<Vector2[]>> ShapeCache =
            new Dictionary<Sprite, List<Vector2[]>>();

        // Single reusable buffer for the GetPhysicsShape build step. Reused across
        // every (one-time) build so warm-up itself stays low-garbage; only the
        // compact per-path arrays copied out of it are retained in the cache.
        private static readonly List<Vector2> ShapeBuffer = new List<Vector2>(64);

        // Returned for sprites with no physics shape so callers iterating the
        // result allocate nothing. Empty list = "no polygon, fall back to bounds".
        private static readonly List<Vector2[]> EmptyPaths = new List<Vector2[]>(0);

        /// <summary>
        /// True when <paramref name="worldPoint"/> lies inside the sprite's
        /// alpha outline. Coordinates are world units.
        ///
        /// Failure modes: a null renderer or null current sprite returns false.
        /// A sprite with no physics shape (e.g. a runtime placeholder created via
        /// Sprite.Create, which carries no fallback outline) returns true — the
        /// caller's AABB broad-phase already passed, so these stay clickable on
        /// bounds alone.
        /// </summary>
        public static bool Contains(SpriteRenderer sr, Vector2 worldPoint)
        {
            if (sr == null || sr.sprite == null)
            {
                return false;
            }

            // Convert the world click into the sprite's local space. The hit test
            // operates entirely in local space because the physics-shape points
            // are stored there (pivot-relative). InverseTransformPoint is used
            // even though facilities only translate + flipX (no rotation/scale),
            // so the test stays correct if a facility ever gains a parent
            // transform offset. For an unscaled transform local units == world
            // units, so no pixels-per-unit conversion is needed.
            Vector3 local3 = sr.transform.InverseTransformPoint(worldPoint);
            float localX = local3.x;
            float localY = local3.y;

            // flipX mirrors only RENDERING; the physics-shape points are NOT
            // flipped. So we mirror the TEST POINT instead of the shape: negate
            // the local x. SpriteRenderer.flipX mirrors the rendered mesh about
            // the local x = 0 axis (the pivot), and the physics-shape points are
            // pivot-relative, so negating the local test point matches the
            // flipped rendering exactly for ANY pivot — the project's
            // bottom-center (0.5, 0) pivot merely makes that axis coincide with
            // the sprite's visual center. Mirroring the point (one float negate
            // per call) is far cheaper than rebuilding a flipped copy of every
            // path.
            if (sr.flipX)
            {
                localX = -localX;
            }

            List<Vector2[]> paths = GetOrBuild(sr.sprite);

            // No usable physics shape (none generated, or every path was
            // degenerate): bounds-only fallback. The caller already confirmed
            // the AABB contains the point, so report inside.
            if (paths.Count == 0)
            {
                return true;
            }

            // Even-odd (ray-crossing) test: cast a horizontal ray from the point
            // toward +x and count how many polygon edges it crosses across ALL
            // paths. An odd total means the point is inside. Even-odd is chosen
            // over winding because it naturally handles BOTH multiple disjoint
            // shapes AND holes with a single shared crossing counter — a hole's
            // inner loop simply toggles the parity back to "outside".
            bool inside = false;
            for (int p = 0; p < paths.Count; p++)
            {
                // Paths in the cache are guaranteed to have >= 3 vertices —
                // degenerate paths are filtered out at build time in GetOrBuild.
                Vector2[] path = paths[p];
                int count = path.Length;

                // Walk every edge, including the closing edge (last vertex back to
                // first), so the polygon is treated as closed.
                int j = count - 1;
                for (int i = 0; i < count; i++)
                {
                    Vector2 a = path[i];
                    Vector2 b = path[j];

                    // Half-open vertical span test: an edge is crossed only when
                    // the point's y is between the two endpoints' y using a strict
                    // "above" comparison on exactly one end. This counts a shared
                    // vertex once (not twice) and guarantees (b.y - a.y) is nonzero
                    // before the divide below, so horizontal edges never divide by
                    // zero.
                    if ((a.y > localY) != (b.y > localY))
                    {
                        // X coordinate where edge a→b crosses the horizontal ray.
                        float crossX = a.x + (localY - a.y) / (b.y - a.y) * (b.x - a.x);
                        if (localX < crossX)
                        {
                            inside = !inside;
                        }
                    }
                    j = i;
                }
            }

            return inside;
        }

        /// <summary>
        /// Cached physics-shape paths for <paramref name="sprite"/> in
        /// sprite-local space, building them on first access. Returns an empty
        /// list when the sprite has no physics shape. Exposed so the editor gizmo
        /// reuses the exact same cache and outline the hit test judges against.
        /// </summary>
        public static IReadOnlyList<Vector2[]> GetShapePaths(Sprite sprite)
        {
            if (sprite == null)
            {
                return EmptyPaths;
            }
            return GetOrBuild(sprite);
        }

        /// <summary>
        /// Drops every cached outline so the next query rebuilds from current
        /// sprite data. Editor support only: sprite reimports (e.g. Custom
        /// Physics Shape edits) refresh the existing Sprite instance in place,
        /// and play sessions without domain reload keep statics alive — both
        /// would otherwise serve pre-edit geometry. Called by the editor-side
        /// SpriteHitTestCacheInvalidator; never needed in a player build, where
        /// imported sprite shapes are immutable (calling it there is harmless —
        /// the cache simply refills lazily).
        /// </summary>
        public static void ClearCache()
        {
            ShapeCache.Clear();
        }

        // Single cache-fill point shared by Contains and GetShapePaths. Both the
        // press-frame hit test and the edit-mode gizmo must build on miss: the
        // gizmo (OnDrawGizmosSelected) can run before any Contains call, so a
        // read-only lookup would draw nothing until the first click.
        private static List<Vector2[]> GetOrBuild(Sprite sprite)
        {
            if (ShapeCache.TryGetValue(sprite, out List<Vector2[]> cached))
            {
                return cached;
            }

            int shapeCount = sprite.GetPhysicsShapeCount();
            if (shapeCount == 0)
            {
                // Cache the "no shape" fact so we never re-query this sprite, and
                // hand back the shared empty list (zero allocation for readers).
                ShapeCache[sprite] = EmptyPaths;
                return EmptyPaths;
            }

            var paths = new List<Vector2[]>(shapeCount);
            for (int i = 0; i < shapeCount; i++)
            {
                ShapeBuffer.Clear();
                sprite.GetPhysicsShape(i, ShapeBuffer);

                // Drop degenerate paths (< 3 vertices) at build time. The
                // auto-generated outline never produces them, but a hand-authored
                // Custom Physics Shape could. Filtering here keeps the per-call
                // loops guard-free and routes the all-degenerate case into the
                // bounds fallback below instead of leaving the sprite silently
                // unclickable (a degenerate path toggles no parity, so it can
                // only ever vote "outside").
                if (ShapeBuffer.Count < 3)
                {
                    continue;
                }

                paths.Add(ShapeBuffer.ToArray());
            }

            // Every path was degenerate: treat exactly like "no shape" so callers
            // fall back to the bounds-only broad-phase.
            if (paths.Count == 0)
            {
                ShapeCache[sprite] = EmptyPaths;
                return EmptyPaths;
            }

            ShapeCache[sprite] = paths;
            return paths;
        }
    }
}
