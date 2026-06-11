using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Game.World.Homestead;
using UnityEngine;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Commands
{
    /// <summary>
    /// <c>smokeqa [x] [y]</c> — visual QA harness for the chimney smoke feature.
    /// Spawns every SecondarySite/TertiarySite facility in a spaced grid through the
    /// public <see cref="FacilitySpawner.SpawnInventoryFacility"/> path (renders
    /// immediately; no backend, store, or DB involved), flips every third one to
    /// direction 1 to verify the mirrored anchor, and adds one deliberate
    /// north-south overlapping pair for the SortingGroup occlusion gate (the
    /// southern building must cover the northern building's smoke).
    ///
    /// Spawned objects are plain scene visuals under fake FacilityIds — they cannot
    /// enter edit mode (EnterEditMode requires a store-backed facility) and vanish
    /// on scene reload, which is also how the harness is "cleared".
    /// Auto-registered by the reflection scan in ProjectLifetimeScope.RegisterDebugConsole.
    /// </summary>
    public sealed class SmokeQaCommand : IConsoleCommand
    {
        private static readonly IReadOnlyList<string> NoAliases = new string[0];

        // Default grid origin: the initial owned area (x 90~109, y 50~69) so the
        // spawns land where the camera/player already is.
        private const int DefaultOriginX = 90;
        private const int DefaultOriginY = 52;
        private const int Columns = 6;
        private const int SpacingCells = 5;

        // Fake-id range far above anything a real save produces, so the harness
        // never collides with store-backed facilityObjects entries.
        private const ulong FakeIdBase = 990000UL;

        public string Name => "smokeqa";
        public IReadOnlyList<string> Aliases => NoAliases;
        public string Usage => "smokeqa [x] [y]";
        public string Description =>
            "Spawn all SecondarySite/TertiarySite facilities (smoke QA grid + flip + N-S occlusion pair)";
        public SceneScope Scope => SceneScope.Homestead;

        public UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx)
        {
            int originX = DefaultOriginX;
            int originY = DefaultOriginY;
            if (args.Length >= 3
                && int.TryParse(args[1], out int parsedX)
                && int.TryParse(args[2], out int parsedY))
            {
                originX = parsedX;
                originY = parsedY;
            }

            ctx.Log(SpawnGrid(originX, originY));
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// The actual harness, callable from both the console command and the
        /// FS1/Test editor menu (SmokeQaMenu) so play-mode QA can be driven via
        /// unity-cli menu without console UI input. Returns a one-line summary.
        /// </summary>
        public static string SpawnGrid(int originX, int originY)
        {
            FacilitySpawner spawner = UnityObject.FindAnyObjectByType<FacilitySpawner>();
            if (spawner == null)
            {
                return "smokeqa: FacilitySpawner not found (are you in HomesteadScene?).";
            }

            var rows = new List<CmsFacilityRow>();
            if (CmsEx.FacilitiesByCategory.TryGetValue(
                    EConstructCategory.SecondarySite, out List<CmsFacilityRow> secondary))
            {
                rows.AddRange(secondary);
            }
            if (CmsEx.FacilitiesByCategory.TryGetValue(
                    EConstructCategory.TertiarySite, out List<CmsFacilityRow> tertiary))
            {
                rows.AddRange(tertiary);
            }
            if (rows.Count == 0)
            {
                return "smokeqa: no SecondarySite/TertiarySite facility rows in CMS.";
            }

            ulong fakeId = FakeIdBase;
            int spawnedCount = 0;
            int flippedCount = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                int gridX = originX + (i % Columns) * SpacingCells;
                int gridY = originY + (i / Columns) * SpacingCells;
                GameObject go = spawner.SpawnInventoryFacility(
                    new FacilityId(fakeId++), new FacilityNo(rows[i].No), gridX, gridY);
                if (go == null)
                {
                    Debug.LogWarning($"smokeqa: spawn failed for {rows[i].Sprite} at ({gridX},{gridY}).");
                    continue;
                }
                spawnedCount++;

                // Smoke is production-gated in the live path (born inactive; only a
                // producing facility shows it), but this harness exists to eyeball
                // smoke anchors/occlusion — force every spawn into the producing
                // look (smoke on + production_idle animator state where present).
                ForceProducingLook(go);

                // Every third facility spawns mirrored: SpawnInventoryFacility has no
                // direction parameter, so apply the same runtime flip the live path
                // uses (root flipX + smoke re-anchor).
                if (i % 3 == 2)
                {
                    ApplyFlip(go);
                    flippedCount++;
                }
            }

            // SortingGroup occlusion gate: TWO DIFFERENT facilities one cell apart on
            // the SW diagonal. North = WeavingWorkshop (the lowest chimney anchor,
            // 1.75u) so the southern Mill's 3u-tall sprite (pivot 0.5u closer to the
            // camera) reaches ~2.5u above the northern pivot and MUST cover the
            // northern smoke's base. Different art keeps the overlap legible —
            // an identical-sprite pair is visually unadjudicable.
            CmsFacilityRow northRow = FindBySprite(rows, "Facility_WeavingWorkshop") ?? rows[0];
            CmsFacilityRow southRow = FindBySprite(rows, "Facility_Mill") ?? rows[rows.Count - 1];
            int pairNorthX = originX - 7;
            int pairNorthY = originY + 2;
            ForceProducingLook(spawner.SpawnInventoryFacility(
                new FacilityId(fakeId++), new FacilityNo(northRow.No), pairNorthX, pairNorthY));
            ForceProducingLook(spawner.SpawnInventoryFacility(
                new FacilityId(fakeId), new FacilityNo(southRow.No), pairNorthX - 1, pairNorthY - 1));

            return $"smokeqa: spawned {spawnedCount}/{rows.Count} facilities at ({originX},{originY}), " +
                $"{flippedCount} flipped, occlusion pair (N:{northRow.Sprite} S:{southRow.Sprite}) " +
                $"at ({pairNorthX},{pairNorthY}). Reload the scene to clear.";
        }

        private static CmsFacilityRow FindBySprite(List<CmsFacilityRow> rows, string spriteKey)
        {
            foreach (CmsFacilityRow row in rows)
            {
                if (row.Sprite == spriteKey)
                {
                    return row;
                }
            }
            return null;
        }

        // Flips the harness spawn into the producing look through the same
        // component the live refresh drives (FacilityProductionVisual), so the QA
        // grid exercises the real activation path: smoke child on + the
        // production_idle animator state on two-state facilities (CharcoalKiln).
        // Fake-id spawns have no store entry, so nothing ever refreshes them back.
        private static void ForceProducingLook(GameObject facilityGo)
        {
            if (facilityGo == null)
            {
                return;
            }
            var visual = facilityGo.GetComponent<FacilityProductionVisual>();
            if (visual != null)
            {
                visual.SetProducing(true);
            }
        }

        private static void ApplyFlip(GameObject facilityGo)
        {
            var sr = facilityGo.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.flipX = true;
            }
            var smoke = facilityGo.GetComponentInChildren<FacilitySmoke>();
            if (smoke != null)
            {
                smoke.ApplyDirection(1);
            }
        }
    }
}
#endif
