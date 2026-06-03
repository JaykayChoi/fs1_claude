using FS1.Game.Ocean;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public sealed class OceanLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<OceanSceneManager>();

            // ConsoleCommand was previously RegisterComponentInHierarchy'd here;
            // it has been elevated to a Persistent HUD prefab owned by
            // ProjectLifetimeScope (RegisterDebugConsole) so the debug console
            // works in every scene including Login / Bootstrap. Do not re-register
            // in scene scopes — that would double-instantiate.

            // Register the Ocean readiness pending token in the SYNCHRONOUS build-callback
            // window (mirrors HomesteadLifetimeScope:81-96, which exists precisely so
            // "registration is synchronous, not a frame later"). The callback runs AFTER
            // VContainer injection (so OceanSceneManager.gate is non-null) and BEFORE the
            // coordinator's additive LoadSceneAsync await returns — so the token exists
            // before GameSceneService awaits the gate.
            //
            // This MUST NOT be done in OceanSceneManager.Awake: the manager is
            // [DefaultExecutionOrder(-100)], so its Awake runs BEFORE this scope's
            // Awake/Build/[Inject] Construct → gate would still be null in Awake →
            // RegisterPending no-ops → the empty gate completes immediately → silent
            // pop-in on EVERY Ocean entry. The build-callback site avoids that.
            builder.RegisterBuildCallback(resolver =>
            {
                resolver.Resolve<OceanSceneManager>().BeginReadiness();
            });
        }
    }
}
