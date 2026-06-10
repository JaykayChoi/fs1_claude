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
    ///   1. Facility_Smoke.anim       — 4-frame m_Sprite loop over the steam sprites
    ///   2. Facility_Smoke.controller — single always-playing state for the clip
    ///   3. Facility_Smoke.prefab     — SpriteRenderer + Animator + FacilitySmoke
    ///   4. FacilityChimneyConfig.asset — per-facility chimney anchors (world units)
    /// then runs the Addressables full resync so all four (plus the steam PNGs,
    /// which are CLI-copied and may have missed the import postprocessor) are
    /// guaranteed registered. Re-run after replacing steam frames or facility art
    /// (chimney offsets below must then be re-measured).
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
        // field can stay private per its editor-tooling convention.
        private const string HomesteadConfigPath =
            "Assets/Content/Shared/Config/HomesteadConfig.asset";
        private const float FallbackFrameRate = 4f;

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
            BuildClip(frames, frameRate);
            BuildController();
            BuildPrefab(frames[0]);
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

        private static void BuildClip(Sprite[] frames, float frameRate)
        {
            var clip = new AnimationClip { frameRate = frameRate };

            var binding = new EditorCurveBinding
            {
                type = typeof(SpriteRenderer),
                path = string.Empty, // The SpriteRenderer sits on the smoke prefab ROOT.
                propertyName = "m_Sprite",
            };
            var keys = new ObjectReferenceKeyframe[4];
            for (int i = 0; i < 4; i++)
            {
                keys[i] = new ObjectReferenceKeyframe
                {
                    time = i / frameRate,
                    value = frames[i],
                };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

            // Loop forever; stopTime gives the 4th frame a full 1/frameRate slot
            // (the clip must run one frame past the last key before wrapping).
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = 4f / frameRate;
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

        private static void BuildPrefab(Sprite firstFrame)
        {
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);

            var temp = new GameObject("Facility_Smoke");
            try
            {
                var sr = temp.AddComponent<SpriteRenderer>();
                sr.sprite = firstFrame;
                // White, NOT the facility prefab's blue-grey tint — SetFacilityAlpha
                // preserves per-renderer RGB, so whatever ships here stays visible.
                sr.color = Color.white;
                sr.sortingLayerName = "GameplayYSort";
                // Order 1 wins over the facility sprite (order 0) only INSIDE the
                // SortingGroup that FacilitySpawner adds to smoke-bearing roots.
                sr.sortingOrder = 1;

                var animator = temp.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                // Offscreen smoke must not pay per-frame Animator evaluation — with
                // ~18 always-on instances this is the feature's only recurring CPU
                // cost. CullCompletely pauses the state machine while the renderer
                // is invisible; a looping puff resuming mid-phase is imperceptible.
                animator.cullingMode = AnimatorCullingMode.CullCompletely;

                temp.AddComponent<FacilitySmoke>();

                AssetDatabase.DeleteAsset(PrefabPath);
                PrefabUtility.SaveAsPrefabAsset(temp, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(temp);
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
