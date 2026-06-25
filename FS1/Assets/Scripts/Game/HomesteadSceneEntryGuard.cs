#if FS1_INCLUDE_LOCALBACKEND
using VContainer;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using UnityEngine;

namespace FS1.Game
{
    // Localbackend scene-entry guard: prevents entering gameplay in Steam (localbackend) mode
    // without a loaded save. Placed in HomesteadScene and registered via
    // RegisterComponentInHierarchy (gated FS1_INCLUDE_LOCALBACKEND). On Start, if
    // BuildMode.Steam and no active save context is set (LocalSaveBackend sets it
    // after a successful Create/Load), it returns to LoginScene. No-op in
    // Dev/Release, where the server session governs access. This BuildMode.Steam
    // branch is a SANCTIONED client mode-branch (session/save lifecycle guard) — see
    // .claude/rules/STEAM_BUILD_MODE.md § Client mode-agnosticism.
    public sealed class HomesteadSceneEntryGuard : MonoBehaviour
    {
        private IReadOnlyBuildModeState buildModeState;
        private IGameSceneService gameScene;
        private IReadOnlyActiveSaveContext activeSaveContext;

        [Inject]
        public void Construct(
            IReadOnlyBuildModeState buildModeState,
            IGameSceneService gameScene,
            IReadOnlyActiveSaveContext activeSaveContext)
        {
            this.buildModeState = buildModeState;
            this.gameScene = gameScene;
            this.activeSaveContext = activeSaveContext;
        }

        private void Start()
        {
            if (buildModeState.Current == BuildMode.Steam && !activeSaveContext.HasActiveContext)
            {
                Debug.LogError("[HomesteadSceneEntryGuard] Active save context missing in Steam mode; returning to LoginScene.");
                gameScene.LoadLogin();
                return;
            }
            // Dev/Release mode: server session governs access; no-op.
        }
    }
}
#endif
