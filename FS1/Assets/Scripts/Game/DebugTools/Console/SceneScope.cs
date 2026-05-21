using System;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// Scene applicability flags for IConsoleCommand.
    /// </summary>
    /// <remarks>
    /// Two usages, deliberately tracked by the same enum:
    /// <list type="bullet">
    /// <item>A <c>Command.Scope</c> may be any combination of flags (use <see cref="Any"/>
    /// when the command is scene-agnostic).</item>
    /// <item>A <c>CurrentScope</c> derived from the active scene MUST be a single flag
    /// — never <see cref="Any"/>, never <see cref="None"/>. The filter
    /// <c>(command.Scope &amp; currentScope) != 0</c> only behaves correctly under that
    /// single-flag invariant. Returning <see cref="Any"/> as the current scope would
    /// make every scene-tagged command match in every scene (Codex adversarial-review
    /// finding, see plan changelog).</item>
    /// </list>
    /// Unknown scenes resolve to <see cref="Bootstrap"/> as the safest single-flag
    /// default — only <see cref="Any"/>-tagged commands will surface.
    /// </remarks>
    [Flags]
    public enum SceneScope
    {
        None      = 0,
        Homestead = 1 << 0,
        Ocean     = 1 << 1,
        Login     = 1 << 2,
        Bootstrap = 1 << 3,
        Any       = Homestead | Ocean | Login | Bootstrap,
    }
}
#endif
