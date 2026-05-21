using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Indexes IConsoleCommand instances by Name and Aliases (case-insensitive)
    /// and dispatches input lines. Ctor performs only pure data indexing —
    /// no event subscription, no I/O, no async kickoff (DI_GUIDE Rule 3).
    /// </summary>
    public sealed class ConsoleCommandRegistry : IConsoleCommandRegistry
    {
        private readonly IConsoleCommand[] allCommands;
        private readonly Dictionary<string, IConsoleCommand> byToken;

        public ConsoleCommandRegistry(IEnumerable<IConsoleCommand> commands)
        {
            if (commands == null)
            {
                throw new ArgumentNullException(nameof(commands));
            }

            var list = new List<IConsoleCommand>();
            byToken = new Dictionary<string, IConsoleCommand>(StringComparer.OrdinalIgnoreCase);

            foreach (IConsoleCommand cmd in commands)
            {
                if (cmd == null)
                {
                    continue;
                }
                list.Add(cmd);

                Register(cmd.Name, cmd);
                IReadOnlyList<string> aliases = cmd.Aliases;
                if (aliases == null)
                {
                    continue;
                }
                for (int i = 0; i < aliases.Count; i++)
                {
                    Register(aliases[i], cmd);
                }
            }

            allCommands = list.ToArray();
        }

        public IEnumerable<IConsoleCommand> AvailableIn(SceneScope currentScope)
        {
            for (int i = 0; i < allCommands.Length; i++)
            {
                IConsoleCommand cmd = allCommands[i];
                if ((cmd.Scope & currentScope) != 0)
                {
                    yield return cmd;
                }
            }
        }

        public UniTask<bool> TryExecuteAsync(string input, ConsoleCommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return new UniTask<bool>(false);
            }

            string[] parts = input.Split(' ');
            string token = parts[0];

            if (!byToken.TryGetValue(token, out IConsoleCommand cmd))
            {
                // Synchronous miss — caller may fall back without double-firing.
                return new UniTask<bool>(false);
            }

            // Scope gate: command exists, but is it valid in the current
            // scene? Reject with a user-visible message so help filtering
            // (which already hides this command in the wrong scope) and
            // dispatch stay in sync — otherwise a user could type the name
            // directly and fire e.g. a server cheat in BootstrapScene before
            // login. We report handled=true so the caller does not also log
            // "Unknown command".
            if ((cmd.Scope & ctx.CurrentScope) == 0)
            {
                ctx.Log($"'{cmd.Name}' is not available in {ctx.CurrentScope}.");
                return new UniTask<bool>(true);
            }

            return RunAsync(cmd, parts, ctx);
        }

        private static async UniTask<bool> RunAsync(
            IConsoleCommand cmd, string[] args, ConsoleCommandContext ctx)
        {
            await cmd.ExecuteAsync(args, ctx);
            return true;
        }

        private void Register(string token, IConsoleCommand cmd)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }
            // Duplicate names/aliases are a developer error. Throwing at
            // build callback eager-resolve time is louder than silently
            // dropping the second registration.
            if (byToken.TryGetValue(token, out IConsoleCommand existing))
            {
                throw new InvalidOperationException(
                    $"Duplicate console command token '{token}' " +
                    $"(claimed by {existing.GetType().Name} and {cmd.GetType().Name}).");
            }
            byToken.Add(token, cmd);
        }
    }
}
#endif
