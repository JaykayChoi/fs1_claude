using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using FS1.Game.DebugTools.Console.Commands;
using FS1.Game.World.Homestead;

namespace FS1.Editor
{
    /// <summary>
    /// FS1 > Test > Smoke QA * — play-mode QA drivers for the chimney smoke
    /// feature, firable via <c>unity-cli menu</c> (unity-cli exec stalls the
    /// connector, so every play-mode step here is a precompiled MenuItem).
    ///
    /// Flow: Play (Bootstrap) → "Dev Login" on LoginScene → wait for Homestead →
    /// "Smoke QA Spawn" → "Smoke QA Focus Camera" → unity-cli screenshot →
    /// "Smoke QA Report" for console-readable assertions.
    /// </summary>
    public static class SmokeQaMenu
    {
        // Must match SmokeQaCommand defaults — the focus/teleport target derives
        // from the same grid origin.
        private const int OriginX = 90;
        private const int OriginY = 52;

        [MenuItem("FS1/Test/Smoke QA Dev Login")]
        public static void DevLogin()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("[SmokeQaMenu] Enter Play mode first.");
                return;
            }
            var view = Object.FindAnyObjectByType<FS1.Views.Login.LoginView>();
            if (view == null)
            {
                Debug.LogWarning("[SmokeQaMenu] LoginView not found (not on LoginScene yet?).");
                return;
            }
            view.DevLoginForCliTest("testdev", "testpw");
            Debug.Log("[SmokeQaMenu] Dev login fired (testdev).");
        }

        [MenuItem("FS1/Test/Smoke QA Spawn")]
        public static void SpawnSmokeQaGrid()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("[SmokeQaMenu] Enter Play mode in HomesteadScene first.");
                return;
            }
            Debug.Log("[SmokeQaMenu] " + SmokeQaCommand.SpawnGrid(OriginX, OriginY));
        }

        // Targeted verify set on FREE owned-area cells (clouded cells hide
        // facilities entirely — the cloud occludes GameplayYSort there): the three
        // facilities whose alignment was ambiguous in the crowded pass, plus the
        // mixed N-S occlusion pair (low-chimney Weaving north, Mill south).
        [MenuItem("FS1/Test/Smoke QA Spawn Verify Set")]
        public static void SpawnVerifySet()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }
            var spawner = Object.FindAnyObjectByType<FS1.Game.World.Homestead.FacilitySpawner>();
            if (spawner == null)
            {
                Debug.LogWarning("[SmokeQaMenu] FacilitySpawner not found.");
                return;
            }
            SpawnBySprite(spawner, "Facility_WeavingWorkshop", 990100, 90, 50);
            SpawnBySprite(spawner, "Facility_GlassWorkshop", 990101, 95, 50);
            SpawnBySprite(spawner, "Facility_FiberWorkshop", 990102, 106, 61);
            // Occlusion gate pair: Weaving (north) + Mill one SW-diagonal cell (south).
            SpawnBySprite(spawner, "Facility_WeavingWorkshop", 990103, 107, 66);
            SpawnBySprite(spawner, "Facility_Mill", 990104, 106, 65);
            Debug.Log("[SmokeQaMenu] Verify set spawned (3 singles + occlusion pair).");
        }

        [MenuItem("FS1/Test/Smoke QA Lock Camera Verify A")]
        public static void LockCameraVerifyA()
        {
            LockCameraAt(93, 52); // frames Weaving(90,50) + Glass(95,50)
        }

        [MenuItem("FS1/Test/Smoke QA Lock Camera Verify B")]
        public static void LockCameraVerifyB()
        {
            LockCameraAt(107, 64); // frames Fiber(106,61) + pair (107,66)/(106,65)
        }

        private static void SpawnBySprite(
            FS1.Game.World.Homestead.FacilitySpawner spawner, string spriteKey,
            ulong fakeId, int x, int y)
        {
            foreach (FS1.Cms.CmsFacilityRow row in FS1.Cms.CmsManager.GetAllFacilityRows())
            {
                if (row.Sprite == spriteKey)
                {
                    spawner.SpawnInventoryFacility(
                        new FS1.Cms.FacilityId(fakeId), new FS1.Cms.FacilityNo(row.No), x, y);
                    return;
                }
            }
            Debug.LogWarning($"[SmokeQaMenu] sprite not found: {spriteKey}");
        }

        // Teleports the player (camera follows) to the center of the QA grid so a
        // game-view screenshot frames the spawned facilities.
        [MenuItem("FS1/Test/Smoke QA Focus Camera")]
        public static void FocusCamera()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("[SmokeQaMenu] Enter Play mode in HomesteadScene first.");
                return;
            }
            var grid = Object.FindAnyObjectByType<Grid>();
            var player = GameObject.Find("Mari");
            if (grid == null || player == null)
            {
                Debug.LogWarning($"[SmokeQaMenu] grid={(grid != null)} player={(player != null)} — HomesteadScene only.");
                return;
            }
            // Grid spans (OriginX..+25, OriginY..+15); center cell ≈ (+12, +7).
            Vector3 center = grid.CellToWorld(new Vector3Int(OriginX + 12, OriginY + 7, 0));
            player.transform.position = center;
            Debug.Log($"[SmokeQaMenu] Player teleported to {center} (cell {OriginX + 12},{OriginY + 7}).");
        }

        // Console-readable assertions: scene, smoke child count, per-facility smoke
        // local offsets, screen positions (for exact screenshot crops), SortingGroup
        // presence, alpha, and parent flip. ONE Debug.Log PER SMOKE — the unity-cli
        // console tool surfaces only the first line of a multiline log entry.
        [MenuItem("FS1/Test/Smoke QA Report")]
        public static void Report()
        {
            var smokes = Object.FindObjectsByType<FacilitySmoke>(FindObjectsSortMode.None);
            Debug.Log($"[SmokeQaReport] scene={SceneManager.GetActiveScene().name} smokeCount={smokes.Length}");
            Camera cam = Camera.main;
            foreach (FacilitySmoke smoke in smokes)
            {
                Transform parent = smoke.transform.parent;
                string parentName = parent != null ? parent.name : "<no-parent>";
                bool hasGroup = parent != null
                    && parent.GetComponent<UnityEngine.Rendering.SortingGroup>() != null;
                var sr = smoke.GetComponent<SpriteRenderer>();
                bool flipped = parent != null && parent.GetComponent<SpriteRenderer>() != null
                    && parent.GetComponent<SpriteRenderer>().flipX;
                Vector3 world = smoke.transform.position;
                Debug.Log(
                    $"[SmokeQaSmoke] {parentName}|local={smoke.transform.localPosition.x:F3},{smoke.transform.localPosition.y:F3}" +
                    $"|world={world.x:F3},{world.y:F3}|group={hasGroup}" +
                    $"|alpha={(sr != null ? sr.color.a : -1f):F2}|flip={flipped}");
            }
            if (cam != null)
            {
                Debug.Log(
                    $"[SmokeQaCam] pos={cam.transform.position.x:F3},{cam.transform.position.y:F3}" +
                    $"|ortho={cam.orthographicSize:F2}|screen={Screen.width}x{Screen.height}");
            }
        }

        // Pins the camera at an exact world position (disables CameraFollow) so a
        // 1920x1080 screenshot maps world→pixel deterministically:
        // px/unit = 1080 / (2*orthoSize). Pass-driven QA needs this because
        // WorldToScreenPoint reports editor game-view pixels, not screenshot pixels.
        [MenuItem("FS1/Test/Smoke QA Lock Camera Grid")]
        public static void LockCameraGrid()
        {
            LockCameraAt(OriginX + 12, OriginY + 7);
        }

        [MenuItem("FS1/Test/Smoke QA Lock Camera Pair")]
        public static void LockCameraPair()
        {
            LockCameraAt(OriginX - 7, OriginY + 2);
        }

        private static void LockCameraAt(int cellX, int cellY)
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }
            Camera cam = Camera.main;
            var grid = Object.FindAnyObjectByType<Grid>();
            if (cam == null || grid == null)
            {
                Debug.LogWarning("[SmokeQaMenu] camera or grid missing.");
                return;
            }
            var follow = cam.GetComponent<FS1.Game.Camera.CameraFollow>();
            if (follow != null)
            {
                follow.enabled = false;
            }
            Vector3 target = grid.CellToWorld(new Vector3Int(cellX, cellY, 0));
            cam.transform.position = new Vector3(target.x, target.y, cam.transform.position.z);
            Debug.Log(
                $"[SmokeQaCamLock] pos={target.x:F3},{target.y:F3}|ortho={cam.orthographicSize:F2}");
        }

        // ── Edit-mode QA drivers (AC4 live rotation, AC6 dim/restore) ──────────
        // Enter/Rotate/Back/OK reproduce the REAL user flow: Enter goes through
        // IFacilityEditService (same as long-press), Rotate/Back/OK invoke the
        // controller's own private button handlers via reflection so the QA
        // exercises the production code paths, not lookalike logic.

        [MenuItem("FS1/Test/Smoke QA Edit Enter")]
        public static void EditEnter()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }
            var scope = Object.FindAnyObjectByType<FS1.Core.DI.ProjectLifetimeScope>();
            if (scope == null)
            {
                Debug.LogWarning("[SmokeQaMenu] ProjectLifetimeScope not found.");
                return;
            }
            var store = VContainer.IObjectResolverExtensions
                .Resolve<FS1.Models.IFacilityStore>(scope.Container);
            var editService = VContainer.IObjectResolverExtensions
                .Resolve<FS1.Models.Application.IFacilityEditService>(scope.Container);
            foreach (var f in store.Facilities)
            {
                if (f.State < FS1.Cms.EFacilityState.Placed)
                {
                    continue;
                }
                FS1.Cms.CmsFacilityRow row = FS1.Cms.CmsManager.GetFacility(f.No);
                if (row == null
                    || (row.ConstructCategory != FS1.Cms.EConstructCategory.SecondarySite
                        && row.ConstructCategory != FS1.Cms.EConstructCategory.TertiarySite))
                {
                    continue;
                }
                editService.Enter(f.Id);
                Debug.Log($"[SmokeQaMenu] Edit entered: {row.Sprite} id={f.Id.Value} direction={f.Direction}");
                return;
            }
            Debug.LogWarning("[SmokeQaMenu] No placed Secondary/Tertiary facility in store.");
        }

        [MenuItem("FS1/Test/Smoke QA Edit Rotate")]
        public static void EditRotate()
        {
            InvokeEditControllerHandler("HandleRotationClicked");
        }

        [MenuItem("FS1/Test/Smoke QA Edit Back")]
        public static void EditBack()
        {
            InvokeEditControllerHandler("HandleBackClicked");
        }

        [MenuItem("FS1/Test/Smoke QA Edit OK")]
        public static void EditOk()
        {
            InvokeEditControllerHandler("HandleOkClickedAsync");
        }

        private static void InvokeEditControllerHandler(string methodName)
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }
            var controller = Object.FindAnyObjectByType<FacilityEditController>();
            if (controller == null)
            {
                Debug.LogWarning("[SmokeQaMenu] FacilityEditController not found.");
                return;
            }
            var method = typeof(FacilityEditController).GetMethod(
                methodName,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (method == null)
            {
                Debug.LogWarning($"[SmokeQaMenu] {methodName} not found on FacilityEditController.");
                return;
            }
            object result = method.Invoke(controller, null);
            // Async handlers return UniTask — fire and forget; outcome is read from
            // the console / a follow-up Report call.
            if (result is Cysharp.Threading.Tasks.UniTask task)
            {
                Cysharp.Threading.Tasks.UniTaskExtensions.Forget(task);
            }
            Debug.Log($"[SmokeQaMenu] Invoked {methodName}.");
        }
    }
}
