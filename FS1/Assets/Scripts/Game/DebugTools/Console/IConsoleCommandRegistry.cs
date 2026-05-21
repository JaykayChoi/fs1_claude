using System.Collections.Generic;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Lookup + dispatch surface for IConsoleCommand instances.
    /// </summary>
    public interface IConsoleCommandRegistry
    {
        /// <summary>
        /// All commands whose Scope bitmask includes the supplied single-flag
        /// current scope. Caller must pass a single SceneScope flag (Homestead
        /// / Ocean / Login / Bootstrap) — never Any (see SceneScope XML doc).
        /// </summary>
        IEnumerable<IConsoleCommand> AvailableIn(SceneScope currentScope);

        /// <summary>
        /// Look up the command by name (case-insensitive) or alias and execute
        /// it. Returns true when a command was found and executed; false
        /// synchronously when no command matched the input — the caller may
        /// then run any fallback (e.g. legacy switch during migration) without
        /// risking a double-fire on the matched UniTask.
        /// </summary>
        UniTask<bool> TryExecuteAsync(string input, ConsoleCommandContext ctx);
    }
}
#endif
