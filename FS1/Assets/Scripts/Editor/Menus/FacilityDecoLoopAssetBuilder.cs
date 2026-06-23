using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Facility Deco Loop Assets — (re)builds a single-state, always-
    /// looping animator for decoration facilities whose art ships as rotation /
    /// cycle frames ({Stem}_1..N.png) but never got a controller, so they fell
    /// through to the PlaceholderSprites box (the CMS Facility.Sprite stem
    /// resolved to neither a controller nor a sprite). Mirrors the hand-made
    /// Facility_Deco_AdvancedChristmasTree assets:
    ///   1. {Stem}.anim       — the frame loop ({Stem}_1, _2, ... in order)
    ///   2. {Stem}.controller — one default state playing that clip
    /// then runs the Addressables full resync so the controller claims the
    /// {Stem} address (FacilitySpawner.LoadFacilityArtAsync probes the controller
    /// type first, then Sprite). No CMS change needed.
    ///
    /// This is the DECO counterpart to FacilityProductionIdleAssetBuilder: decos
    /// have no producing state, so they need a single always-on loop, NOT the
    /// two-state idle/production_idle controller. A single-state controller also
    /// keeps FacilityProductionVisual hands-off (it only engages when BOTH the
    /// idle and production_idle convention states exist), so the deco just spins.
    ///
    /// Built through AnimatorController/AnimationUtility APIs — never hand-written
    /// YAML — so sprite GUID references and version-specific serialization are
    /// always correct. Idempotent: delete + recreate.
    ///
    /// Frame import note: these frames were imported as spriteImportMode Multiple
    /// (a single sub-sprite, so LoadAssetAtPath&lt;Sprite&gt; resolution is
    /// fragile and the pivot/PPU live on a sub-asset). The build forces each
    /// frame back to Single (the facility convention — FACILITY_ANCHOR) before
    /// loading it, which preserves the top-level alignment/pivot/PPU and yields
    /// the standard sprite reference the clip needs.
    /// </summary>
    public static class FacilityDecoLoopAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";

        // Decoration facilities with rotation/cycle frame sets but no controller.
        // FrameOrder lists {Stem}_{n} indices in play order; the clip loops it.
        // Fps and frame order are transcribed verbatim from the previous project's
        // original clips (reference/nami .../Facility_Eco/Animation/
        // Animation_Idle_Facility_Eco_{Name}.anim — m_SampleRate + the m_Sprite
        // PPtr keyframe sequence), so the look matches the source game exactly.
        // The ponds/fountain use a 1-2-3-2 ping-pong (the 4th key revisits frame 2)
        // for a smoother back-and-forth ripple; the windmill is a slow 2 fps spin.
        private static readonly (string Stem, int[] FrameOrder, float Fps)[] Targets =
        {
            ("Facility_Deco_SunFlowerWindmill", new[] { 1, 2, 3 }, 2f),
            ("Facility_Deco_SkyPond", new[] { 1, 2, 3, 2 }, 4f),
            ("Facility_Deco_WaitAndSeePond", new[] { 1, 2, 3, 2 }, 4f),
            ("Facility_Deco_TwoStepFountain", new[] { 1, 2, 3 }, 4f),
            ("Facility_Deco_StonePagodaFountain", new[] { 1, 2, 3, 2 }, 4f),
            ("Facility_Deco_ChristmasFirePlace", new[] { 1, 2 }, 5f),
            ("Facility_Deco_Rudolphsleigh", new[] { 1, 2 }, 5f),
        };

        [MenuItem("FS1/Build Facility Deco Loop Assets")]
        public static void Build()
        {
            foreach ((string stem, int[] frameOrder, float fps) in Targets)
            {
                if (!BuildTarget(stem, frameOrder, fps))
                {
                    return;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // CLI-copied PNGs can miss the registration postprocessor, and the
            // controller must claim the stem address (no base PNG ever owned it),
            // so the same full sweep the build pipeline runs registers both.
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();

            Debug.Log("[DecoLoop] Built loop clips + single-state controllers and resynced Addressables.");
        }

        private static bool BuildTarget(string stem, int[] frameOrder, float fps)
        {
            var frames = new Sprite[frameOrder.Length];
            for (int i = 0; i < frameOrder.Length; i++)
            {
                string path = $"{ArtFolder}/{stem}_{frameOrder[i]}.png";
                ForceSingleSprite(path);
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite == null)
                {
                    Debug.LogError($"[DecoLoop] Frame missing or not a Sprite: {path}");
                    return false;
                }
                frames[i] = sprite;
            }

            string clipPath = $"{ArtFolder}/{stem}.anim";
            string controllerPath = $"{ArtFolder}/{stem}.controller";

            BuildClip(clipPath, frames, fps);

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            AssetDatabase.DeleteAsset(controllerPath);
            // One layer, one default state playing the loop — no parameters or
            // transitions. The default state auto-plays, so the deco spins from
            // spawn with nothing for the runtime to drive.
            AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath, clip);
            return true;
        }

        // Facility frames must be Single (FACILITY_ANCHOR): one file = one sprite,
        // pivot/PPU on the asset itself. These shipped as Multiple; convert in
        // place. SaveAndReimport preserves the top-level alignment/pivot/PPU.
        private static void ForceSingleSprite(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null || importer.spriteImportMode == SpriteImportMode.Single)
            {
                return;
            }
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.SaveAndReimport();
        }

        // m_Sprite keyframe loop on the root SpriteRenderer (the facility prefab
        // renders on its root, so the binding path is empty).
        private static void BuildClip(string path, Sprite[] frames, float fps)
        {
            var clip = new AnimationClip { frameRate = fps };
            var binding = new EditorCurveBinding
            {
                type = typeof(SpriteRenderer),
                path = string.Empty,
                propertyName = "m_Sprite",
            };
            var keys = new ObjectReferenceKeyframe[frames.Length];
            for (int i = 0; i < frames.Length; i++)
            {
                keys[i] = new ObjectReferenceKeyframe
                {
                    time = i / fps,
                    value = frames[i],
                };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

            // Loop forever; stopTime gives the last frame a full 1/fps slot
            // (the clip must run one frame past the last key before wrapping).
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = frames.Length / fps;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }
    }
}
