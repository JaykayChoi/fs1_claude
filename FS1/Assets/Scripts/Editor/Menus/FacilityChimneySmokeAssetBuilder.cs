using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using FS1.Game.World.Homestead;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Chimney Smoke Assets — (re)builds every generated asset of the
    /// chimney smoke feature in one idempotent pass:
    ///   1. Facility_SmokeClip.anim       — alpha CROSS-FADE of 4 stacked steam puffs
    ///   2. Facility_SmokeAnimator.controller — single always-playing state for the clip
    ///   3. Facility_Smoke.prefab         — root (FacilitySmoke + Animator) over 4
    ///                                      stacked child SpriteRenderers (Anim1..Anim4)
    ///   4. FacilityChimneyConfig.asset   — per-facility chimney anchors (world units)
    /// then runs the Addressables full resync so all four (plus the steam PNGs,
    /// which are CLI-copied and may have missed the import postprocessor) are
    /// guaranteed registered. Re-run after replacing steam frames or facility art
    /// (chimney offsets below must then be re-measured).
    ///
    /// Soft cross-fade (matches the previous game "nami"): instead of a hard 4-frame
    /// sprite swap on one renderer, four steam frames are stacked at the same anchor
    /// (children Anim1..Anim4, each showing frame 1..4) and the clip cross-fades their
    /// m_Color.a with staggered fade-in/out curves so each puff swells and dissolves
    /// while the next rises — a softer, smoother plume. The exact alpha keyframes and
    /// 6 fps / 0.8333 s stopTime are lifted verbatim from nami's producing clips
    /// (Animation_Producing_Facility_HerbTeaFactory.anim). See CrossfadeKeys below.
    ///
    /// Built through AnimatorController/AnimationUtility APIs — never hand-written
    /// YAML — so sprite GUID references and version-specific serialization are
    /// always correct.
    /// </summary>
    public static class FacilityChimneySmokeAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";
        // Distinct stems on purpose: addresses are filename stems, and the
        // AddressablesAssetLoader cache is keyed by ADDRESS ONLY — the controller
        // and the prefab must never share the "Facility_Smoke" key or a
        // type-mismatched cache hit would return null.
        private const string ClipPath = ArtFolder + "/Facility_SmokeClip.anim";
        private const string ControllerPath = ArtFolder + "/Facility_SmokeAnimator.controller";
        private const string PrefabPath = ArtFolder + "/Facility_Smoke.prefab";
        private const string ConfigPath = "Assets/Content/Shared/Config/FacilityChimneyConfig.asset";

        // Frame rate of the smoke loop comes from HomesteadConfig.facilitySmokeFrameRate
        // (designer-tunable in the Inspector); this is only the fallback when the
        // asset or field is missing. Read via SerializedObject so the HomesteadConfig
        // field can stay private per its editor-tooling convention. 6 fps matches
        // nami's producing clips (m_SampleRate: 6) — the cross-fade keyframe TIMES
        // below are absolute seconds (nami's exact values), independent of this rate;
        // it only sets the clip's m_SampleRate metadata.
        private const string HomesteadConfigPath =
            "Assets/Content/Shared/Config/HomesteadConfig.asset";
        private const float FallbackFrameRate = 6f;

        // The 4 stacked steam-puff children. Each shows steam frame 1..4 and is
        // cross-faded on m_Color.a — child path order MUST match CrossfadeKeys order.
        // Names mirror nami's producing-clip child paths (Anim1..Anim4).
        private static readonly string[] PuffChildNames = { "Anim1", "Anim2", "Anim3", "Anim4" };

        // Nami cross-fade recipe, extracted verbatim from
        //   reference/nami/.../Animation_Producing_Facility_HerbTeaFactory.anim
        // (m_FloatCurves, attribute m_Color.a, paths Anim1..Anim4; m_SampleRate 6;
        //  m_StopTime 0.833333313; constant/stepped tangents — tangentMode 31,
        //  inSlope/outSlope Infinity — so each puff snaps between alpha levels at the
        //  6 fps grid, giving a staggered rise-and-dissolve, not a linear blend).
        // Each puff fades in at its own stagger offset, holds full for one step, then
        // fades out; Anim4 additionally holds at 0 to the clip's 0.8333 s stopTime so
        // the loop length is a clean 5 frames. Times are absolute seconds.
        private static readonly (float Time, float Value)[][] CrossfadeKeys =
        {
            // Anim1 (frame 1): full at t0, gone by frame 1.
            new[] { (0f, 1f), (0.166666672f, 0f) },
            // Anim2 (frame 2): rises 0->1 by frame 1, gone by frame 2.
            new[] { (0f, 0f), (0.166666672f, 1f), (0.333333343f, 0f) },
            // Anim3 (frame 3): rises 0->1 by frame 2, gone by frame 3.
            new[] { (0f, 0f), (0.333333343f, 1f), (0.5f, 0f) },
            // Anim4 (frame 4): rises 0->1 by frame 3, gone by frame 4, holds 0 to stopTime.
            new[] { (0f, 0f), (0.5f, 1f), (0.666666687f, 0f), (0.833333313f, 0f) },
        };

        // Loop length = nami's stopTime (5 frames @ 6 fps). Constant for parity with
        // nami regardless of the configured sample rate.
        private const float ClipStopTime = 0.833333313f;

        // Chimney mouth anchors in WORLD units relative to the facility root pivot
        // (bottom-center / footprint south vertex), measured on the un-flipped art.
        // Derivation: all 18 sprites are 384x384 @ PPU 128, so for a chimney mouth
        // at pixel (px, py from top): x = (px - 192) / 128, y = (384 - py) / 128.
        // CharcoalKiln's chimney sits LEFT of center — its x is legitimately negative.
        // MUST cover every SecondarySite/TertiarySite CmsFacilityRow.Sprite — a
        // missing entry spawns smokeless with a runtime warning. When CMS adds a
        // new facility in those categories, measure its chimney and add it here.
        private static readonly (string SpriteKey, float X, float Y)[] ChimneyAnchors =
        {
            ("Facility_Mill",              0.391f, 2.391f),
            ("Facility_DryingYard",        0.375f, 2.195f),
            ("Facility_FiberWorkshop",     0.352f, 2.102f),
            ("Facility_Smelter",           0.406f, 2.414f),
            ("Facility_RefiningWorkshop",  0.609f, 2.156f),
            ("Facility_CharcoalKiln",     -0.156f, 2.328f),
            ("Facility_WeavingWorkshop",   0.328f, 2.313f),
            ("Facility_Brewery",           0.219f, 2.258f),
            ("Facility_LeatherWorkshop",   0.477f, 2.547f),
            ("Facility_Blacksmith",        0.438f, 2.313f),
            ("Facility_DairyWorkshop",     0.430f, 2.344f),
            ("Facility_CandleWorkshop",    0.492f, 2.328f),
            ("Facility_FineCraftWorkshop", 0.375f, 2.438f),
            ("Facility_ArtWorkshop",       0.563f, 2.281f),
            ("Facility_SoapWorkshop",      0.398f, 2.063f),
            ("Facility_Bakery",            0.656f, 2.047f),
            ("Facility_GlassWorkshop",     0.492f, 2.266f),
            ("Facility_PaperMill",         0.500f, 2.453f),
        };

        [MenuItem("FS1/Build Chimney Smoke Assets")]
        public static void Build()
        {
            // --- Load the 4 steam frames (must already be imported as Single sprites).
            var frames = new Sprite[4];
            for (int i = 0; i < 4; i++)
            {
                string path = $"{ArtFolder}/Anim_Facility_Steam_{i + 1}.png";
                frames[i] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (frames[i] == null)
                {
                    Debug.LogError($"[ChimneySmoke] Steam frame missing or not a Sprite: {path}");
                    return;
                }
            }

            float frameRate = ResolveFrameRate();
            BuildClip(frameRate);
            BuildController();
            BuildPrefab(frames);
            BuildConfig();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // CLI-copied PNGs can miss the registration postprocessor — run the same
            // full-sweep the build pipeline uses so every asset is addressable now.
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();

            Debug.Log("[ChimneySmoke] Built anim + controller + prefab + config and resynced Addressables.");
        }

        private static float ResolveFrameRate()
        {
            var config = AssetDatabase.LoadAssetAtPath<FS1.Core.Config.HomesteadConfig>(
                HomesteadConfigPath);
            if (config == null)
            {
                Debug.LogWarning(
                    $"[ChimneySmoke] HomesteadConfig not found at {HomesteadConfigPath} — using " +
                    $"fallback frame rate {FallbackFrameRate}.");
                return FallbackFrameRate;
            }
            var serialized = new SerializedObject(config);
            SerializedProperty prop = serialized.FindProperty("facilitySmokeFrameRate");
            if (prop == null || prop.floatValue <= 0f)
            {
                Debug.LogWarning(
                    "[ChimneySmoke] HomesteadConfig.facilitySmokeFrameRate missing or invalid — " +
                    $"using fallback frame rate {FallbackFrameRate}.");
                return FallbackFrameRate;
            }
            return prop.floatValue;
        }

        private static void BuildClip(float frameRate)
        {
            var clip = new AnimationClip { frameRate = frameRate };

            // One alpha (m_Color.a) curve per stacked puff child. The puffs themselves
            // never change sprite — each child holds its own steam frame (set on the
            // prefab); the clip only cross-fades their opacity. Stepped tangents
            // (constant) reproduce nami's frame-snapped plume exactly.
            for (int i = 0; i < PuffChildNames.Length; i++)
            {
                var binding = new EditorCurveBinding
                {
                    type = typeof(SpriteRenderer),
                    path = PuffChildNames[i],
                    propertyName = "m_Color.a",
                };

                (float Time, float Value)[] keyData = CrossfadeKeys[i];
                var keys = new Keyframe[keyData.Length];
                for (int k = 0; k < keyData.Length; k++)
                {
                    // Constant (stepped) interpolation: ±Infinity slopes hold each
                    // value until the next key, matching nami's tangentMode 31.
                    keys[k] = new Keyframe(keyData[k].Time, keyData[k].Value)
                    {
                        inTangent = float.PositiveInfinity,
                        outTangent = float.PositiveInfinity,
                    };
                }
                var curve = new AnimationCurve(keys);
                for (int k = 0; k < keys.Length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(
                        curve, k, AnimationUtility.TangentMode.Constant);
                    AnimationUtility.SetKeyRightTangentMode(
                        curve, k, AnimationUtility.TangentMode.Constant);
                }
                AnimationUtility.SetEditorCurve(clip, binding, curve);
            }

            // Loop forever; stopTime = nami's 5-frame loop length (0.8333 s @ 6 fps).
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = ClipStopTime;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(ClipPath);
            AssetDatabase.CreateAsset(clip, ClipPath);
        }

        private static void BuildController()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            AssetDatabase.DeleteAsset(ControllerPath);
            AnimatorController controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            // AddMotion creates the default state wired to the clip — it auto-plays
            // and loops with no transitions or parameters, like the deco facility
            // controllers FacilitySpawner already consumes.
            controller.AddMotion(clip);
        }

        private static void BuildPrefab(Sprite[] frames)
        {
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);

            // Root carries NO SpriteRenderer (mirrors nami's producing-clip parent):
            // it only hosts FacilitySmoke + the Animator that cross-fades the children.
            // FacilitySpawner.AttachSmokeIfNeeded reads FacilitySmoke via
            // GetComponent on the ROOT, so it must stay on the root.
            var root = new GameObject("Facility_Smoke");
            try
            {
                // 4 stacked puff children at the same local origin. Each holds one
                // steam frame; only its alpha is animated. Children share the parent
                // anchor (FacilitySmoke positions the root at the chimney mouth).
                for (int i = 0; i < PuffChildNames.Length; i++)
                {
                    var child = new GameObject(PuffChildNames[i]);
                    child.transform.SetParent(root.transform, false);
                    var sr = child.AddComponent<SpriteRenderer>();
                    sr.sprite = frames[i];
                    // White, NOT the facility prefab's blue-grey tint — SetAlpha only
                    // touches the alpha channel so the puffs stay visible. Born at
                    // alpha 0 except Anim1 (which the clip shows at t0) so a single
                    // pre-animation frame never flashes all four puffs at once.
                    sr.color = new Color(1f, 1f, 1f, i == 0 ? 1f : 0f);
                    sr.sortingLayerName = "GameplayYSort";
                    // Order 1 wins over the facility sprite (order 0) only INSIDE the
                    // SortingGroup that FacilitySpawner adds to smoke-bearing roots.
                    // All puffs share order 1; their stagger separates them in time,
                    // not depth, so relative draw order among them is irrelevant.
                    sr.sortingOrder = 1;
                    sr.spriteSortPoint = SpriteSortPoint.Pivot;
                }

                var animator = root.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                // Offscreen smoke must not pay per-frame Animator evaluation — with
                // ~18 always-on instances this is the feature's only recurring CPU
                // cost. CullCompletely pauses the state machine while the renderers
                // are invisible; a looping puff resuming mid-phase is imperceptible.
                animator.cullingMode = AnimatorCullingMode.CullCompletely;

                root.AddComponent<FacilitySmoke>();

                AssetDatabase.DeleteAsset(PrefabPath);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void BuildConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<FacilityChimneyConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<FacilityChimneyConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }

            var entries = new List<FacilityChimneyConfig.Entry>(ChimneyAnchors.Length);
            foreach ((string spriteKey, float x, float y) in ChimneyAnchors)
            {
                entries.Add(new FacilityChimneyConfig.Entry
                {
                    SpriteKey = spriteKey,
                    Offset = new Vector2(x, y),
                });
            }
            config.EditorSetEntries(entries);
            EditorUtility.SetDirty(config);
        }
    }
}
