using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FS1.Editor.Addressables;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FS1.Editor.Build
{
    /// <summary>
    /// Batch-mode player build entry points invoked by the go/runner build buttons:
    /// Unity.exe -batchmode -nographics -quit -buildTarget &lt;target&gt;
    /// -executeMethod FS1.Editor.Build.PlayerBuilder.&lt;Method&gt; -buildOutputPath &lt;dir&gt;.
    /// Any failure exits the process with code 1 so the runner history marks the command failed;
    /// success returns normally and -quit exits with code 0.
    /// </summary>
    public static class PlayerBuilder
    {
        // Android has no applicationIdentifier in ProjectSettings.asset (only Standalone has
        // one), and an empty identifier fails the Gradle build. Dev-only value; must be
        // replaced once before store registration, after which it can never change.
        private const string AndroidPackageId = "com.jaykay.fs1";

        // Custom CLI argument carrying the artifact directory. Unity passes unknown flags
        // through untouched, so we read it back from Environment.GetCommandLineArgs().
        private const string OutputPathArg = "-buildOutputPath";

        private const string ProductName = "FS1";

        /// <summary>
        /// Builds a debug-signed release APK (no keystore) to &lt;outputPath&gt;/FS1.apk.
        /// The Android target switch itself is done by Unity's -buildTarget CLI flag.
        /// </summary>
        public static void BuildAndroid()
        {
            BuildAndroidInternal(false);
        }

        /// <summary>
        /// Development-build variant of <see cref="BuildAndroid"/>: DEVELOPMENT_BUILD is
        /// defined, so the in-game debug console / cheat commands are included. Output is
        /// &lt;outputPath&gt;/FS1-dev.apk (default folder build/android-dev).
        /// </summary>
        public static void BuildAndroidDev()
        {
            BuildAndroidInternal(true);
        }

        /// <summary>
        /// Builds the Windows 64-bit release player to &lt;outputPath&gt;/FS1/FS1.exe, then
        /// strips the Burst debug-symbol folder and packs the player into
        /// &lt;outputPath&gt;/FS1-&lt;bundleVersion&gt;.zip ready for distribution. Adds
        /// FS1_STEAM_RELEASE to the Standalone defines (STEAMWORKS_NET;
        /// FS1_INCLUDE_LOCALBACKEND) for the build, producing the designed
        /// Steam/offline ship configuration (LOCALBACKEND.md §2).
        /// </summary>
        public static void BuildWindows()
        {
            BuildWindowsInternal(false);
        }

        /// <summary>
        /// Development-build variant of <see cref="BuildWindows"/>: DEVELOPMENT_BUILD is
        /// defined, so the in-game debug console / cheat commands are included. Output zip
        /// is FS1-&lt;bundleVersion&gt;-dev.zip (default folder build/windows-dev).
        /// </summary>
        public static void BuildWindowsDev()
        {
            BuildWindowsInternal(true);
        }

        private static void BuildAndroidInternal(bool development)
        {
            if (!IsBatchMode() || !IsActiveTarget(BuildTarget.Android))
            {
                return;
            }

            // Set the missing Android identifier in-memory for this session only; -quit ends
            // the process and nothing is written back to ProjectSettings.asset.
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, AndroidPackageId);

            // Debug signing is enough for device install/test and needs no secret management.
            PlayerSettings.Android.useCustomKeystore = false;

            // APK installs directly via adb; AAB is only needed for store uploads.
            EditorUserBuildSettings.buildAppBundle = false;

            // ARM64 only — modern Android devices are arm64-v8a. (Unity 6 has no
            // general Android x86_64 target: its X86_64 enum is the deprecated
            // "x86-64 (Magic Leap)" variant and fails the build, so Intel emulators
            // like BlueStacks can't run a native build of this app — test on a real
            // ARM device.) Pinned per build so a thrashed ProjectSettings value can't
            // change it.
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

            string outputDir = GetOutputDir(development ? "android-dev" : "android");

            // The -dev suffix keeps the two APKs distinguishable when shared as bare files;
            // both install over each other on-device (same package id, same debug key).
            string apkName = ProductName + (development ? "-dev" : "") + ".apk";
            Run(BuildTarget.Android, Path.Combine(outputDir, apkName),
                development ? BuildOptions.Development : BuildOptions.None);
        }

        private static void BuildWindowsInternal(bool development)
        {
            if (!IsBatchMode() || !IsActiveTarget(BuildTarget.StandaloneWindows64))
            {
                return;
            }

            // Player builds default to a resizable window, not the fullscreen mode
            // stored in ProjectSettings. In-memory only (-quit; never saved). Note:
            // a machine that already ran the player keeps its last screen state in
            // PlayerPrefs (registry Screenmanager keys), which overrides this default.
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;

            // FS1_STEAM_RELEASE is the designed Steam-release configuration
            // (FS1_INCLUDE_LOCALBACKEND && !UNITY_EDITOR && !DEVELOPMENT_BUILD,
            // LOCALBACKEND.md §2): pins Local* backends, registers the NoOp
            // credential store, strips dev resolvers. Passed via
            // BuildPlayerOptions.extraScriptingDefines so it applies to THIS build's
            // compile only — NEVER via SetScriptingDefineSymbols, which persists into
            // ProjectSettings.asset and would force the Steam-release path in the
            // editor too (breaking dev resolvers / dev login in-editor).
            string[] extraDefines = development ? null : new[] { "FS1_STEAM_RELEASE" };

            string outputDir = GetOutputDir(development ? "windows-dev" : "windows");
            if (!Run(BuildTarget.StandaloneWindows64,
                Path.Combine(outputDir, ProductName, ProductName + ".exe"),
                development ? BuildOptions.Development : BuildOptions.None,
                extraDefines))
            {
                return;
            }

            try
            {
                PackWindowsArtifacts(outputDir, development);
            }
            catch (Exception ex)
            {
                // The player itself built fine, but the zip is the deliverable the
                // runner button promises — treat packaging failure as build failure.
                Fail($"Packaging failed: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private static bool IsBatchMode()
        {
            if (Application.isBatchMode)
            {
                return true;
            }

            Debug.LogError("[PlayerBuilder] Player builds must run in batch mode.");
            return false;
        }

        // Unity's -buildTarget switch fails silently when the platform module is not
        // installed (the active target just stays as-is), so without this guard a missing
        // Android module would emit a Windows player into build/android.
        private static bool IsActiveTarget(BuildTarget expected)
        {
            if (EditorUserBuildSettings.activeBuildTarget == expected)
            {
                return true;
            }

            Debug.LogError(
                $"[PlayerBuilder] Active build target is " +
                $"{EditorUserBuildSettings.activeBuildTarget}, expected {expected}. " +
                "Is the platform build support module installed?");
            EditorApplication.Exit(1);
            return false;
        }

        private static string GetOutputDir(string defaultSubdir)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], OutputPathArg, StringComparison.OrdinalIgnoreCase))
                {
                    return Path.GetFullPath(args[i + 1]);
                }
            }

            // dataPath is <repo>/FS1/Assets, so two levels up is the repo root.
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(repoRoot, "build", defaultSubdir);
        }

        // Deletes Unity's Burst debug-symbol folder (explicitly named DoNotShip) and
        // zips the player folder to FS1-<bundleVersion>[-dev].zip next to it, so the
        // zip contains exactly what testers / end users should receive.
        private static void PackWindowsArtifacts(string outputDir, bool development)
        {
            string playerDir = Path.Combine(outputDir, ProductName);

            // Local test builds run outside Steam, so SteamAPI.Init() needs the dev
            // appid file (480/Spacewar, STEAMWORKS.md) next to the exe — the same way
            // the repo-root copy makes Init succeed in the editor. Without it the
            // player falls back to the mock device-derived Steam ID, which also means
            // a different save DB identity than the editor. A real SteamPipe-
            // distributed release must NOT ship this file; remove this copy when the
            // depot upload pipeline lands.
            string appIdSrc = Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "steam_appid.txt"));
            if (File.Exists(appIdSrc))
            {
                File.Copy(appIdSrc, Path.Combine(playerDir, "steam_appid.txt"), true);
            }

            string burstDebugDir = Path.Combine(
                playerDir, ProductName + "_BurstDebugInformation_DoNotShip");
            if (Directory.Exists(burstDebugDir))
            {
                Directory.Delete(burstDebugDir, true);
                Debug.Log($"[PlayerBuilder] Removed {burstDebugDir}");
            }

            string devSuffix = development ? "-dev" : "";
            string zipPath = Path.Combine(
                outputDir, $"{ProductName}-{PlayerSettings.bundleVersion}{devSuffix}.zip");
            if (File.Exists(zipPath))
            {
                // CreateFromDirectory refuses to overwrite an existing archive.
                File.Delete(zipPath);
            }

            Debug.Log($"[PlayerBuilder] Zipping player to {zipPath}...");

            // includeBaseDirectory keeps the FS1/ folder as the zip root so extracting
            // produces a single folder instead of spilling files everywhere.
            ZipFile.CreateFromDirectory(
                playerDir, zipPath, System.IO.Compression.CompressionLevel.Optimal, true);

            long zipMb = new FileInfo(zipPath).Length / (1024 * 1024);
            Debug.Log($"[PlayerBuilder] Zip done: {zipPath} ({zipMb}MB)");
        }

        // extraDefines are applied to this build's script compile only (via
        // BuildPlayerOptions.extraScriptingDefines) and are never written back to
        // ProjectSettings — pass null for none.
        private static bool Run(
            BuildTarget target, string locationPathName, BuildOptions options,
            string[] extraDefines = null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(locationPathName));

                string[] scenes = EditorBuildSettings.scenes
                    .Where(scene => scene.enabled)
                    .Select(scene => scene.path)
                    .ToArray();
                if (scenes.Length == 0)
                {
                    Fail("EditorBuildSettings has no enabled scenes.");
                    return false;
                }

                // The IPreprocessBuildWithReport safety net only fires inside BuildPlayer,
                // which is AFTER the explicit content build below — run the registration
                // sweep first so missed assets make it into the Addressables catalog.
                AddressablesAutoRegistrarBuildSync.ResyncAllRules();

                // The settings asset stores PreferencesValue (a machine-dependent editor
                // preference). Force off in-memory so content builds exactly once here
                // instead of a second time inside BuildPlayer. Never saved (-quit).
                AddressableAssetSettings aaSettings = AddressableAssetSettingsDefaultObject.Settings;
                if (aaSettings != null)
                {
                    aaSettings.BuildAddressablesWithPlayerBuild =
                        AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
                }

                Debug.Log($"[PlayerBuilder] Building Addressables content for {target}...");
                AddressableAssetSettings.BuildPlayerContent(
                    out AddressablesPlayerBuildResult contentResult);

                // The missing-settings case reports through result.Error, not an exception.
                if (!string.IsNullOrEmpty(contentResult.Error))
                {
                    Fail($"Addressables content build failed: {contentResult.Error}");
                    return false;
                }

                Debug.Log($"[PlayerBuilder] Building player to {locationPathName}...");
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = locationPathName,
                    target = target,
                    options = options,
                    extraScriptingDefines = extraDefines,
                });

                BuildSummary summary = report.summary;

                // With -logFile - this summary lands in the runner's log/run/<pid>.log,
                // the only progress surface the user sees while the button runs.
                Debug.Log(
                    $"[PlayerBuilder] result={summary.result} " +
                    $"size={summary.totalSize / (1024 * 1024)}MB " +
                    $"time={summary.totalTime} errors={summary.totalErrors} " +
                    $"warnings={summary.totalWarnings} output={summary.outputPath}");

                if (summary.result != BuildResult.Succeeded)
                {
                    Fail($"Player build {summary.result} with {summary.totalErrors} error(s).");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Fail($"{ex.Message}\n{ex.StackTrace}");
                return false;
            }
        }

        private static void Fail(string message)
        {
            Debug.LogError($"[PlayerBuilder] FAILED: {message}");
            EditorApplication.Exit(1);
        }
    }
}
