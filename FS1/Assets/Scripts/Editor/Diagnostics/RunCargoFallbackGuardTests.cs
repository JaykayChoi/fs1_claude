using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Anti-omission SOURCE-TEXT guard for the localbackend "single door" for Goods-material
    // consumption (US-007, plan Phase G). It SCANS the source of every
    // FS1/Assets/Scripts/Backend/Local/**/*.cs file and FAILS if any file OTHER THAN
    // LocalItemWorld.cs performs a LocalItemModel consume/probe member access — a `.SpendStack(` or
    // `.HasStack(` call (the field is conventionally named `itemModel` across every backend). After
    // US-006 routed all four+two item-consuming backends (Shipyard / Port / Cargo / Trade + Town /
    // User) through the named LocalItemWorld ops (ConsumeWithCargoFallback / ConsumeWithCargoFallbackBatch
    // / MoveWarehouseToCargo / SpendCurrency / CheckCost / HasCurrency), LocalItemWorld.cs is the ONLY
    // file that legitimately touches those primitives — the allowlist is that one file. A NEW
    // item-consuming site that reaches for LocalItemModel.SpendStack/HasStack directly (bypassing the
    // cargo-fallback door, the shipyard bug's root cause) trips this guard, forcing it back through the
    // single door.
    //
    // ★ HONEST RESIDUAL — a source-text guard is a TRIPWIRE, not a compiler wall. C# `internal` is
    //   assembly-wide (the asmdef split that would make LocalItemModel's consume/probe members truly
    //   internal-to-one-assembly was declined), so this cannot be compiler-enforced on the C# side. It
    //   is evadable by indirection (`var m = itemModel; m.SpendStack(...)`), reflection, or renaming the
    //   field — none of which this raw scan catches. Enforcement is HIGH, not guaranteed; the TRUE
    //   compiler wall exists ONLY on the go server (witem.consumeStackItemToDiff is unexported, so a
    //   surviving external caller fails `go build`). This guard raises the bar and documents intent; it
    //   does not seal the door.
    //
    // 실행: "FS1/Test/Run CargoFallback Guard Tests"
    public static class RunCargoFallbackGuardTests
    {
        // The ONE file allowed to touch LocalItemModel's consume/probe primitives — the single door.
        private const string AllowedFileName = "LocalItemWorld.cs";

        // Member-access of a LocalItemModel consume (SpendStack) or probe (HasStack) primitive:
        // a receiver dot, the member name, optional whitespace, an open paren. The definitions in
        // LocalItemModel.cs are `public ... SpendStack(` (NO receiver dot), so they do not match.
        private static readonly Regex ConsumeProbeAccess =
            new Regex(@"\.(SpendStack|HasStack)\s*\(", RegexOptions.Compiled);

        [MenuItem("FS1/Test/Run CargoFallback Guard Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== CargoFallback Guard 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("Backend/Local 소스에 LocalItemModel consume/probe(.SpendStack/.HasStack) 접근이 " +
                "LocalItemWorld.cs 外 없음 (single door)",
                TestNoDirectItemModelConsumeOutsideWorld, ref passed, ref failed);
            Run("스캔이 비어있지 않음 + 허용파일 LocalItemWorld.cs 은 실제로 토큰을 보유 (guard 유효성)",
                TestScanIsNonVacuous, ref passed, ref failed);

            Debug.Log($"=== CargoFallback Guard 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // The Backend/Local source tree (recursive). Application.dataPath is .../FS1/Assets.
        private static string BackendLocalDir()
        {
            return Path.Combine(Application.dataPath, "Scripts", "Backend", "Local");
        }

        private static List<string> BackendLocalCsFiles()
        {
            string dir = BackendLocalDir();
            if (!Directory.Exists(dir))
            {
                throw new Exception($"Backend/Local source dir not found: {dir}");
            }
            return new List<string>(Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories));
        }

        // Strips `//` line comments so a comment mentioning ".SpendStack(" cannot false-trip the guard
        // (a raw member access in compiled code is what we hunt). Block comments are not used in these
        // files; string literals never contain a ".SpendStack(" token, so line-stripping is sufficient.
        private static string StripLineComments(string source)
        {
            var sb = new System.Text.StringBuilder(source.Length);
            foreach (string line in source.Split('\n'))
            {
                int idx = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(idx >= 0 ? line.Substring(0, idx) : line);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static void TestNoDirectItemModelConsumeOutsideWorld()
        {
            var offenders = new List<string>();
            foreach (string path in BackendLocalCsFiles())
            {
                if (string.Equals(Path.GetFileName(path), AllowedFileName, StringComparison.Ordinal))
                {
                    continue;
                }
                string code = StripLineComments(File.ReadAllText(path));
                if (ConsumeProbeAccess.IsMatch(code))
                {
                    offenders.Add(Path.GetFileName(path));
                }
            }

            if (offenders.Count > 0)
            {
                throw new Exception(
                    "LocalItemModel consume/probe (.SpendStack/.HasStack) accessed OUTSIDE the single " +
                    "door (LocalItemWorld.cs) — route it through a named LocalItemWorld op " +
                    "(ConsumeWithCargoFallback / SpendCurrency / MoveWarehouseToCargo / CheckCost / " +
                    "HasCurrency) instead of touching LocalItemModel directly: " +
                    string.Join(", ", offenders));
            }
        }

        private static void TestScanIsNonVacuous()
        {
            List<string> files = BackendLocalCsFiles();
            if (files.Count == 0)
            {
                throw new Exception("no .cs files under Backend/Local — the guard would be vacuous");
            }

            // The allowlisted door MUST actually contain the token, else the scan/regex is broken and
            // the guard is silently passing on nothing.
            bool worldHasToken = false;
            foreach (string path in files)
            {
                if (!string.Equals(Path.GetFileName(path), AllowedFileName, StringComparison.Ordinal))
                {
                    continue;
                }
                if (ConsumeProbeAccess.IsMatch(StripLineComments(File.ReadAllText(path))))
                {
                    worldHasToken = true;
                }
            }
            if (!worldHasToken)
            {
                throw new Exception(
                    $"{AllowedFileName} does not contain a .SpendStack/.HasStack access — the scan " +
                    "regex is broken (would make this guard vacuous)");
            }
        }
    }
}
