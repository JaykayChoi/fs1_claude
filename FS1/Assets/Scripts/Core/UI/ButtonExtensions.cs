using System;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    public static class ButtonExtensions
    {
        /// <summary>
        /// Wires a click handler through <c>RegisterCallback&lt;ClickEvent&gt;</c> instead of
        /// <c>Button.clicked +=</c>.
        ///
        /// Use ONLY for once-per-instance wiring (e.g. inside a view's <c>OnFirstOpen</c>): a fresh
        /// lambda is a new delegate on every call, so this does NOT dedupe across repeated calls. It
        /// exists to remove the <c>Button.clicked</c> foot-gun — <c>clicked</c> is a plain C# event,
        /// so <c>+=</c> silently STACKS a second subscription when a cached/reused view re-wires on a
        /// re-open, firing the handler (and any server call it makes) twice. It is NOT a substitute
        /// for wiring exactly once; if you call it on every open it will stack just like <c>+=</c>.
        ///
        /// Semantics differ from <c>Clickable.clicked</c>: <c>clicked</c> is the Button's synthesized
        /// activation (includes keyboard/submit navigation); <c>ClickEvent</c> is a pointer-up within
        /// the element. That is fine for pointer-activated popup/HUD buttons. Do NOT blanket-swap
        /// focusable/keyboard-navigated buttons elsewhere to this without checking activation behavior.
        /// </summary>
        public static void OnClick(this Button button, Action handler)
        {
            button.RegisterCallback<ClickEvent>(_ => handler());
        }
    }
}
