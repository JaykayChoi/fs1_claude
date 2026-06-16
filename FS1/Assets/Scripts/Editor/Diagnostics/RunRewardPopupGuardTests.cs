using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FS1.Network;
using FS1.Network.L2C;
using FS1.Views.Reward;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Anti-omission guard for the reward-popup wiring (plan Phase D step 16). Reflects over
    // EVERY L2C response (IL2cPacket) that carries an `ItemDiff` field and asserts each is
    // classified in exactly one of RewardPopupClassification's two sets:
    //   - ShowsRewardPopup : the grant is shown in the 보상 획득 popup.
    //   - NotRewarding     : the diff is a cost / non-celebratory delta, opens nothing.
    //
    // RewardPopupClassification is the SINGLE source of truth (the docs maintained-list points
    // to it), so this test and the list can never drift. A NEW L2C response that adds an
    // ItemDiff field but is not classified fails this test — forcing a deliberate "does this
    // grant warrant the reward popup?" decision instead of silently skipping a future endpoint.
    //
    // It also catches the reverse rot: a classified type that no longer has an ItemDiff field
    // (or both sets claiming the same type) fails too, so removing a field forces a list edit.
    //
    // 실행: "FS1/Test/Run RewardPopup Guard Tests"
    public static class RunRewardPopupGuardTests
    {
        [MenuItem("FS1/Test/Run RewardPopup Guard Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== RewardPopup Guard 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("모든 ItemDiff 보유 L2C 응답이 정확히 한 분류 집합에 속함",
                TestEveryItemDiffResponseClassified, ref passed, ref failed);
            Run("두 분류 집합이 서로소 (한 타입이 양쪽에 동시 존재 금지)",
                TestSetsAreDisjoint, ref passed, ref failed);
            Run("분류된 모든 타입이 실제로 ItemDiff 필드를 가진 IL2cPacket 임 (stale 항목 방지)",
                TestClassifiedTypesStillHaveItemDiff, ref passed, ref failed);

            Debug.Log($"=== RewardPopup Guard 테스트 완료: {passed} passed, {failed} failed ===");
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

        // Every IL2cPacket type in the L2C assembly that exposes a public `ItemDiff` property
        // of type List<Item> (the generated shape). This is the authoritative enumeration the
        // classification sets are checked against.
        private static List<Type> ItemDiffBearingResponses()
        {
            Assembly asm = typeof(IL2cPacket).Assembly;
            var result = new List<Type>();
            foreach (Type t in asm.GetTypes())
            {
                if (!t.IsClass || t.IsAbstract)
                {
                    continue;
                }
                if (!typeof(IL2cPacket).IsAssignableFrom(t))
                {
                    continue;
                }
                if (HasItemDiffField(t))
                {
                    result.Add(t);
                }
            }
            return result;
        }

        // A response "has an ItemDiff field" iff it exposes a public instance property named
        // exactly "ItemDiff" whose type is List<Item> — the same shape NetworkClientBase's
        // ItemDiff dispatch keys on. ItemStatus (post-state) is intentionally NOT matched.
        private static bool HasItemDiffField(Type t)
        {
            PropertyInfo prop = t.GetProperty("ItemDiff", BindingFlags.Public | BindingFlags.Instance);
            return prop != null && prop.PropertyType == typeof(List<Item>);
        }

        private static void TestEveryItemDiffResponseClassified()
        {
            List<Type> bearers = ItemDiffBearingResponses();
            if (bearers.Count == 0)
            {
                throw new Exception(
                    "no ItemDiff-bearing L2C responses found by reflection — the enumeration is " +
                    "broken (wrong assembly / property shape), which would make this guard vacuous");
            }

            var unclassified = new List<string>();
            foreach (Type t in bearers)
            {
                bool inShows = RewardPopupClassification.ShowsRewardPopup.Contains(t);
                bool inNot = RewardPopupClassification.NotRewarding.Contains(t);
                if (!inShows && !inNot)
                {
                    unclassified.Add(t.Name);
                }
            }

            if (unclassified.Count > 0)
            {
                throw new Exception(
                    "L2C response(s) carry an ItemDiff field but are NOT classified in " +
                    "RewardPopupClassification — add each to ShowsRewardPopup (it should open the " +
                    "reward popup) or NotRewarding (the diff is a cost / non-grant): " +
                    string.Join(", ", unclassified));
            }
        }

        private static void TestSetsAreDisjoint()
        {
            IEnumerable<Type> both = RewardPopupClassification.ShowsRewardPopup
                .Intersect(RewardPopupClassification.NotRewarding);
            var dup = both.Select(t => t.Name).ToList();
            if (dup.Count > 0)
            {
                throw new Exception(
                    "type(s) classified in BOTH ShowsRewardPopup and NotRewarding (must be exactly " +
                    "one): " + string.Join(", ", dup));
            }
        }

        private static void TestClassifiedTypesStillHaveItemDiff()
        {
            var stale = new List<string>();
            foreach (Type t in RewardPopupClassification.ShowsRewardPopup
                .Concat(RewardPopupClassification.NotRewarding))
            {
                if (!typeof(IL2cPacket).IsAssignableFrom(t) || !HasItemDiffField(t))
                {
                    stale.Add(t.Name);
                }
            }
            if (stale.Count > 0)
            {
                throw new Exception(
                    "classified type(s) no longer implement IL2cPacket with an ItemDiff field — " +
                    "remove the stale entry from RewardPopupClassification: " +
                    string.Join(", ", stale));
            }
        }
    }
}
