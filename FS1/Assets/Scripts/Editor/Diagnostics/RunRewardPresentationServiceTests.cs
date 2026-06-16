using System;
using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using FS1.Factories;
using FS1.Models.Application;
using FS1.Network;
using FS1.Views.Reward;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Contract guard for RewardPresentationService.ShowFromDiff — the single entry point that
    // maps a SERVER-granted ItemDiff (List<co.Item>) to reward-popup RewardEntry rows and opens
    // the popup. The standing rule (NETWORK_FRAMEWORK.md) is that the reward popup ALWAYS renders
    // the authoritative server grant, never a CMS quest-reward row; these tests pin that:
    //
    //   - a non-empty diff (positive Amount) → opens the popup with one entry PER granted row,
    //     each mapped from the SERVER row's No (→ CMS Image/Name/Grade) + the server Amount, and
    //     ShowFromDiff returns true.
    //   - a null / all-non-positive / unknown-CMS diff → opens nothing and returns false (so the
    //     caller releases the reward-presentation latch instead of stranding it).
    //
    // Seam: RewardPopupFactory.Open is virtual ONLY so CapturingRewardPopupFactory can record the
    // entries WITHOUT instantiating the real prefab (which needs an IObjectResolver + a live
    // UIDocument). Runtime behavior is unchanged — no production code overrides Open. The service
    // is otherwise exercised for real over the real CmsProvider + real CMS data (editor-path
    // init, like RunDialogueServiceTests), so the No→CMS resolution is the real one.
    //
    // Run: menu "FS1/Test/Run RewardPresentationService Tests" or
    //   unity-cli menu "FS1/Test/Run RewardPresentationService Tests" --ignore-version-mismatch
    public static class RunRewardPresentationServiceTests
    {
        private const string ResultKey = "FS1.Test.RunRewardPresentationServiceTests.Result";

        // Records the entries RewardPresentationService opens the popup with, instead of
        // instantiating the real RewardPopupView prefab. resolver/prefab are null — Open is
        // overridden so the base (prefab-instantiating) path never runs.
        private sealed class CapturingRewardPopupFactory : RewardPopupFactory
        {
            public int OpenCount;
            public IReadOnlyList<RewardEntry> LastEntries;

            public CapturingRewardPopupFactory()
                : base(null, null)
            {
            }

            public override void Open(IReadOnlyList<RewardEntry> entries)
            {
                OpenCount++;
                LastEntries = entries;
            }
        }

        // A server-granted item row: No + positive Amount. Mirrors what RewardMainQuestAsync /
        // harvest-all attach as resp.Data.ItemDiff.
        private static Item MkItem(int no, long amount)
        {
            return new Item
            {
                No = new ItemNo(no),
                Amount = new I64Id(amount),
            };
        }

        [MenuItem("FS1/Test/Run RewardPresentationService Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== RewardPresentationService 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Editor-path CMS init (sync, AssetDatabase-backed) so GetItem resolves real rows.
            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
            }

            Run("non-empty diff: opens popup with one mapped entry, returns true",
                TestNonEmptyOpensWithMappedEntry, ref passed, ref failed);
            Run("maps from SERVER ItemDiff (No/Amount → CMS Image/Name/Grade), not CMS quest rows",
                TestMapsFromServerDiffAgainstCms, ref passed, ref failed);
            Run("multiple positive rows: one entry each, order preserved",
                TestMultiplePositiveRows, ref passed, ref failed);
            Run("null diff: opens nothing, returns false",
                TestNullDiffOpensNothing, ref passed, ref failed);
            Run("all-non-positive diff (0 / negative Amount): opens nothing, returns false",
                TestNonPositiveOpensNothing, ref passed, ref failed);
            Run("unknown-CMS row is skipped; popup not opened for a diff with no resolvable rows",
                TestUnknownCmsRowSkipped, ref passed, ref failed);

            Debug.Log($"=== RewardPresentationService 테스트 완료: {passed} passed, {failed} failed ===");
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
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

        // Fresh service + capturing factory per test over the real CmsProvider.
        private static RewardPresentationService NewService(out CapturingRewardPopupFactory factory)
        {
            factory = new CapturingRewardPopupFactory();
            return new RewardPresentationService(new CmsProvider(), factory);
        }

        // Pick a real CMS item No so GetItem resolves to a real row (the mapping under test).
        // No==0 is the rowless sentinel (CmsItemRow.IsInvalid), so skip it.
        private static int FirstRealItemNo()
        {
            CmsItemRow row = CmsManager.GetAllItemRows().FirstOrDefault(r => r != null && r.No != 0);
            if (row == null)
            {
                throw new Exception("CMS has no item rows — cannot exercise the diff→entry mapping.");
            }
            return row.No;
        }

        private static void TestNonEmptyOpensWithMappedEntry()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);
            int no = FirstRealItemNo();

            bool opened = svc.ShowFromDiff(new List<Item> { MkItem(no, 7) });

            if (!opened)
            {
                throw new Exception("non-empty positive diff should return true");
            }
            if (factory.OpenCount != 1)
            {
                throw new Exception($"popup should open exactly once, got {factory.OpenCount}");
            }
            if (factory.LastEntries == null || factory.LastEntries.Count != 1)
            {
                throw new Exception(
                    $"expected 1 reward entry, got {factory.LastEntries?.Count.ToString() ?? "null"}");
            }
            if (factory.LastEntries[0].Amount != 7)
            {
                throw new Exception($"entry Amount mismatch: {factory.LastEntries[0].Amount}");
            }
        }

        private static void TestMapsFromServerDiffAgainstCms()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);
            int no = FirstRealItemNo();
            CmsItemRow row = CmsManager.GetItem(no);

            // The SERVER decides the amount (42 here); the icon/name/grade come from the CMS row
            // the server No resolves to — NOT from any CMS quest-reward table.
            svc.ShowFromDiff(new List<Item> { MkItem(no, 42) });

            RewardEntry e = factory.LastEntries[0];
            if (e.Amount != 42)
            {
                throw new Exception($"Amount must come from the server diff (42), got {e.Amount}");
            }
            if (e.IconAddress != row.Image)
            {
                throw new Exception($"IconAddress must map from CMS row.Image: '{e.IconAddress}' vs '{row.Image}'");
            }
            if (e.Name != row.Name)
            {
                throw new Exception($"Name must map from CMS row.Name: '{e.Name}' vs '{row.Name}'");
            }
            if (e.Grade != row.ItemGrade)
            {
                throw new Exception($"Grade must map from CMS row.ItemGrade: {e.Grade} vs {row.ItemGrade}");
            }
        }

        private static void TestMultiplePositiveRows()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);
            List<CmsItemRow> rows = CmsManager.GetAllItemRows()
                .Where(r => r != null && r.No != 0)
                .Take(3)
                .ToList();
            if (rows.Count < 2)
            {
                // Need at least two distinct rows to assert ordering/count; skip cleanly.
                Debug.Log("  (skipped multi-row assertion: fewer than 2 CMS item rows)");
                return;
            }

            var diff = new List<Item>();
            foreach (CmsItemRow r in rows)
            {
                diff.Add(MkItem(r.No, 1));
            }

            bool opened = svc.ShowFromDiff(diff);

            if (!opened || factory.OpenCount != 1)
            {
                throw new Exception("multi-row positive diff should open the popup once");
            }
            if (factory.LastEntries.Count != rows.Count)
            {
                throw new Exception(
                    $"entry count must equal granted-row count: {factory.LastEntries.Count} vs {rows.Count}");
            }
            for (int i = 0; i < rows.Count; i++)
            {
                if (factory.LastEntries[i].Name != rows[i].Name)
                {
                    throw new Exception($"row {i} order/name mismatch: '{factory.LastEntries[i].Name}'");
                }
            }
        }

        private static void TestNullDiffOpensNothing()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);

            bool opened = svc.ShowFromDiff(null);

            if (opened)
            {
                throw new Exception("null diff should return false");
            }
            if (factory.OpenCount != 0)
            {
                throw new Exception("null diff must not open the popup");
            }
        }

        private static void TestNonPositiveOpensNothing()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);
            int no = FirstRealItemNo();

            // Zero and negative rows are skipped — a reward popup only celebrates positive
            // grants. (Item.Amount is a non-nullable I64Id, so a "null amount" row is not
            // representable; the service's defensive null check is dead for this DTO shape.)
            var diff = new List<Item>
            {
                MkItem(no, 0),
                MkItem(no, -5),
            };

            bool opened = svc.ShowFromDiff(diff);

            if (opened)
            {
                throw new Exception("all-non-positive diff should return false");
            }
            if (factory.OpenCount != 0)
            {
                throw new Exception("all-non-positive diff must not open the popup");
            }
        }

        private static void TestUnknownCmsRowSkipped()
        {
            RewardPresentationService svc = NewService(out CapturingRewardPopupFactory factory);

            // Find a No that is NOT a real CMS item so GetItem returns null → the row is skipped.
            int unknown = 1;
            while (CmsManager.ContainsItem(unknown))
            {
                unknown++;
            }

            bool opened = svc.ShowFromDiff(new List<Item> { MkItem(unknown, 99) });

            if (opened)
            {
                throw new Exception("a diff whose only row has no CMS item should return false");
            }
            if (factory.OpenCount != 0)
            {
                throw new Exception("unknown-CMS-only diff must not open the popup");
            }
        }
    }
}
