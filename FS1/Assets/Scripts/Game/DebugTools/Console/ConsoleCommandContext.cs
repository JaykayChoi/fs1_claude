using System;
using FS1.Network.Clients;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Per-execution call context handed to IConsoleCommand.ExecuteAsync.
    /// Built fresh on every console submit by ConsoleCommand (the
    /// MonoBehaviour), never DI-resolved — so it is free to hold delegates
    /// and the resolved IConsoleCommandRegistry without triggering VContainer
    /// circular-dependency rules.
    /// </summary>
    /// <remarks>
    /// Carrying <see cref="Registry"/> on the context is what breaks the
    /// otherwise-circular HelpCommand → IConsoleCommandRegistry →
    /// IEnumerable&lt;IConsoleCommand&gt; → HelpCommand cycle: HelpCommand
    /// is parameterless and reads the registry from ctx instead of from its
    /// own constructor. (Codex adversarial-review finding; plan changelog.)
    /// </remarks>
    public sealed class ConsoleCommandContext
    {
        public ILobbyClient LobbyClient { get; }
        public Action<string> Log { get; }
        public SceneScope CurrentScope { get; }
        public IConsoleCommandRegistry Registry { get; }

        public ConsoleCommandContext(
            ILobbyClient lobbyClient,
            Action<string> log,
            SceneScope currentScope,
            IConsoleCommandRegistry registry)
        {
            LobbyClient = lobbyClient;
            Log = log;
            CurrentScope = currentScope;
            Registry = registry;
        }
    }
}
#endif
