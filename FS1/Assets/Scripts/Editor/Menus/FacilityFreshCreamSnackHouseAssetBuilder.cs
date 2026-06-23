using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Build Facility FreshCreamSnackHouse Assets — ports the previous
    /// project's (nami) FreshCreamSnackHouse decoration (CMS 595). The body is a
    /// STATIC gingerbread snack-house; the only motion is a rising STEAM puff that
    /// drifts up out of the chimney. nami implemented this as four overlay sprites
    /// stacked above the body, each fading its m_Color.a in then out in sequence —
    /// so a single puff appears to rise through four positions, lowest (Anim1) to
    /// highest (Anim4), over 5/6 s, then loops.
    ///
    /// Why a self-contained "{Stem}_Anim" prefab (not a flat swap, not the
    /// production-gated chimney smoke):
    ///   - It is NOT a flat sprite swap — the body never changes; four SEPARATE
    ///     child SpriteRenderers fade independently, so FacilityDecoLoop (which
    ///     animates only m_Sprite on the root) cannot express it.
    ///   - It is NOT the production-gated chimney-smoke system either. That smoke
    ///     only shows while a facility "produces". This facility is a Decoration —
    ///     it never produces — so production-gated smoke would never appear. The
    ///     steam here must play ALWAYS, so it is baked into an always-looping
    ///     self-contained prefab, exactly like SheepFence.
    /// FacilitySpawner probes richest-art-first and instantiates a "{Sprite}_Anim"
    /// prefab when present, so registering one at address
    /// "Facility_Deco_FreshCreamSnackHouse_Anim" makes the in-world facility play
    /// this animation while the static "Facility_Deco_FreshCreamSnackHouse.png"
    /// stays the inventory/placement image. No CMS change.
    ///
    /// The steam-puff alpha-fade mechanic: the clip carries FOUR float curves,
    /// every one binding m_Color.a on a child SpriteRenderer (Anim1..Anim4). No
    /// sprite-swap, position, rotation, or flip curves — each child keeps a FIXED
    /// sprite and a FIXED local position; only its alpha pulses. The four pulses
    /// are staggered (each peaks one frame after the previous), reproducing a puff
    /// climbing the four stacked positions.
    ///
    /// All numbers below (child local positions, the four alpha keyframe curves,
    /// frameRate, loop/stop times, sprite assignments) are transcribed verbatim
    /// from the nami Animation_Idle_Facility_Eco_FreshCreamSnackHouse.anim and its
    /// prefab (nami px ÷ 64 for FS1 world units, since the FS1 base body sprite is
    /// PPU 64). Overlay sprites are the shared Anim_Facility_Steam_1/2/3/4 puffs
    /// (already imported, also used by the chimney-smoke crossfade prefab — so this
    /// builder never re-imports them). nami's Anim4 = Steam_4 (the largest puff),
    /// confirmed from the prefab; the white4 texture is the invisible `flat` decoy
    /// (alpha 0), NOT a steam puff.
    ///
    /// Built through AnimationUtility / AnimatorController / TextureImporter APIs —
    /// never hand-written YAML — so all sprite refs resolve correctly. Idempotent:
    /// delete + recreate.
    /// </summary>
    public static class FacilityFreshCreamSnackHouseAssetBuilder
    {
        private const string ArtFolder = "Assets/Content/Homestead/Art/Facility";
        private const string Stem = "Facility_Deco_FreshCreamSnackHouse";
        private const string YSortLayer = "GameplayYSort"; // TILE_GRID.md sorting layer
        private const int SteamSortingOrder = 1; // steam draws in front of the body (order 0)
        private const float Fps = 6f;
        private const float StopTime = 0.8333333f; // 5/6 s, one full puff cycle
        private const float NamiPpu = 64f; // nami px → FS1 world divisor (FS1 body PPU)

        // Overlay sprite stems — the shared steam puffs already in the Facility
        // folder (also used by the chimney-smoke crossfade prefab). nami's Anim1..4
        // map to Steam_1..4 (confirmed from the nami prefab; white4 was the invisible
        // `flat` decoy, NOT Anim4).
        private const string Steam1 = "Anim_Facility_Steam_1";
        private const string Steam2 = "Anim_Facility_Steam_2";
        private const string Steam3 = "Anim_Facility_Steam_3";
        private const string Steam4 = "Anim_Facility_Steam_4";

        // QA nudge (world units) added to EVERY child overlay position. Default zero.
        // nami anchors the puffs at body-pivot + y≈3.0–3.6 world (the roofline /
        // chimney). If the FS1 art's chimney sits elsewhere, nudge the whole steam
        // column here rather than editing each child below.
        private static readonly Vector2 ExtraOffset = Vector2.zero;

        // Per-child fixed local position (nami px ÷ 64). x is constant -10/64 =
        // -0.15625 (slightly left of center, per nami) for all four; only y rises.
        // Anim1 lowest → Anim4 highest, so the staggered fade reads as a rising puff.
        // Positions measured from the FS1 base sprite's actual candy chimney
        // (gridded-overlay measurement: opening center ≈ x-0.30, top ≈ y3.0), Anim1
        // at the opening then +0.15 rise — calibrated against 606 (owner-confirmed).
        private static readonly (string Name, Vector2 Pos)[] Children =
        {
            ("Anim1", new Vector2(-0.15f, 3.35f)),
            ("Anim2", new Vector2(-0.15f, 3.50f)),
            ("Anim3", new Vector2(-0.15f, 3.65f)),
            ("Anim4", new Vector2(-0.15f, 3.80f)),
        };

        // Per-child m_Color.a keyframes (time s → alpha), transcribed verbatim from
        // the nami clip. LINEAR tangents → a soft triangular rise/fall (the source
        // intent is a smooth puff, not a hard blink). Each child fades in one frame
        // after the previous and out one frame later, so the visible puff climbs.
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

        [MenuItem("FS1/Build Facility FreshCreamSnackHouse Assets")]
        public static void Build()
        {
            // 1. Resolve the four shared steam-puff sprites (loaded as-is — never
            //    re-imported; AddOverlay compensates their bottom pivot).
            Sprite steam1 = LoadOverlaySprite(Steam1);
            Sprite steam2 = LoadOverlaySprite(Steam2);
            Sprite steam3 = LoadOverlaySprite(Steam3);
            Sprite steam4 = LoadOverlaySprite(Steam4);
            if (steam1 == null || steam2 == null || steam3 == null || steam4 == null)
            {
                Debug.LogError("[FreshCreamSnackHouse] One or more overlay sprites missing; aborting.");
                return;
            }

            Sprite[] overlays = { steam1, steam2, steam3, steam4 };

            // 2. Resolve the static body sprite (the prefab root SpriteRenderer).
            Sprite body = LoadBodySprite();
            if (body == null)
            {
                Debug.LogError($"[FreshCreamSnackHouse] Base body sprite missing: {ArtFolder}/{Stem}.png");
                return;
            }

            // Distinct stems for prefab / controller / clip so the prefab claims the
            // "{Stem}_Anim" Addressables address (what FacilitySpawner probes) while
            // the auto-registered .controller does NOT collide with it. The .anim is
            // not in the Art_Facility rule (unregistered).
            string clipPath = $"{ArtFolder}/{Stem}_AnimClip.anim";
            string controllerPath = $"{ArtFolder}/{Stem}_AnimCtrl.controller";
            string prefabPath = $"{ArtFolder}/{Stem}_Anim.prefab";

            // 3. Clip — four m_Color.a fade curves.
            BuildClip(clipPath);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);

            // 4. Single-default-state always-loop controller playing the clip.
            AssetDatabase.DeleteAsset(controllerPath);
            AnimatorController controller =
                AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath, clip);

            // 5. Prefab — static body root (SR + Animator) + four overlay child SRs.
            BuildPrefab(prefabPath, body, overlays, controller);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            FS1.Editor.Addressables.AddressablesAutoRegistrarBuildSync.ResyncAllRules();
            Debug.Log(
                "[FreshCreamSnackHouse] Built steam-puff clip + controller + prefab and resynced Addressables.");
        }

        // Load an overlay puff sprite WITHOUT touching its import settings. These are
        // the SHARED Anim_Facility_Steam_1..4 sprites — the chimney-smoke crossfade
        // prefab references them by GUID, so re-pivoting/re-importing here would shift
        // the puffs in that prefab too. They ship alignment-7 / pivot (0.5, 0) / PPU
        // 64; AddOverlay compensates the bottom pivot per puff so the nami
        // (center-pivot) anchor positions still land correctly.
        private static Sprite LoadOverlaySprite(string stem)
        {
            string path = $"{ArtFolder}/{stem}.png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                Debug.LogError($"[FreshCreamSnackHouse] Overlay sprite not found: {path}");
            }
            return sprite;
        }

        // The FS1 body PNG is imported Multiple with one sub-sprite "{Stem}_0".
        // Prefer that sub-sprite; if the importer is not Multiple (or the sub-sprite
        // is absent), fall back to the plain top-level Sprite at the path.
        private static Sprite LoadBodySprite()
        {
            string path = $"{ArtFolder}/{Stem}.png";
            foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (obj is Sprite s && s.name == $"{Stem}_0")
                {
                    return s;
                }
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void BuildClip(string path)
        {
            var clip = new AnimationClip { frameRate = Fps };

            SetAlphaCurve(clip, "Anim1", Anim1Keys);
            SetAlphaCurve(clip, "Anim2", Anim2Keys);
            SetAlphaCurve(clip, "Anim3", Anim3Keys);
            SetAlphaCurve(clip, "Anim4", Anim4Keys);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = StopTime;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
        }

        // One m_Color.a float curve on the named child SpriteRenderer. LINEAR
        // tangents reproduce the source's soft puff rise (nami stored Infinity
        // slopes, but the keyed values read as a smooth triangular fade).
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
            string prefabPath, Sprite body, Sprite[] overlays, AnimatorController controller)
        {
            var root = new GameObject($"{Stem}_Anim");
            var rootSr = root.AddComponent<SpriteRenderer>();
            rootSr.sprite = body;
            rootSr.sortingLayerName = YSortLayer;
            rootSr.spriteSortPoint = SpriteSortPoint.Pivot;
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            for (int i = 0; i < Children.Length; i++)
            {
                AddOverlay(root, Children[i].Name, overlays[i], Children[i].Pos);
            }

            AssetDatabase.DeleteAsset(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
        }

        private static void AddOverlay(GameObject root, string name, Sprite sprite, Vector2 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            // The nami positions assume a CENTER-pivot puff; the shared steam sprites
            // are bottom-pivot (0.5, 0). Lower by half the puff's world height so the
            // puff CENTER sits at the nami anchor — matches the source without
            // mutating the shared sprite's pivot.
            float halfHeightWorld = sprite.rect.height / NamiPpu * 0.5f;
            Vector2 p = pos + ExtraOffset;
            go.transform.localPosition = new Vector3(p.x, p.y - halfHeightWorld, 0f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = YSortLayer;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            // Steam draws IN FRONT of the body. Under the iso CustomAxis Y-sort the
            // body (pivot at the south/bottom = lowest y) would otherwise paint over
            // an overlay positioned higher up; a +1 sortingOrder forces steam-over-
            // body, same reasoning as SheepFence's sheep.
            sr.sortingOrder = SteamSortingOrder;
            // Start fully transparent; the clip drives every child's alpha from
            // frame 0, so 0 is a safe rest value (even Anim1, whose first key is 1).
            sr.color = new Color(1f, 1f, 1f, 0f);
        }
    }
}
