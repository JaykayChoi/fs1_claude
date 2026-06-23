using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Facility SteppingStoneBridge Assets — ports the previous
    /// project's (nami) SteppingStoneBridge decoration (CMS 518), which is a FLAT
    /// 3-frame water loop: a single SpriteRenderer cycles three water sprites at
    /// 4 fps, frames 0→1→2→(wrap), 0.75 s long. All header values (4 fps, frame
    /// order [0,1,2], 0.75 s stopTime) are transcribed verbatim from the nami clip
    /// Animation_Idle_Facility_Eco_SteppingStoneBridge.anim (see spec §1a–1c).
    ///
    /// COLLISION AVOIDANCE — why the base PNG is deleted and the frames move to
    /// "_Frames":
    /// The FacilitySpawner resolves the CMS Sprite address controller-first, so to
    /// animate this deco we must publish an AnimatorController at the BARE stem
    /// address "Facility_Deco_SteppingStoneBridge" (the flat FacilityDecoLoop path —
    /// a controller, NOT a prefab). But the Art_Facility Addressables rule registers
    /// BOTH ".png" and ".controller" by their file stem, so a "{stem}.controller" and
    /// the existing "{stem}.png" would COLLIDE at the same Addressables address.
    /// To free the bare stem for the controller:
    ///   1. COPY  "{stem}.png" → "{stem}_Frames.png" (copy only the .png, NOT the
    ///      .meta, so Unity mints a fresh GUID for the copy).
    ///   2. DELETE the base "{stem}.png" — its bare-stem address is now free for the
    ///      controller. The static placement/inventory image role is taken over by
    ///      the controller's rest frame (frame 0), which is correct (the spawner
    ///      resolves the controller first, so frame 0 is the visible rest pose).
    ///   3. SLICE "{stem}_Frames.png" into 3 sub-sprites (the FS1 base PNG is the
    ///      512×200 nami atlas already laid out as 3 water frames; spec §1e rects).
    ///   4. Build a FLAT clip binding m_Sprite on the ROOT SpriteRenderer
    ///      (path = string.Empty — FS1 facilities render on their root SR; the nami
    ///      child "sprite" rig collapses to a root swap, spec §1b).
    ///   5. Build the controller at the BARE stem via
    ///      AnimatorController.CreateAnimatorControllerAtPathWithClip.
    ///
    /// Built through the AnimationUtility / AnimatorController / sprite data-provider
    /// slicing APIs — never hand-written YAML — so all sprite refs are correct.
    /// Idempotent: the copy + base-delete are guarded (skipped if "_Frames.png"
    /// already exists), and the clip/controller are deleted before recreation.
    /// </summary>
    // Ported from nami SteppingStoneBridge (flat 3-frame water loop, CMS 518).
    public static class FacilitySteppingStoneBridgeAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";
        private const string Stem = "Facility_Deco_SteppingStoneBridge";
        private const float Fps = 4f; // nami m_SampleRate (spec §1a)
        private const float Ppu = 64f; // FS1 base sprite PPU (spec §0)

        // 3 atlas cells on the 512×200 sheet. Unity rect origin = bottom-left.
        // MUST use the nami UNIFORM grid cells (256×100), NOT the trimmed per-frame
        // rects: trimmed rects crop each frame to its own content bounds, so with a
        // fixed pivot the water image JUMPS frame-to-frame (visible jitter). Uniform
        // full-cell rects keep the stones fixed and only the water ripples. The cells
        // also map to the nami fileID index order (idx0 top-left, idx1 top-right,
        // idx2 bottom-left) so FrameOrder [0,1,2] = the original play sequence.
        private static readonly Rect[] FrameRects =
        {
            new Rect(0, 100, 256, 100),   // idx 0 (top-left)
            new Rect(256, 100, 256, 100), // idx 1 (top-right)
            new Rect(0, 0, 256, 100),     // idx 2 (bottom-left)
        };

        // Ordered frame sequence (spec §1c): 3 keys at t = i/Fps, loops 0→1→2→wrap.
        private static readonly int[] FrameOrder = { 0, 1, 2 };

        [MenuItem("FS1/Build Facility SteppingStoneBridge Assets")]
        public static void Build()
        {
            string basePath = $"{ArtFolder}/{Stem}.png";
            string framesPath = $"{ArtFolder}/{Stem}_Frames.png";

            // Step 1 + 2 (guarded for idempotency): copy the base atlas to the
            // "_Frames" stem and free the bare stem by deleting the base PNG. Skip
            // the whole block if "_Frames.png" already exists (a prior build), so a
            // re-run does not re-copy or re-delete.
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(framesPath) == null)
            {
                string baseSysPath = Path.GetFullPath(basePath);
                string framesSysPath = Path.GetFullPath(framesPath);
                if (!File.Exists(baseSysPath))
                {
                    Debug.LogError($"[SteppingStoneBridge] Base PNG not found: {basePath}");
                    return;
                }

                // Copy ONLY the .png (not the .meta) so Unity mints a fresh GUID for
                // the copy — the copy must not share the base sprite's GUID.
                File.Copy(baseSysPath, framesSysPath, false);
                AssetDatabase.Refresh();

                // Free the bare-stem Addressables address for the controller.
                AssetDatabase.DeleteAsset(basePath);
            }

            Sprite[] frames = SliceAtlas(framesPath);
            if (frames == null)
            {
                return;
            }

            string clipPath = $"{ArtFolder}/{Stem}_AnimClip.anim";
            string controllerPath = $"{ArtFolder}/{Stem}.controller"; // BARE stem

            BuildClip(clipPath, frames);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);

            // Controller at the BARE stem so the spawner's controller-first probe at
            // address "{Stem}" picks it up. This is the flat path (a controller, not
            // a prefab). Delete + recreate for idempotency.
            AssetDatabase.DeleteAsset(controllerPath);
            AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath, clip);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();
            Debug.Log("[SteppingStoneBridge] built.");
        }

        // ---- Atlas slicing (Unity 6 sprite data-provider API) ----
        // Slices "{Stem}_Frames.png" into 3 Multiple sub-sprites. Foot-anchored
        // facility frames → BottomCenter alignment, pivot (0.5, 0) (NOT Center like
        // the sheep). Loads the sub-sprites back ordered by trailing _{index}.
        private static Sprite[] SliceAtlas(string atlasPath)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(atlasPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = Ppu;
            importer.mipmapEnabled = false;

            var factories = new SpriteDataProviderFactories();
            factories.Init();
            ISpriteEditorDataProvider dp = factories.GetSpriteEditorDataProviderFromObject(importer);
            dp.InitSpriteEditorDataProvider();

            var rects = new SpriteRect[FrameRects.Length];
            for (int i = 0; i < FrameRects.Length; i++)
            {
                rects[i] = new SpriteRect
                {
                    name = $"{Stem}_Frames_{i}",
                    rect = FrameRects[i],
                    alignment = SpriteAlignment.BottomCenter,
                    pivot = new Vector2(0.5f, 0f),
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
                if (obj is Sprite s && s.name.StartsWith($"{Stem}_Frames_"))
                {
                    string tail = s.name.Substring($"{Stem}_Frames_".Length);
                    if (int.TryParse(tail, out int idx))
                    {
                        byIndex[idx] = s;
                    }
                }
            }
            var frames = new Sprite[FrameRects.Length];
            for (int i = 0; i < frames.Length; i++)
            {
                if (!byIndex.TryGetValue(i, out frames[i]))
                {
                    Debug.LogError($"[SteppingStoneBridge] Sliced sub-sprite {i} missing.");
                    return null;
                }
            }
            return frames;
        }

        // ---- Clip: FLAT m_Sprite swap on the ROOT SpriteRenderer ----
        private static void BuildClip(string path, Sprite[] frames)
        {
            var clip = new AnimationClip { frameRate = Fps };

            // ObjectReference (m_Sprite) curve on the ROOT (path = string.Empty).
            var binding = new EditorCurveBinding
            {
                type = typeof(SpriteRenderer),
                path = string.Empty,
                propertyName = "m_Sprite",
            };
            var keys = new ObjectReferenceKeyframe[FrameOrder.Length];
            for (int i = 0; i < FrameOrder.Length; i++)
            {
                keys[i] = new ObjectReferenceKeyframe
                {
                    time = i / Fps,
                    value = frames[FrameOrder[i]],
                };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = FrameOrder.Length / Fps; // 3/4 = 0.75 s (spec §1a)
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }
    }
}
