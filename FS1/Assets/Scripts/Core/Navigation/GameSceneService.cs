using UnityEngine.SceneManagement;

namespace FS1.Core.Navigation
{
    public sealed class GameSceneService : IGameSceneService
    {
        public const string LoginSceneName = "LoginScene";
        public const string HomesteadSceneName = "HomesteadScene";
        public const string OceanSceneName = "OceanScene";

        public void LoadLogin() => SceneManager.LoadScene(LoginSceneName);
        public void LoadHomestead() => SceneManager.LoadScene(HomesteadSceneName);
        public void LoadOcean() => SceneManager.LoadScene(OceanSceneName);
    }
}
