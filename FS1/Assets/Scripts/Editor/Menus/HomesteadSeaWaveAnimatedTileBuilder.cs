using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Debug = UnityEngine.Debug;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Homestead Sea Wave Tiles... — generates the per-tile wave animation
    /// frames (via the python frame generator) and bakes the 8 frames of each
    /// water tile (tile_11..tile_18) into an AnimatedTile, in one idempotent pass:
    ///   1. Generate : run tools/python/homestead_sea_wave_frames.py with one
    ///                 --no-* flag per UNCHECKED motion-layer toggle, producing
    ///                 64 PNGs under CoastIsometric/WaveFrames/.
    ///   2. Import   : enforce the Sprite importer settings every frame PNG needs
    ///                 (Single sprite, PPU 512, Point filter, custom pivot, no
    ///                 mipmaps) mirrored from the source CoastIsometric tiles.
    ///   3. Bake     : for each tile id, turn the static tile_{id}.asset into an
    ///                 8-frame AnimatedTile WITHOUT destroying its GUID — scene
    ///                 Tilemaps reference these tiles by GUID, so a DeleteAsset +
    ///                 CreateAsset (which mints a fresh GUID) would silently
    ///                 orphan every painted cell. We CreateAsset OVER the existing
    ///                 path (preserves the .meta and its GUID) and assert the GUID
    ///                 is unchanged.
    ///   4. Scene    : refresh the HomesteadScene Tilemaps so their stale
    ///                 m_TileSpriteArray sprite cache picks up the swapped tiles.
    ///
    /// The build half (steps 2-4) is also a public static BuildAll() so unity-cli
    /// can run it headlessly (it never opens the window, never prompts). The
    /// Generate step (python) is window-only — a headless caller is expected to
    /// have generated frames already, or to call BuildAll() purely to re-bake.
    ///
    /// CRITICAL: AnimatedTile assets are created GUID-preserving (CreateAsset over
    /// the existing path, NEVER DeleteAsset) — unlike the chimney-smoke builder,
    /// whose anim/controller/prefab have no external GUID references to protect.
    /// </summary>
    public sealed class HomesteadSeaWaveAnimatedTileBuilder : EditorWindow
    {
        private const string TileFolder =
            "Assets/Content/Homestead/Art/Tiles/CoastIsometric";
        private const string FrameFolder = TileFolder + "/WaveFrames";
        private const string SourceTilePath = TileFolder + "/tile_11.png";
        private const string ScenePath = "Assets/Scenes/HomesteadScene.unity";

        // Frame rate of the wave loop comes from HomesteadConfig.seaWaveFrameRate
        // (designer-tunable in the Inspector); this is only the fallback when the
        // asset or field is missing/invalid. Read via SerializedObject so the
        // HomesteadConfig field can stay private per its editor-tooling convention.
        private const string HomesteadConfigPath =
            "Assets/Content/Shared/Config/HomesteadConfig.asset";
        private const float FallbackFrameRate = 4f;

        private const int FirstTileId = 11;
        private const int LastTileId = 18;
        // Defaults for the window controls; the build pass itself detects the
        // actual frame count from the PNGs on disk (DetectFramesPerTile).
        private const int DefaultFramesPerTile = 8;
        private const float DefaultFoamAmp = 6f;
        private const float SpritePixelsPerUnit = 512f;
        // Custom pivot fraction mirrors the source CoastIsometric tile metas
        // (spritePivot y = 154/666 ~= 0.2312): the iso ground contact point of
        // the 512x333 diamond-plus-sidewall sprite.
        private static readonly Vector2 SpritePivot = new Vector2(0.5f, 154f / 666f);

        // EditorPrefs keys for the four motion-layer toggles. Each maps to one
        // python --no-* flag when its toggle is UNCHECKED.
        private const string PrefUndulation = "FS1.SeaWave.Undulation";
        private const string PrefFade = "FS1.SeaWave.Fade";
        private const string PrefFoam = "FS1.SeaWave.Foam";
        private const string PrefShimmer = "FS1.SeaWave.Shimmer";
        private const string PrefFrames = "FS1.SeaWave.Frames";
        private const string PrefFoamAmp = "FS1.SeaWave.FoamAmp";

        private bool undulation = true;
        private bool fade = true;
        private bool foam = true;
        private bool shimmer = true;
        private int framesPerTile = DefaultFramesPerTile;
        private float foamAmp = DefaultFoamAmp;

        [MenuItem("FS1/Homestead Sea Wave Tiles...")]
        public static void Open()
        {
            var window = GetWindow<HomesteadSeaWaveAnimatedTileBuilder>(true,
                "Homestead Sea Wave Tiles", true);
            window.minSize = new Vector2(380f, 240f);
            window.Show();
        }

        // Mirrors generation_settings.json written by the python generator —
        // the authoritative record of what is actually baked on disk.
        [System.Serializable]
        private sealed class GenerationSettings
        {
            public int frames;
            public float foamAmp;
            public bool undulation;
            public bool fade;
            public bool foam;
            public bool shimmer;
        }

        private void OnEnable()
        {
            undulation = EditorPrefs.GetBool(PrefUndulation, true);
            fade = EditorPrefs.GetBool(PrefFade, true);
            foam = EditorPrefs.GetBool(PrefFoam, true);
            shimmer = EditorPrefs.GetBool(PrefShimmer, true);
            framesPerTile = EditorPrefs.GetInt(PrefFrames, DefaultFramesPerTile);
            foamAmp = EditorPrefs.GetFloat(PrefFoamAmp, DefaultFoamAmp);

            // Prefer the generator's own record of the last run over editor
            // prefs: the generator may have been run from the CLI, in which
            // case the prefs are stale and would silently revert the baked
            // look on the next Generate & Build.
            string settingsPath = ProjectRelativeToAbsolute(
                $"{FrameFolder}/generation_settings.json");
            if (File.Exists(settingsPath))
            {
                try
                {
                    var baked = JsonUtility.FromJson<GenerationSettings>(
                        File.ReadAllText(settingsPath));
                    if (baked != null && baked.frames > 0)
                    {
                        undulation = baked.undulation;
                        fade = baked.fade;
                        foam = baked.foam;
                        shimmer = baked.shimmer;
                        framesPerTile = baked.frames;
                        foamAmp = baked.foamAmp;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning(
                        $"[SeaWave] Could not read {settingsPath}: {ex.Message}");
                }
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Motion Layers", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Unchecked layers are disabled via the matching python --no-* flag.",
                MessageType.None);

            EditorGUI.BeginChangeCheck();
            undulation = EditorGUILayout.ToggleLeft("Squiggle undulation", undulation);
            fade = EditorGUILayout.ToggleLeft("Squiggle fade", fade);
            foam = EditorGUILayout.ToggleLeft("Foam wash over sand", foam);
            shimmer = EditorGUILayout.ToggleLeft("Water shimmer", shimmer);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Wave Shape", EditorStyles.boldLabel);
            // Larger run-ups need more frames to stay smooth: per-frame jump
            // ~= amplitude / frames. Rough guide: 6px->8f, 14px->12f, 30px->16f.
            foamAmp = EditorGUILayout.Slider(
                new GUIContent("Foam run-up (px)",
                    "How far the foam band washes over the sand (art px). "
                    + "Raise Frames together to keep big run-ups smooth."),
                foamAmp, 0f, 60f);
            framesPerTile = EditorGUILayout.IntSlider(
                new GUIContent("Frames",
                    "Animation frames per tile. Cycle length = frames / "
                    + "HomesteadConfig frame rate."),
                framesPerTile, 4, 24);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetBool(PrefUndulation, undulation);
                EditorPrefs.SetBool(PrefFade, fade);
                EditorPrefs.SetBool(PrefFoam, foam);
                EditorPrefs.SetBool(PrefShimmer, shimmer);
                EditorPrefs.SetInt(PrefFrames, framesPerTile);
                EditorPrefs.SetFloat(PrefFoamAmp, foamAmp);
            }

            EditorGUILayout.Space();
            float frameRate = ResolveFrameRate();
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.FloatField(
                    "Frame Rate (HomesteadConfig)", frameRate);
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("Generate & Build", GUILayout.Height(32f)))
            {
                GenerateAndBuild();
            }
        }

        /// <summary>
        /// Headless entry, fired via the headless MenuItem below (unity-cli menu).
        /// Runs the build half only (importer enforcement + GUID-preserving
        /// AnimatedTile bake + scene refresh) — it never opens the window and
        /// never prompts (uses OpenScene directly), so it cannot hang an
        /// automated session. Returns a human-readable summary.
        /// </summary>
        public static string BuildAll()
        {
            return RunBuild(false);
        }

        // Headless menu entry for unity-cli automation. exec compiles snippets
        // with csc on every call and can stall the connector (UNITY_CLI.md), so
        // automation fires this MenuItem via `unity-cli menu` instead. Build
        // only — frames must already exist (run the python generator first).
        [MenuItem("FS1/Build Homestead Sea Wave Tiles (Headless)")]
        private static void BuildAllHeadless()
        {
            Debug.Log(BuildAll());
        }

        private void GenerateAndBuild()
        {
            if (!RunGenerator())
            {
                // RunGenerator already logged the failure and the manual command.
                return;
            }

            if (!VerifyFramesExist(framesPerTile))
            {
                return;
            }

            AssetDatabase.Refresh();
            string summary = RunBuild(true);
            Debug.Log(summary);
        }

        private bool RunGenerator()
        {
            // Repo root = parent of the Unity project folder (dataPath is
            // <repo>/FS1/Assets, so ../.. is the repo root that holds tools/).
            string repoRoot = Path.GetFullPath(
                Path.Combine(Application.dataPath, "../.."));
            string scriptRelative = "tools/python/homestead_sea_wave_frames.py";

            var argsBuilder = new StringBuilder();
            argsBuilder.Append('"').Append(scriptRelative).Append('"');
            // InvariantCulture: a comma decimal separator would split the arg.
            argsBuilder.Append(" --frames ").Append(framesPerTile);
            argsBuilder.Append(" --foam-amp ").Append(
                foamAmp.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            if (!undulation)
            {
                argsBuilder.Append(" --no-undulation");
            }
            if (!fade)
            {
                argsBuilder.Append(" --no-fade");
            }
            if (!foam)
            {
                argsBuilder.Append(" --no-foam");
            }
            if (!shimmer)
            {
                argsBuilder.Append(" --no-shimmer");
            }
            string arguments = argsBuilder.ToString();
            string manualCommand = $"cd \"{repoRoot}\" && python {arguments}";

            var startInfo = new ProcessStartInfo
            {
                FileName = "python",
                Arguments = arguments,
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            Process process;
            try
            {
                process = Process.Start(startInfo);
            }
            catch (System.Exception ex)
            {
                // python missing / not on PATH — never proceed to build from
                // stale frames; tell the user exactly how to run it by hand.
                Debug.LogError(
                    "[SeaWave] Failed to start python — is it installed and on " +
                    $"PATH? {ex.Message}\nRun the generator manually:\n  {manualCommand}");
                return false;
            }

            if (process == null)
            {
                Debug.LogError(
                    "[SeaWave] python process did not start. Run manually:\n" +
                    $"  {manualCommand}");
                return false;
            }

            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (!string.IsNullOrEmpty(stdout))
            {
                Debug.Log($"[SeaWave] python stdout:\n{stdout}");
            }
            if (!string.IsNullOrEmpty(stderr))
            {
                Debug.Log($"[SeaWave] python stderr:\n{stderr}");
            }

            if (process.ExitCode != 0)
            {
                Debug.LogError(
                    $"[SeaWave] python exited with code {process.ExitCode} — " +
                    "aborting before build so stale frames are never baked.\n" +
                    $"Run the generator manually:\n  {manualCommand}");
                return false;
            }

            return true;
        }

        private static bool VerifyFramesExist(int framesPerTile)
        {
            var missing = new List<string>();
            for (int id = FirstTileId; id <= LastTileId; id++)
            {
                for (int frame = 0; frame < framesPerTile; frame++)
                {
                    string path = $"{FrameFolder}/tile_{id}_wave_{frame}.png";
                    string absolute = ProjectRelativeToAbsolute(path);
                    if (!File.Exists(absolute))
                    {
                        missing.Add(path);
                    }
                }
            }

            if (missing.Count > 0)
            {
                int expected = framesPerTile * (LastTileId - FirstTileId + 1);
                Debug.LogError(
                    $"[SeaWave] Generator did not produce all {expected} expected " +
                    $"PNGs — {missing.Count} missing, aborting build. First missing: " +
                    $"{missing[0]}");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Detects the frame count from the PNGs on disk (the generator may have
        /// been run with any --frames value). All 8 tiles must agree — a mixed
        /// count would break the synchronized clock (tiles would drift apart),
        /// so any mismatch returns -1 and the build must abort.
        /// </summary>
        private static int DetectFramesPerTile()
        {
            int detected = -1;
            for (int id = FirstTileId; id <= LastTileId; id++)
            {
                int count = 0;
                while (File.Exists(ProjectRelativeToAbsolute(
                           $"{FrameFolder}/tile_{id}_wave_{count}.png")))
                {
                    count++;
                }
                if (count == 0)
                {
                    Debug.LogError(
                        $"[SeaWave] No frames found for tile_{id} under " +
                        $"{FrameFolder} — run the generator first.");
                    return -1;
                }
                if (detected < 0)
                {
                    detected = count;
                }
                else if (count != detected)
                {
                    Debug.LogError(
                        $"[SeaWave] Frame count mismatch: tile_{FirstTileId} has " +
                        $"{detected} frames but tile_{id} has {count}. Mixed counts " +
                        "would desynchronize the shared clock — re-run the generator.");
                    return -1;
                }
            }
            return detected;
        }

        private static string RunBuild(bool promptSaveScene)
        {
            int framesPerTile = DetectFramesPerTile();
            if (framesPerTile < 0)
            {
                const string aborted =
                    "[SeaWave] Build ABORTED — frame detection failed (see errors).";
                Debug.LogError(aborted);
                return aborted;
            }

            float frameRate = ResolveFrameRate();
            var report = new StringBuilder();
            report.AppendLine("[SeaWave] Build summary:");
            report.AppendLine($"  Frame rate baked: {frameRate} fps");
            report.AppendLine(
                $"  Frames per tile: {framesPerTile} (cycle " +
                $"{framesPerTile / frameRate:0.##} s)");

            // STEP 1 — importer enforcement. StartAssetEditing batches the
            // reimports; they actually flush at StopAssetEditing. This MUST be a
            // self-contained block that closes BEFORE we load sprites below —
            // LoadAssetAtPath<Sprite> returns null for a PNG whose Single-sprite
            // import is still queued inside an open StartAssetEditing scope.
            int reimported = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int id = FirstTileId; id <= LastTileId; id++)
                {
                    for (int frame = 0; frame < framesPerTile; frame++)
                    {
                        string path = $"{FrameFolder}/tile_{id}_wave_{frame}.png";
                        if (EnforceFrameImporter(path))
                        {
                            reimported++;
                        }
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            report.AppendLine(
                $"  Importer settings: {reimported} frame(s) reimported (rest " +
                "already correct).");

            // STEP 2 — GUID-preserving AnimatedTile bake. NOT inside
            // StartAssetEditing: deferring the sprite imports/loads there can
            // return null sprites and break the bake.
            bool allOk = true;
            for (int id = FirstTileId; id <= LastTileId; id++)
            {
                string result = BuildAnimatedTile(id, framesPerTile, frameRate, ref allOk);
                report.AppendLine($"  tile_{id}: {result}");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // STEP 3 — scene sprite-cache refresh.
            string sceneResult = RefreshSceneTilemaps(promptSaveScene);
            report.AppendLine($"  Scene: {sceneResult}");

            report.AppendLine(allOk
                ? "  Result: OK."
                : "  Result: FAILED (see per-tile GUID errors above).");

            string summary = report.ToString();
            Debug.Log(summary);
            return summary;
        }

        /// <summary>
        /// Enforces the Sprite importer settings the wave frames require, mirrored
        /// from the source CoastIsometric tiles. Returns true only if something
        /// actually changed (so the caller can SaveAndReimport idempotently).
        /// </summary>
        private static bool EnforceFrameImporter(string framePath)
        {
            var importer = AssetImporter.GetAtPath(framePath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError(
                    $"[SeaWave] No TextureImporter for {framePath} — skipping.");
                return false;
            }

            // Mirror the remaining importer settings from the source tile so the
            // frames match the art they animate (wrap mode, compression,
            // maxTextureSize, alphaIsTransparency).
            var source = AssetImporter.GetAtPath(SourceTilePath) as TextureImporter;
            TextureWrapMode wrapMode = source != null
                ? source.wrapMode
                : TextureWrapMode.Repeat;
            TextureImporterCompression compression = source != null
                ? source.textureCompression
                : TextureImporterCompression.Uncompressed;
            int maxTextureSize = source != null ? source.maxTextureSize : 2048;
            bool alphaIsTransparency = source == null || source.alphaIsTransparency;

            bool changed = false;

            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                changed = true;
            }
            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                changed = true;
            }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, SpritePixelsPerUnit))
            {
                importer.spritePixelsPerUnit = SpritePixelsPerUnit;
                changed = true;
            }
            if (importer.filterMode != FilterMode.Point)
            {
                importer.filterMode = FilterMode.Point;
                changed = true;
            }
            if (importer.mipmapEnabled)
            {
                importer.mipmapEnabled = false;
                changed = true;
            }
            if (importer.wrapMode != wrapMode)
            {
                importer.wrapMode = wrapMode;
                changed = true;
            }
            if (importer.textureCompression != compression)
            {
                importer.textureCompression = compression;
                changed = true;
            }
            if (importer.maxTextureSize != maxTextureSize)
            {
                importer.maxTextureSize = maxTextureSize;
                changed = true;
            }
            if (importer.alphaIsTransparency != alphaIsTransparency)
            {
                importer.alphaIsTransparency = alphaIsTransparency;
                changed = true;
            }

            // Custom alignment + pivot are not direct TextureImporter properties;
            // they live in TextureImporterSettings.
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.spriteAlignment != (int)SpriteAlignment.Custom)
            {
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                changed = true;
            }
            if (!Mathf.Approximately(settings.spritePivot.x, SpritePivot.x)
                || !Mathf.Approximately(settings.spritePivot.y, SpritePivot.y))
            {
                settings.spritePivot = SpritePivot;
                changed = true;
            }
            if (changed)
            {
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }
            return changed;
        }

        /// <summary>
        /// Builds (or updates in place) the AnimatedTile for one tile id, never
        /// destroying the existing asset GUID. Returns a per-tile result string;
        /// sets allOk to false on any GUID-preservation failure.
        /// </summary>
        private static string BuildAnimatedTile(
            int id, int framesPerTile, float frameRate, ref bool allOk)
        {
            string assetPath = $"{TileFolder}/tile_{id}.asset";

            var sprites = new Sprite[framesPerTile];
            for (int frame = 0; frame < framesPerTile; frame++)
            {
                string framePath = $"{FrameFolder}/tile_{id}_wave_{frame}.png";
                sprites[frame] = AssetDatabase.LoadAssetAtPath<Sprite>(framePath);
                if (sprites[frame] == null)
                {
                    allOk = false;
                    string error =
                        $"FAILED — frame sprite missing or not a Sprite: {framePath}";
                    Debug.LogError($"[SeaWave] tile_{id}: {error}");
                    return error;
                }
            }

            var existing = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
            var existingAnimated = existing as AnimatedTile;
            if (existingAnimated != null)
            {
                // Re-run path: update the AnimatedTile in place. GUID untouched.
                AssignAnimatedTileFields(existingAnimated, sprites, frameRate);
                EditorUtility.SetDirty(existingAnimated);
                return "updated in place (AnimatedTile already present).";
            }

            // First conversion: the asset is still a static Tile (or absent).
            // Capture the GUID BEFORE, CreateAsset OVER the same path (no
            // DeleteAsset — that would mint a fresh GUID and orphan scene refs),
            // then assert the GUID is unchanged.
            string guidBefore = AssetDatabase.AssetPathToGUID(assetPath);

            var animatedTile = ScriptableObject.CreateInstance<AnimatedTile>();
            animatedTile.name = $"tile_{id}";
            AssignAnimatedTileFields(animatedTile, sprites, frameRate);
            AssetDatabase.CreateAsset(animatedTile, assetPath);

            string guidAfter = AssetDatabase.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(guidBefore))
            {
                // No prior asset at this path — nothing to preserve, but flag it
                // because the scene cannot have referenced a tile that did not exist.
                return $"created new AnimatedTile (no prior asset; GUID {guidAfter}).";
            }
            if (guidBefore != guidAfter)
            {
                allOk = false;
                string error =
                    $"FAILED — GUID changed ({guidBefore} -> {guidAfter}); scene " +
                    "references are now orphaned.";
                Debug.LogError($"[SeaWave] tile_{id}: {error}");
                return error;
            }
            return $"converted static Tile -> AnimatedTile (GUID preserved {guidAfter}).";
        }

        private static void AssignAnimatedTileFields(
            AnimatedTile tile, Sprite[] sprites, float frameRate)
        {
            tile.m_AnimatedSprites = sprites;
            tile.m_MinSpeed = frameRate;
            tile.m_MaxSpeed = frameRate;
            tile.m_AnimationStartTime = 0f;
            tile.m_AnimationStartFrame = 0;
        }

        /// <summary>
        /// Opens HomesteadScene if not active, refreshes every Tilemap's stale
        /// m_TileSpriteArray cache (RefreshAllTiles), asserts each tilemap's
        /// animationFrameRate == 1 (effective fps = animationFrameRate * tile
        /// speed), then saves the scene. promptSaveScene gates the only
        /// interactive call — false in the headless BuildAll path.
        /// </summary>
        private static string RefreshSceneTilemaps(bool promptSaveScene)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (promptSaveScene)
                {
                    if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    {
                        return "skipped — user cancelled saving the current scene.";
                    }
                }
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Tilemap[] tilemaps = Object.FindObjectsByType<Tilemap>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (tilemaps.Length == 0)
            {
                return "no Tilemap components found in HomesteadScene.";
            }

            foreach (Tilemap tilemap in tilemaps)
            {
                tilemap.RefreshAllTiles();
                if (!Mathf.Approximately(tilemap.animationFrameRate, 1f))
                {
                    Debug.LogWarning(
                        $"[SeaWave] Tilemap '{tilemap.name}' has animationFrameRate " +
                        $"{tilemap.animationFrameRate} (expected 1). Effective fps = " +
                        "animationFrameRate * tile speed, so the baked frame rate " +
                        "will be multiplied by this value.");
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return $"refreshed {tilemaps.Length} Tilemap(s) and saved.";
        }

        private static float ResolveFrameRate()
        {
            var config = AssetDatabase.LoadAssetAtPath<FS1.Core.Config.HomesteadConfig>(
                HomesteadConfigPath);
            if (config == null)
            {
                Debug.LogWarning(
                    $"[SeaWave] HomesteadConfig not found at {HomesteadConfigPath} — using " +
                    $"fallback frame rate {FallbackFrameRate}.");
                return FallbackFrameRate;
            }
            var serialized = new SerializedObject(config);
            SerializedProperty prop =
                serialized.FindProperty("seaWaveFrameRate");
            if (prop == null || prop.floatValue <= 0f)
            {
                Debug.LogWarning(
                    "[SeaWave] HomesteadConfig.seaWaveFrameRate missing or " +
                    $"invalid — using fallback frame rate {FallbackFrameRate}.");
                return FallbackFrameRate;
            }
            return prop.floatValue;
        }

        private static string ProjectRelativeToAbsolute(string projectRelativePath)
        {
            // dataPath is <project>/Assets; strip the leading "Assets/" and join.
            string trimmed = projectRelativePath.Substring("Assets/".Length);
            return Path.Combine(Application.dataPath, trimmed);
        }
    }
}
