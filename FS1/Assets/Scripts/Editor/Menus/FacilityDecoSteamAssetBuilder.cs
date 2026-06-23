using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Facility Deco Steam Assets — adds an always-on chimney STEAM
    /// effect to three decoration facilities that nami never animated with steam:
    /// ChocolateSnackHouse (CMS 605), SnowyMountainCabin (609), and
    /// ChristmasMountainCabin (606). These are NEW effects authored for FS1 — there
    /// is no nami source to transcribe — modeled on the proven steam-puff pattern
    /// from FacilityFreshCreamSnackHouseAssetBuilder (CMS 595).
    ///
    /// The steam-puff alpha-fade mechanic (shared with 595): the steam clip carries
    /// FOUR float curves, each binding m_Color.a on a child SpriteRenderer
    /// (Anim1..Anim4). No sprite-swap, position, rotation, or flip curves — each
    /// child keeps a FIXED sprite (the shared Anim_Facility_Steam_1..4 puffs) and a
    /// FIXED local position; only its alpha pulses. The four pulses are staggered
    /// (each peaks one frame after the previous), so a single puff appears to climb
    /// the four stacked positions, lowest (Anim1) to highest (Anim4), over 5/6 s,
    /// then loops. fps 6, stopTime 0.8333333.
    ///
    /// Shared-steam-sprite no-mutate + bottom-pivot compensation: the overlay puffs
    /// are the SHARED Anim_Facility_Steam_1..4 sprites — bottom-pivot (0.5, 0),
    /// PPU 64, also referenced by GUID from the chimney-smoke crossfade prefab. This
    /// builder loads them as-is and NEVER re-imports/re-pivots them (that would shift
    /// the puffs in the smoke prefab too). The PuffY positions below are the puff
    /// CENTER anchors in FS1 world units; AddOverlay lowers each child by half the
    /// puff's world height so the bottom-pivot puff's CENTER lands on the anchor.
    ///
    /// 606 two-layer twinkle+steam rationale: 606 already has a 2-frame body
    /// "twinkle" (root m_Sprite swap between {Stem}_1.png and _2.png, 5 fps, period
    /// 0.4 s). It must KEEP twinkling AND gain steam. Twinkle (0.4 s) and steam
    /// (0.833 s) have different periods and animate DIFFERENT properties (root
    /// m_Sprite vs child m_Color.a), so they cannot share one clip without one
    /// stomping the other's timeline. The controller therefore uses TWO Animator
    /// layers: layer 0 plays the twinkle clip, layer 1 ("Steam", weight 1) plays the
    /// steam clip. Because the layers touch disjoint properties they additively
    /// compose with no blend conflict. The non-twinkle targets (605/609) use the
    /// simple single-layer controller, identical to 595.
    ///
    /// 606 also had a redundant bare-stem flat twinkle controller/clip from
    /// FacilityDecoLoopAssetBuilder. Once this {Stem}_Anim prefab exists the spawner
    /// probes it first (richest-art-first), so the old flat assets are dead; Build()
    /// deletes them and that Targets row is removed from the loop builder, leaving a
    /// single animation source per facility.
    ///
    /// FacilitySpawner probes richest-art-first and instantiates a "{Sprite}_Anim"
    /// prefab when present, so registering one at "{Stem}_Anim" makes the in-world
    /// facility play this animation while the static "{Stem}.png" stays the
    /// inventory/placement image. No CMS change.
    ///
    /// Built through AnimationUtility / AnimatorController APIs — never hand-written
    /// YAML — so all sprite refs resolve correctly. Idempotent: delete + recreate.
    /// </summary>
    public static class FacilityDecoSteamAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";
        private const string YSortLayer = "GameplayYSort"; // TILE_GRID.md sorting layer
        private const int SteamSortingOrder = 1; // steam draws in front of the body (order 0)
        private const float SteamFps = 6f;
        private const float SteamStopTime = 0.8333333f; // 5/6 s, one full puff cycle
        private const float Ppu = 64f; // world divisor (body + steam sprites are PPU 64)

        // Overlay sprite stems — the shared steam puffs already in the Facility
        // folder (also used by the chimney-smoke crossfade prefab). Anim1..4 map to
        // Steam_1..4. Loaded as-is, never re-imported.
        private const string Steam1 = "Anim_Facility_Steam_1";
        private const string Steam2 = "Anim_Facility_Steam_2";
        private const string Steam3 = "Anim_Facility_Steam_3";
        private const string Steam4 = "Anim_Facility_Steam_4";

        // Per-child m_Color.a keyframes (time s → alpha), constant across every
        // target (the staggered-rise look is identical; only the column position
        // differs per facility). LINEAR tangents → a soft triangular rise/fall: each
        // child fades in one frame after the previous and out one frame later, so the
        // visible puff climbs Anim1 → Anim4. Identical to the 595 builder's curves.
        private static readonly (float T, float A)[] Anim1Keys =
        {
            (0f, 1f), (0.16667f, 0f),
        };

        private static readonly (float T, float A)[] Anim2Keys =
        {
            (0f, 0f), (0.16667f, 1f), (0.33333f, 0f),
        };

        private static readonly (float T, float A)[] Anim3Keys =
        {
            (0f, 0f), (0.33333f, 1f), (0.5f, 0f),
        };

        private static readonly (float T, float A)[] Anim4Keys =
        {
            (0f, 0f), (0.5f, 1f), (0.66667f, 0f), (0.83333f, 0f),
        };

        // QA nudge (world units) added to EVERY child overlay position of EVERY
        // target. Default zero. Nudge the whole steam column here rather than editing
        // each PuffY below.
        private static readonly Vector2 ExtraOffset = Vector2.zero;

        // The targets. Each puff column shares one X; PuffY holds the four CENTER
        // anchors (Anim1 lowest → Anim4 highest), in FS1 world units. TwinkleFrames
        // is null for steam-only targets, or the {Stem}_{n} indices of the body
        // twinkle loop (606); TwinkleFps applies only when TwinkleFrames != null.
        private static readonly (string Stem, float X, float[] PuffY,
            int[] TwinkleFrames, float TwinkleFps)[] Targets =
        {
            // Positions measured from each FS1 base sprite's actual chimney opening
            // (gridded-overlay measurement), Anim1 at the opening then +0.15 rise —
            // calibrated against 606 which the owner confirmed correct.
            ("Facility_Deco_ChocolateSnackHouse", 0.00f,
                new[] { 3.05f, 3.20f, 3.35f, 3.50f }, null, 0f),
            ("Facility_Deco_SnowyMountainCabin", 0.25f,
                new[] { 2.82f, 2.97f, 3.12f, 3.27f }, null, 0f),
            ("Facility_Deco_ChristmasMountainCabin", -0.84f,
                new[] { 2.95f, 3.10f, 3.25f, 3.40f }, new[] { 1, 2 }, 5f),
        };

        [MenuItem("FS1/Build Facility Deco Steam Assets")]
        public static void Build()
        {
            // Resolve the four shared steam-puff sprites once (loaded as-is — never
            // re-imported; AddOverlay compensates their bottom pivot).
            Sprite steam1 = LoadSprite(Steam1);
            Sprite steam2 = LoadSprite(Steam2);
            Sprite steam3 = LoadSprite(Steam3);
            Sprite steam4 = LoadSprite(Steam4);
            if (steam1 == null || steam2 == null || steam3 == null || steam4 == null)
            {
                Debug.LogError("[DecoSteam] One or more shared steam sprites missing; aborting.");
                return;
            }

            Sprite[] overlays = { steam1, steam2, steam3, steam4 };

            foreach ((string stem, float x, float[] puffY, int[] twinkleFrames, float twinkleFps) in Targets)
            {
                if (!BuildTarget(stem, x, puffY, twinkleFrames, twinkleFps, overlays))
                {
                    return;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();
            Debug.Log(
                "[DecoSteam] Built steam clips + controllers + prefabs (605/609/606) and resynced Addressables.");
        }

        private static bool BuildTarget(
            string stem, float x, float[] puffY, int[] twinkleFrames, float twinkleFps, Sprite[] overlays)
        {
            if (puffY == null || puffY.Length != 4)
            {
                Debug.LogError($"[DecoSteam] {stem}: PuffY must have exactly 4 entries; aborting.");
                return false;
            }

            // Distinct stems so the prefab claims the "{Stem}_Anim" Addressables
            // address (what FacilitySpawner probes) while the auto-registered
            // .controller (named *_AnimCtrl) does NOT collide with it. The .anim
            // clips are not in the Art_Facility rule (unregistered).
            string steamClipPath = $"{ArtFolder}/{stem}_AnimClip.anim";
            string twinkleClipPath = $"{ArtFolder}/{stem}_TwinkleClip.anim";
            string controllerPath = $"{ArtFolder}/{stem}_AnimCtrl.controller";
            string prefabPath = $"{ArtFolder}/{stem}_Anim.prefab";

            bool hasTwinkle = twinkleFrames != null && twinkleFrames.Length > 0;

            // 606 cleanup: delete the redundant bare-stem flat twinkle assets the
            // loop builder produced. The {Stem}_Anim prefab supersedes them (spawner
            // probes it first), so there must be a single animation source.
            if (hasTwinkle)
            {
                AssetDatabase.DeleteAsset($"{ArtFolder}/{stem}.controller");
                AssetDatabase.DeleteAsset($"{ArtFolder}/{stem}.anim");
            }

            // Steam clip — four m_Color.a fade curves on Anim1..Anim4 (shared shape).
            BuildSteamClip(steamClipPath);
            var steamClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(steamClipPath);

            // Body sprite for the prefab root SpriteRenderer. For a twinkling target
            // the rest sprite is twinkle frame 1; otherwise the base body sub-sprite.
            Sprite body;
            if (hasTwinkle)
            {
                body = AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtFolder}/{stem}_{twinkleFrames[0]}.png");
            }
            else
            {
                body = LoadBodySprite(stem);
            }
            if (body == null)
            {
                Debug.LogError($"[DecoSteam] {stem}: body sprite missing; aborting.");
                return false;
            }

            // Controller: single steam layer for 605/609; two layers (twinkle + steam)
            // for 606 (see class header for the disjoint-property rationale).
            AssetDatabase.DeleteAsset(controllerPath);
            if (hasTwinkle)
            {
                BuildTwinkleClip(twinkleClipPath, stem, twinkleFrames, twinkleFps);
                var twinkleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(twinkleClipPath);
                if (twinkleClip == null)
                {
                    Debug.LogError($"[DecoSteam] {stem}: twinkle clip build failed; aborting.");
                    return false;
                }
                BuildTwoLayerController(controllerPath, twinkleClip, steamClip);
            }
            else
            {
                // Stale twinkle clip from a prior run with this stem twinkling — drop
                // it so only the steam clip remains for a steam-only target.
                AssetDatabase.DeleteAsset(twinkleClipPath);
                AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath, steamClip);
            }

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            BuildPrefab(prefabPath, stem, body, overlays, controller, x, puffY);
            return true;
        }

        // Load a sprite at "{ArtFolder}/{stem}.png" WITHOUT touching its import
        // settings. The steam puffs are SHARED (the chimney-smoke crossfade prefab
        // references them by GUID), so re-pivoting/re-importing here would shift the
        // puffs in that prefab too. They ship pivot (0.5, 0) / PPU 64; AddOverlay
        // compensates the bottom pivot so the puff CENTER lands on the anchor.
        private static Sprite LoadSprite(string stem)
        {
            string path = $"{ArtFolder}/{stem}.png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                Debug.LogError($"[DecoSteam] Sprite not found: {path}");
            }
            return sprite;
        }

        // The FS1 body PNG is imported Multiple with one sub-sprite "{Stem}_0".
        // Prefer that sub-sprite; if the importer is not Multiple (or the sub-sprite
        // is absent), fall back to the plain top-level Sprite at the path.
        private static Sprite LoadBodySprite(string stem)
        {
            string path = $"{ArtFolder}/{stem}.png";
            foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (obj is Sprite s && s.name == $"{stem}_0")
                {
                    return s;
                }
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void BuildSteamClip(string path)
        {
            var clip = new AnimationClip { frameRate = SteamFps };

            SetAlphaCurve(clip, "Anim1", Anim1Keys);
            SetAlphaCurve(clip, "Anim2", Anim2Keys);
            SetAlphaCurve(clip, "Anim3", Anim3Keys);
            SetAlphaCurve(clip, "Anim4", Anim4Keys);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = SteamStopTime;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }

        // The 606 body twinkle: an m_Sprite ObjectReference loop on the prefab ROOT
        // (path empty), swapping {Stem}_1.png / _2.png at twinkleFps, looping. Lives
        // on its own Animator layer so it composes with the steam alpha layer.
        private static void BuildTwinkleClip(string path, string stem, int[] frames, float fps)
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
                Sprite frame = AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtFolder}/{stem}_{frames[i]}.png");
                keys[i] = new ObjectReferenceKeyframe
                {
                    time = i / fps,
                    value = frame,
                };
            }
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = frames.Length / fps;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }

        // Two-layer controller for 606: layer 0 plays the twinkle clip (root
        // m_Sprite), layer 1 "Steam" (weight 1) plays the steam clip (child
        // m_Color.a). The layers touch disjoint properties, so they additively
        // compose with no blend conflict.
        private static void BuildTwoLayerController(
            string controllerPath, AnimationClip twinkleClip, AnimationClip steamClip)
        {
            var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

            // Layer 0 — twinkle. CreateAnimatorControllerAtPath seeds one empty layer.
            AnimatorStateMachine l0 = controller.layers[0].stateMachine;
            AnimatorState ts = l0.AddState("twinkle");
            ts.motion = twinkleClip;
            l0.defaultState = ts;

            // Layer 1 — steam. Its own state machine must be added to the controller
            // asset before it can host states.
            var sm = new AnimatorStateMachine { name = "Steam" };
            AssetDatabase.AddObjectToAsset(sm, controller);
            AnimatorState ss = sm.AddState("steam");
            ss.motion = steamClip;
            sm.defaultState = ss;
            controller.AddLayer(new AnimatorControllerLayer
            {
                name = "Steam",
                defaultWeight = 1f,
                stateMachine = sm,
            });
        }

        private static void SetAlphaCurve(AnimationClip clip, string childPath, (float T, float A)[] keys)
        {
            var curve = new AnimationCurve();
            foreach ((float t, float a) in keys)
            {
                curve.AddKey(new Keyframe(t, a));
            }
            MakeLinear(curve);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(childPath, typeof(SpriteRenderer), "m_Color.a"), curve);
        }

        private static void MakeLinear(AnimationCurve curve)
        {
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            }
        }

        private static void BuildPrefab(
            string prefabPath, string stem, Sprite body, Sprite[] overlays,
            AnimatorController controller, float x, float[] puffY)
        {
            var root = new GameObject($"{stem}_Anim");
            var rootSr = root.AddComponent<SpriteRenderer>();
            rootSr.sprite = body;
            rootSr.sortingLayerName = YSortLayer;
            rootSr.spriteSortPoint = SpriteSortPoint.Pivot;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            for (int i = 0; i < 4; i++)
            {
                AddOverlay(root, $"Anim{i + 1}", overlays[i], new Vector2(x, puffY[i]));
            }

            AssetDatabase.DeleteAsset(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void AddOverlay(GameObject root, string name, Sprite sprite, Vector2 anchor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            // The anchor is the desired puff CENTER, but the shared steam sprites are
            // bottom-pivot (0.5, 0). Lower by half the puff's world height so the puff
            // CENTER sits at the anchor — without mutating the shared sprite's pivot.
            float halfHeightWorld = sprite.rect.height / Ppu * 0.5f;
            Vector2 p = anchor + ExtraOffset;
            go.transform.localPosition = new Vector3(p.x, p.y - halfHeightWorld, 0f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = YSortLayer;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            // Steam draws IN FRONT of the body. Under the iso CustomAxis Y-sort the
            // body (pivot at the south/bottom = lowest y) would otherwise paint over
            // an overlay positioned higher up; a +1 sortingOrder forces steam-over-
            // body, same reasoning as the 595 builder.
            sr.sortingOrder = SteamSortingOrder;
            // Start fully transparent; the clip drives every child's alpha from
            // frame 0, so 0 is a safe rest value (even Anim1, whose first key is 1).
            sr.color = new Color(1f, 1f, 1f, 0f);
        }
    }
}
