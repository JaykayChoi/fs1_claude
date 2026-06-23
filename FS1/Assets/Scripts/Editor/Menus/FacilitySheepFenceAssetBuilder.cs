using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Facility SheepFence Assets — ports the previous project's
    /// (nami) SheepFence / BlackSheepFence decorations, which are NOT a flat
    /// sprite swap but a 36-second loop where THREE sheep walk around inside a
    /// static fence, each swapping its own sprite, one of them flipping to face
    /// the other way. The flat FacilityDecoLoopAssetBuilder cannot do this (it
    /// animates only m_Sprite on the root), so this builder produces, per fence:
    ///   1. A sliced 19-frame atlas ({Stem}_Frames.png, 64×64 cells, PPU 64)
    ///   2. A multi-binding clip {Stem}_Anim.anim — 3 child sprite curves
    ///      (sheep1/2/3) + sheep1/sheep2 local-position curves + a sheep2 flipX
    ///      curve — 4 fps, 36 s, looping (values transcribed verbatim from the
    ///      nami Animation_Idle_Facility_Eco_*SheepFence.anim)
    ///   3. A single-state always-loop controller {Stem}_Anim.controller
    ///   4. A prefab {Stem}_Anim.prefab — static fence root (SpriteRenderer +
    ///      Animator) with sheep1/sheep2/sheep3 child SpriteRenderers
    /// then resyncs Addressables. FacilitySpawner picks the prefab up at the
    /// "{Sprite}_Anim" address (see its animPrefabCache probe) and instantiates
    /// it instead of the flat facility object, so the child-path curves resolve.
    /// No CMS change: the CSV Sprite stays {Stem}; the static {Stem}.png remains
    /// the inventory/placement image, the prefab drives the in-world animation.
    ///
    /// The two fences share the SAME motion (sequences/positions) and differ only
    /// in atlas art, so the per-sheep data below is declared once.
    ///
    /// Built through AnimationUtility / AnimatorController / data-provider slicing
    /// APIs — never hand-written YAML — so all GUID/sprite refs are correct.
    /// Idempotent: delete + recreate.
    /// </summary>
    // Ported from nami SheepFence (transform-animated 3-sheep loop).
    public static class FacilitySheepFenceAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";
        private const string YSortLayer = "GameplayYSort"; // TILE_GRID.md sorting layer
        private const int SheepSortingOrder = 1; // sheep render in front of the fence base (order 0)
        private const float Fps = 4f;
        private const float LoopSeconds = 36f;
        private const float NamiPpu = 64f; // nami px → FS1 world divisor (FS1 fence PPU)

        // Targets: FS1 base Sprite stem (CSV Sprite). The "{Stem}_Frames.png" atlas
        // is the nami sheet copied in beside it; "{Stem}.png" is the existing static
        // fence base (the prefab root sprite).
        private static readonly string[] Stems =
        {
            "Facility_Deco_SheepFence",
            "Facility_Deco_BlackSheepFence",
        };

        // 19 atlas cells, 64×64, on the 256×320 sheet. Unity rect origin = bottom-
        // left; rows at y=256/192/128/64/0 (y=128 row has only cols 0..2). Index ==
        // the nami fileID order ((fileID-21300000)/2), which the sequences below use.
        private static readonly (int X, int Y)[] CellOrigins =
        {
            (0, 256), (64, 256), (128, 256), (192, 256),     // 0..3
            (0, 192), (64, 192), (128, 192), (192, 192),     // 4..7
            (0, 128), (64, 128), (128, 128),                 // 8..10
            (0, 64), (64, 64), (128, 64), (192, 64),         // 11..14
            (0, 0), (64, 0), (128, 0), (192, 0),             // 15..18
        };

        // Per-sheep sprite-frame index sequences (one key every 1/Fps s, 144 keys =
        // 36 s). Verbatim from the nami SheepFence clip m_PPtrCurves (identical for
        // BlackSheepFence). idx → atlas cell above.
        private static readonly int[] Sheep1Seq =
        {
            4,5,6,7,0,1,2,3,0,1,2,3,0,1,2,3,0,1,2,3,0,1,2,3,4,5,6,7,4,5,6,7,4,5,13,14,
            11,12,13,14,11,12,13,14,11,12,13,14,11,12,13,14,15,16,17,18,15,16,17,18,
            15,16,17,18,15,16,16,18,3,1,2,3,0,1,2,3,0,1,2,3,0,1,2,3,0,1,2,3,4,5,6,7,
            4,5,6,7,4,5,6,7,11,12,13,14,11,12,13,14,11,12,13,14,11,12,13,14,11,12,13,
            14,4,5,8,9,10,9,10,9,10,9,10,9,10,9,10,9,8,5,6,7,4,5,
        };

        private static readonly int[] Sheep2Seq =
        {
            2,3,0,1,2,3,0,1,2,3,0,1,2,3,0,8,9,10,9,10,9,10,9,10,9,10,4,5,6,7,4,5,6,7,
            4,5,6,7,4,5,6,7,4,5,11,12,13,14,11,12,13,14,11,12,13,14,11,12,15,16,17,18,
            15,16,17,18,15,16,17,18,15,16,17,18,15,16,17,18,15,16,11,12,13,14,11,12,
            13,14,11,12,13,14,11,12,8,9,10,9,10,9,10,9,10,8,0,1,2,3,0,1,2,3,0,1,2,3,
            0,1,2,3,0,1,2,3,0,6,7,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,4,
        };

        private static readonly int[] Sheep3Seq =
        {
            8,9,10,9,10,9,10,9,10,9,10,9,10,9,10,9,10,9,10,8,4,5,6,7,4,5,6,7,4,5,6,7,
            4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,8,9,10,9,10,9,10,9,10,9,10,9,10,9,10,9,10,
            9,10,8,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,8,9,10,9,
            10,9,10,9,10,9,10,9,10,9,10,9,10,9,10,8,4,5,6,7,4,5,6,7,4,5,6,7,4,5,6,7,
            4,5,6,7,4,5,6,7,4,5,6,7,
        };

        // Position keys (nami local pixels; converted to world by /NamiPpu + the
        // pivot offset). (time, x, y). z is omitted: under the iso CustomAxis Y-sort
        // (TILE_GRID.md) only world-y drives draw order, not local z, so the sheep
        // layer naturally by their animated y. sheep3 has no position curve.
        private static readonly (float T, float X, float Y)[] Sheep1Pos =
        {
            (0, 0, 60), (1, 0, 60), (6, -55, 35), (8.25f, -55, 35), (8.5f, -55, 35),
            (12.75f, 0, 60), (16.75f, 0, 60), (17, 0, 60), (22, 0, 0), (24.75f, 0, 0),
            (25, 0, 0), (30, 0, 60),
        };

        private static readonly (float T, float X, float Y)[] Sheep2Pos =
        {
            (0, -55, 30), (3.5f, -15, 15), (10.75f, -15, 15), (11, -15, 15),
            (14.5f, -35, 40), (19.75f, -35, 40), (20, -35, 40), (23.5f, 0, 60),
            (25.75f, 0, 60), (26, 0, 60), (31, -55, 30), (35.75f, -55, 30),
        };

        // sheep3 fixed local position (nami px).
        private static readonly Vector2 Sheep3FixedPx = new Vector2(45, 25);

        // sheep2 facing: nami rotates it 180° about Y (a horizontal mirror) =
        // SpriteRenderer.flipX. Flipped [0,20), normal [20,32.5), flipped [32.5,36).
        // Stepped (no interpolation).
        private static readonly (float T, float Flip)[] Sheep2Flip =
        {
            (0, 1f), (20f, 0f), (32.5f, 1f),
        };

        [MenuItem("FS1/Build Facility SheepFence Assets")]
        public static void Build()
        {
            foreach (string stem in Stems)
            {
                if (!BuildTarget(stem))
                {
                    return;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();
            Debug.Log("[SheepFence] Built atlases + multi-binding clips + controllers + prefabs and resynced Addressables.");
        }

        private static bool BuildTarget(string stem)
        {
            string atlasPath = $"{ArtFolder}/{stem}_Frames.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath) == null)
            {
                Debug.LogError($"[SheepFence] Atlas not found (copy it first): {atlasPath}");
                return false;
            }

            Sprite[] frames = SliceAtlas(stem, atlasPath);
            if (frames == null)
            {
                return false;
            }

            Sprite baseFence = AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtFolder}/{stem}.png");
            if (baseFence == null)
            {
                Debug.LogError($"[SheepFence] Base fence sprite missing: {ArtFolder}/{stem}.png");
                return false;
            }

            // Sheep must sit inside the green pen, which occupies the LOWER part
            // of the 1.688-world-tall fence sprite (measured: pen spans world-y
            // ≈0.17–1.28 from the bottom pivot, center ≈0.73). nami sheep local-y
            // (raw, ÷64) cluster around ~0.4, so lifting by 0.33 lands them in the
            // pen. (Half the sprite height — the geometric center — overshot,
            // because the sprite's upper third is empty headroom above the pen.)
            // QA-tunable: nudge ExtraOffset if needed. x stays centered.
            var offset = new Vector2(ExtraOffset.x, 0.33f + ExtraOffset.y);

            // Distinct stems: prefab claims the "{stem}_Anim" Addressables address
            // (what FacilitySpawner probes). The .controller is also auto-registered
            // (.controller is in the Art_Facility rule), so it MUST use a different
            // stem or it collides with the prefab address — the prefab references it
            // by GUID regardless. The .anim is not in the rule (unregistered).
            string clipPath = $"{ArtFolder}/{stem}_AnimClip.anim";
            string controllerPath = $"{ArtFolder}/{stem}_AnimCtrl.controller";
            string prefabPath = $"{ArtFolder}/{stem}_Anim.prefab";

            BuildClip(clipPath, frames, offset);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);

            AssetDatabase.DeleteAsset(controllerPath);
            AnimatorController controller =
                AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath, clip);

            BuildPrefab(prefabPath, stem, baseFence, frames, controller, offset);
            return true;
        }

        // QA nudge (world units) added to every sheep position. Default zero; set
        // if play-mode shows the sheep outside the pen. Documented in the prefab.
        private static readonly Vector2 ExtraOffset = Vector2.zero;

        private static Vector2 PxToWorld(float xPx, float yPx, Vector2 offset)
        {
            return new Vector2(xPx / NamiPpu + offset.x, yPx / NamiPpu + offset.y);
        }

        // ---- Atlas slicing (Unity 6 sprite data-provider API) ----
        private static Sprite[] SliceAtlas(string stem, string atlasPath)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(atlasPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = NamiPpu;
            importer.mipmapEnabled = false;

            var factories = new SpriteDataProviderFactories();
            factories.Init();
            ISpriteEditorDataProvider dp = factories.GetSpriteEditorDataProviderFromObject(importer);
            dp.InitSpriteEditorDataProvider();

            var rects = new SpriteRect[CellOrigins.Length];
            for (int i = 0; i < CellOrigins.Length; i++)
            {
                rects[i] = new SpriteRect
                {
                    name = $"{stem}_Frames_{i}",
                    rect = new Rect(CellOrigins[i].X, CellOrigins[i].Y, 64, 64),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    spriteID = GUID.Generate(),
                };
            }
            dp.SetSpriteRects(rects);
            dp.Apply();
            importer.SaveAndReimport();

            // Load sub-sprites back, ordered by their trailing _{index}.
            var byIndex = new Dictionary<int, Sprite>();
            foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(atlasPath))
            {
                if (obj is Sprite s && s.name.StartsWith($"{stem}_Frames_"))
                {
                    string tail = s.name.Substring($"{stem}_Frames_".Length);
                    if (int.TryParse(tail, out int idx))
                    {
                        byIndex[idx] = s;
                    }
                }
            }
            var frames = new Sprite[CellOrigins.Length];
            for (int i = 0; i < frames.Length; i++)
            {
                if (!byIndex.TryGetValue(i, out frames[i]))
                {
                    Debug.LogError($"[SheepFence] Sliced sub-sprite {i} missing for {stem}.");
                    return null;
                }
            }
            return frames;
        }

        // ---- Clip: 3 child sprite curves + sheep1/sheep2 position + sheep2 flipX ----
        private static void BuildClip(string path, Sprite[] frames, Vector2 offset)
        {
            var clip = new AnimationClip { frameRate = Fps };

            SetSpriteCurve(clip, "sheep1", frames, Sheep1Seq);
            SetSpriteCurve(clip, "sheep2", frames, Sheep2Seq);
            SetSpriteCurve(clip, "sheep3", frames, Sheep3Seq);

            SetPositionCurves(clip, "sheep1", Sheep1Pos, offset);
            SetPositionCurves(clip, "sheep2", Sheep2Pos, offset);

            // sheep2 flipX (stepped bool 0/1).
            var flip = new AnimationCurve();
            for (int i = 0; i < Sheep2Flip.Length; i++)
            {
                flip.AddKey(new Keyframe(Sheep2Flip[i].T, Sheep2Flip[i].Flip));
            }
            MakeConstant(flip);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve("sheep2", typeof(SpriteRenderer), "m_FlipX"), flip);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = LoopSeconds;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }

        private static void SetSpriteCurve(AnimationClip clip, string childPath, Sprite[] frames, int[] seq)
        {
            var binding = new EditorCurveBinding
            {
                type = typeof(SpriteRenderer),
                path = childPath,
                propertyName = "m_Sprite",
            };
            var keys = new ObjectReferenceKeyframe[seq.Length];
            for (int i = 0; i < seq.Length; i++)
            {
                keys[i] = new ObjectReferenceKeyframe { time = i / Fps, value = frames[seq[i]] };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
        }

        // Position curves are LINEAR: equal consecutive keys hold (sheep stands),
        // differing keys glide (sheep walks) — exactly nami's hold/walk pattern.
        private static void SetPositionCurves(
            AnimationClip clip, string childPath, (float T, float X, float Y)[] pos, Vector2 offset)
        {
            var cx = new AnimationCurve();
            var cy = new AnimationCurve();
            foreach ((float t, float xPx, float yPx) in pos)
            {
                Vector2 w = PxToWorld(xPx, yPx, offset);
                cx.AddKey(new Keyframe(t, w.x));
                cy.AddKey(new Keyframe(t, w.y));
            }
            MakeLinear(cx);
            MakeLinear(cy);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(childPath, typeof(Transform), "m_LocalPosition.x"), cx);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(childPath, typeof(Transform), "m_LocalPosition.y"), cy);
        }

        private static void MakeLinear(AnimationCurve curve)
        {
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            }
        }

        private static void MakeConstant(AnimationCurve curve)
        {
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
            }
        }

        // ---- Prefab: fence root (SR + Animator) + sheep1/2/3 child SRs ----
        private static void BuildPrefab(
            string prefabPath, string stem, Sprite baseFence, Sprite[] frames,
            AnimatorController controller, Vector2 offset)
        {
            var root = new GameObject($"{stem}_Anim");
            var rootSr = root.AddComponent<SpriteRenderer>();
            rootSr.sprite = baseFence;
            rootSr.sortingLayerName = YSortLayer;
            rootSr.spriteSortPoint = SpriteSortPoint.Pivot;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            AddSheep(root, "sheep1", frames[Sheep1Seq[0]], Sheep1Pos[0].X, Sheep1Pos[0].Y, offset, false);
            AddSheep(root, "sheep2", frames[Sheep2Seq[0]], Sheep2Pos[0].X, Sheep2Pos[0].Y, offset, true);
            AddSheep(root, "sheep3", frames[Sheep3Seq[0]], Sheep3FixedPx.x, Sheep3FixedPx.y, offset, false);

            AssetDatabase.DeleteAsset(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void AddSheep(
            GameObject root, string name, Sprite initial, float xPx, float yPx, Vector2 offset, bool flipX)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            Vector2 w = PxToWorld(xPx, yPx, offset);
            go.transform.localPosition = new Vector3(w.x, w.y, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = initial;
            sr.flipX = flipX;
            sr.sortingLayerName = YSortLayer;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            // Draw the sheep IN FRONT of the fence base. Under the iso CustomAxis
            // Y-sort the fence root (pivot at the south/bottom = lowest y) would
            // otherwise paint over a sheep standing higher up in the pen, hiding
            // it. nami layered the sheep in front via local z; FS1 ignores z under
            // CustomAxis, so a +1 sortingOrder reproduces "sheep over fence".
            sr.sortingOrder = SheepSortingOrder;
        }
    }
}
