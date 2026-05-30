#if FS1_INCLUDE_LOCALBACKEND
using VContainer;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using UnityEngine;

namespace FS1.Game
{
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
