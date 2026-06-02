using Cysharp.Threading.Tasks;

namespace FS1.Core.Navigation
{
    public interface IGameSceneService
    {
        void LoadLogin();
        void LoadHomestead();
        void LoadOcean();

        // Gated login→Homestead transition: additive-load HomesteadScene behind the
        // still-visible LoginScene cover, await the scene-readiness gate (all async
        // visual loaders report done), then activate Homestead + unload LoginScene so
        // the reveal is pop-in-free. Takes NO caller token — the coordinator owns its
        // own per-attempt CancellationTokenSource (a caller UI-destroy token firing on
        // LoginScene unload would otherwise skip the input-block clear → soft-lock).
        // Used ONLY by LoginViewModel; the 4 non-login callers keep sync LoadHomestead().
        UniTask LoadHomesteadAsync();
    }
}
