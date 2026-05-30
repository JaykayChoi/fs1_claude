namespace System.Runtime.CompilerServices
{
    using System.ComponentModel;

    // Polyfill required by C# 9 `init`-only setters and record `init` accessors.
    // Unity 6's runtime profile does not ship System.Runtime.CompilerServices.IsExternalInit,
    // so the compiler emits CS0518 ("predefined type ... is not defined") for any `init`
    // accessor unless this marker type exists in the compilation. Declaring it here (with the
    // exact full name the compiler looks up) satisfies that lookup for the whole Assembly-CSharp.
    // This is compiler plumbing only — it carries no runtime behavior and is never referenced
    // directly. Keep it `internal` so it does not leak into the public surface.
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit
    {
    }
}
