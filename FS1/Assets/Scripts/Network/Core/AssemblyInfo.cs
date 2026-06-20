using System.Runtime.CompilerServices;

// Exposes Assembly-CSharp internals to the editor test assembly so the diagnostics runners can
// drive internal seams directly. The sole current consumer is
// NetworkClientBase.DispatchResponseEffectsCore (an internal static seam, HF-2): the T5 transport
// runner (Editor/Diagnostics/RunTransportDispatchTests) calls it without constructing a transport.
// Unity compiles every runtime .cs (outside Editor/) into Assembly-CSharp and every Editor/ script
// into Assembly-CSharp-Editor (no .asmdef in this project), so this attribute lives in a runtime
// file and names the predefined editor assembly. Keep the surface minimal — widen only when a new
// internal genuinely needs an editor-only test.
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
