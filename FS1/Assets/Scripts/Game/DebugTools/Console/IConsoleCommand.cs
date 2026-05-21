using System.Collections.Generic;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// One in-game debug console command. Implementations are stateless w.r.t.
    /// scene-bound objects — any scene-tied state (GameObject refs, polling
    /// booleans) belongs in a dedicated I*Feature service, never on the command
    /// itself (Principle 6 in the refactor plan: singleton commands MUST NOT
    /// hold scene-bound state, or persistent-singleton lifetime turns Unity
    /// fake-null on scene change into a recurring footgun).
    /// </summary>
    public interface IConsoleCommand
    {
        /// <summary>Primary lookup token, lowercase, no whitespace.</summary>
        string Name { get; }

        /// <summary>
        /// Alternative lookup tokens (e.g. "tp" for "move"). Must be a
        /// pre-allocated, non-null list so registry dictionary building never
        /// triggers lazy work (DI_GUIDE §7 Rule 3 safety).
        /// </summary>
        IReadOnlyList<string> Aliases { get; }

        /// <summary>One-line usage string shown in help (e.g. "move &lt;x&gt; &lt;y&gt;").</summary>
        string Usage { get; }

        /// <summary>One-line description shown next to Usage in help.</summary>
        string Description { get; }

        /// <summary>
        /// Bitmask of scenes where this command is valid. Use <see cref="SceneScope.Any"/>
        /// for scene-agnostic commands (help, server cheats, etc.).
        /// </summary>
        SceneScope Scope { get; }

        UniTask ExecuteAsync(string[] args, ConsoleCommandContext ctx);
    }
}
#endif
