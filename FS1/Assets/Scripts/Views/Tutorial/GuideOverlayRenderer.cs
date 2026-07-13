using System;
using System.Collections.Generic;
using FS1.Core.UI;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;

namespace FS1.Views.Tutorial
{
    // Rendering modes the caller selects per tick. The caller resolves WHICH target and WHICH
    // mode; the renderer only paints. BlockingHole/BlockingChrome/Traveling are the scripted
    // tutorial's masks; DismissableHint is the non-blocking MainQuestGuide hint (same hole
    // geometry as BlockingHole, but off-target strip taps dismiss).
    public enum GuideOverlayMode
    {
        BlockingHole,
        BlockingChrome,
        Traveling,
        DismissableHint,
    }

    // State-agnostic rendering core for the guide overlay, shared by the scripted tutorial
    // (TutorialGuideOverlayView) and the non-blocking MainQuestGuide hint flow. Constructed with
    // the overlay root VisualElement, the pulse-ring / finger art, and a DismissRequested callback;
    // owns every pooled element (4 dim strips, pulse ring, finger pointer, chrome patches, travel
    // block/label), the per-frame rect scratch buffers, and the pulse/bob animation schedules. The
    // caller resolves a target Rect? + a GuideOverlayMode each tick and invokes the Apply* methods;
    // the renderer never reads app state.
    //
    // Modes:
    //   - BlockingHole (ApplyHole): 4 pickable dim strips around the target's rect — the hole lets
    //     clicks reach the target in the LOWER documents (one shared panel), while the strips
    //     swallow everything else AND make FacilityClickHandler's IsPointerOverUIToolkit treat the
    //     dimmed area as UI (kills world taps). An unresolved target fails CLOSED (full-screen dim,
    //     no highlight) so a missing element can never leave input unblocked.
    //   - BlockingChrome (ApplyChrome): a FULL-SCREEN pickable block (same coverage as
    //     BlockingHole) minus the live-button holes for ONLY the edit action bar's 확인(OK) +
    //     회전(rotation) buttons — every other element (HUD chrome, the rest of the action bar,
    //     the world) is covered and unclickable. The patches are transparent (--clear) so the
    //     scene still reads through, but nothing except those two buttons can be pressed. (This
    //     replaces the former per-region enumeration, which leaked any chrome element it did not
    //     list; a full-screen seed can't miss one.)
    //   - Traveling (ApplyTravel): a full-screen pickable dim that blocks ALL input + the centered
    //     fast-travel message; no highlight hole.
    //   - DismissableHint (ApplyHole with this mode): SAME strip geometry as BlockingHole, but a
    //     pointer-down on any strip invokes DismissRequested (off-target dismiss). The hint runs no
    //     input blockers — the strips' UI-pick capture IS the only "blocking", and the uncovered
    //     hole passes the on-target tap through to the real button below.
    //
    // Picking invariant (must not change across blocking modes): the ROOT ignores picking
    // (tutorial-guide-overlay.uxml); only the strips + chrome patches pick; the ring and finger are
    // decoration and never pick. The DismissableHint pointer-down handler is registered on the
    // strips at construction but is INERT unless the last ApplyHole selected DismissableHint, so
    // strip picking stays byte-identical in every blocking mode.
    public sealed class GuideOverlayRenderer
    {
        // Pulse/bob half-periods — must equal the USS transition durations so each class
        // toggle glides exactly one half-cycle (USS has no looping keyframes).
        private const long PulseIntervalMs = 450;
        private const long BobIntervalMs = 525;
        // Ring element side = max(hole side) × this, centered — the SVG ring sits well
        // inside its viewBox, so the visual circle hugs the hole.
        private const float RingScale = 1.35f;
        // Fingertip position inside TutorialFingerPointer.png as a fraction of the element box.
        // The hand points straight UP, so the tip sits on the TOP edge (Y≈0) ~40% across from
        // the left — measured from the tightly-cropped art (144×192). The renderer anchors the
        // element so this point kisses the hole; re-measure if the art is re-cropped.
        private const float FingerTipFractionX = 0.3993f;
        private const float FingerTipFractionY = 0f;
        // Element box, authored at the 1920 reference (USS .tutorial-guide__finger). Kept here
        // too so the anchor math (PlaceHighlight) needs no resolvedStyle read — must match USS.
        private const float FingerWidthPx = 66f;
        private const float FingerHeightPx = 88f;
        // Small downward nudge of the fingertip from the hole centre, so the tip reads as
        // resting just inside the target rather than dead-centre on the edge.
        private const float FingerTipNudgeY = 40f;

        // MQ5/MQ9 FleetTraveling message: vertical anchor as a fraction of the ACTUAL panel height
        // (3/4 down — sits in the lower quarter, well clear of the HUD chrome). Fraction
        // not absolute px so it tracks any aspect ratio (UI_TOOLKIT.md: anchor to the real panel,
        // never absolute 1080 coords). Horizontal anchor is the panel's mid-width (centered).
        private const float TravelLabelHeightFraction = 3f / 4f;
        // CommonUI string-table key for the fast-travel message (LOCALIZATION.md §B). The entry
        // (KO/EN) is added to the CommonUI table; this one-shot lookup resolves it on show. Locale
        // cannot change during the brief guided fast-travel, so a one-shot read is sufficient.
        private const string TravelMessageTable = "CommonUI";
        private const string TravelMessageKey = "Loc_TutorialFastTravel";

        // Buttons that stay LIVE in BlockingChrome (stage ④). The full-screen block covers
        // everything else; these two rects are punched OUT of it so ONLY 확인(OK) + 회전(rotation)
        // are clickable. Each hole equals the button's rect exactly, resolved by name panel-wide
        // (first match) and re-resolved per tick (the action bar can appear a frame late).
        private static readonly string[] ChromeAllowedTargets =
        {
            "facility-edit-actionbar__ok",
            "facility-edit-actionbar__rotation",
        };

        private readonly VisualElement root;
        // Invoked when a strip is pointer-down'd while in DismissableHint mode (off-target dismiss).
        // Null for the tutorial, which never selects DismissableHint.
        private readonly Action dismissRequested;

        private readonly VisualElement stripTop;
        private readonly VisualElement stripBottom;
        private readonly VisualElement stripLeft;
        private readonly VisualElement stripRight;
        private readonly VisualElement ring;
        private readonly VisualElement finger;
        // MQ5 FleetTraveling phase: a full-screen pickable dim (blocks ALL input) + the centered
        // fast-travel StrokeFillLabel. Both hidden except in the Traveling mode.
        private readonly VisualElement travelBlock;
        private readonly StrokeFillLabel travelLabel;
        // Pooled BlockingChrome patches (created lazily, reused, display-toggled).
        private readonly List<VisualElement> chromePatches = new List<VisualElement>();
        // Per-tick rect scratch buffers (no per-frame allocation in the 50 ms poll).
        private readonly List<Rect> patchRectBuffer = new List<Rect>();
        private readonly List<Rect> allowedRectBuffer = new List<Rect>();

        private IVisualElementScheduledItem pulseSchedule;
        private IVisualElementScheduledItem bobSchedule;
        private bool pulseOn;
        private bool bobOn;
        // True only while the most recent ApplyHole selected DismissableHint — gates the strip
        // pointer-down dismiss so blocking modes never dismiss.
        private bool dismissActive;
        // [MQ1DBG] Change-detection for the chrome-coverage log (avoids 50 ms poll spam).
        private string lastChromeDbgSig;

        public GuideOverlayRenderer(
            VisualElement root,
            VectorImage pulseRingImage,
            Texture2D fingerPointerImage,
            Action dismissRequested)
        {
            this.root = root;
            this.dismissRequested = dismissRequested;

            stripTop = root.Q<VisualElement>("tutorial-guide__strip-top");
            stripBottom = root.Q<VisualElement>("tutorial-guide__strip-bottom");
            stripLeft = root.Q<VisualElement>("tutorial-guide__strip-left");
            stripRight = root.Q<VisualElement>("tutorial-guide__strip-right");
            ring = root.Q<VisualElement>("tutorial-guide__ring");
            finger = root.Q<VisualElement>("tutorial-guide__finger");
            travelBlock = root.Q<VisualElement>("tutorial-guide__travel-block");
            travelLabel = root.Q<StrokeFillLabel>("tutorial-guide__travel-label");
            if (ring != null && pulseRingImage != null)
            {
                ring.style.backgroundImage = new StyleBackground(pulseRingImage);
            }
            if (finger != null && fingerPointerImage != null)
            {
                finger.style.backgroundImage = new StyleBackground(fingerPointerImage);
            }
            if (travelLabel != null)
            {
                // Re-center on its panel-relative anchor after every layout (the text box size is
                // known only post-layout). Pixel-translate centering, mirroring PrologueOverlay —
                // percentage translate resolves against a stale box, so center explicitly here. The
                // message TEXT is set on show (SetTravelOverlayVisible), not here: at boot the locale
                // DB may not be initialized, and looking it up on show also picks up the player's
                // current locale.
                travelLabel.RegisterCallback<GeometryChangedEvent>(CenterTravelLabel);
            }

            // DismissableHint off-target dismiss surface. Registered on the strips now, inert until
            // an ApplyHole selects DismissableHint (dismissActive). All input here is UI Toolkit
            // (pickable strips) which routes touch-safe through UITK — this is NOT a world tap, so
            // it must never read Mouse.current / Pointer.current (CLIENT_RULE §10.13).
            RegisterStripDismiss(stripTop);
            RegisterStripDismiss(stripBottom);
            RegisterStripDismiss(stripLeft);
            RegisterStripDismiss(stripRight);
        }

        // Hole/highlight paint (BlockingHole or DismissableHint). 4 strips punch out the resolved
        // hole; a null hole fails closed (full-screen dim, no highlight). Identical geometry in both
        // modes — only the strip dismiss handler differs (armed for DismissableHint).
        public void ApplyHole(Rect? holeLocal, Rect rootBound, float pad, GuideOverlayMode mode)
        {
            dismissActive = mode == GuideOverlayMode.DismissableHint;
            HideChromePatches();
            if (holeLocal == null)
            {
                // Fail closed: an unresolved target must never leave input open.
                SetStrip(stripTop, 0, 0, rootBound.width, rootBound.height);
                SetStrip(stripBottom, 0, 0, 0, 0);
                SetStrip(stripLeft, 0, 0, 0, 0);
                SetStrip(stripRight, 0, 0, 0, 0);
            }
            else
            {
                Rect hole = Pad(holeLocal.Value, pad);
                LayoutHoleStrips(hole, rootBound);
            }
            PlaceOrHideHighlight(holeLocal, pad);
        }

        // BlockingChrome paint: a full-screen block minus the OK + rotation holes, with the
        // highlight (ring/finger) on the OK button (holeLocal). The strips are collapsed to zero —
        // the full-screen coverage is done by the pooled patches (LayoutChromePatches), which also
        // punch out the two live-button holes so those stay clickable.
        public void ApplyChrome(Rect? holeLocal, Rect rootBound, float pad)
        {
            dismissActive = false;
            SetStrip(stripTop, 0, 0, 0, 0);
            SetStrip(stripBottom, 0, 0, 0, 0);
            SetStrip(stripLeft, 0, 0, 0, 0);
            SetStrip(stripRight, 0, 0, 0, 0);
            LayoutChromePatches(rootBound);
            PlaceOrHideHighlight(holeLocal, pad);
        }

        // Traveling paint: full-screen pickable dim + centered message; no hole/highlight. Hides
        // the highlight machinery + chrome patches and pauses the pulse/bob schedules (nothing to
        // animate). Passing false just hides the travel overlay (leaving Traveling for a hole mode).
        public void ApplyTravel(bool visible)
        {
            if (visible)
            {
                dismissActive = false;
                HideHighlightElements();
                HideChromePatches();
                PauseSchedules();
                SetTravelOverlayVisible(true);
            }
            else
            {
                SetTravelOverlayVisible(false);
            }
        }

        // Idle teardown: pause the pulse/bob schedules, hide chrome patches + the travel overlay.
        // Root-visibility and the poll driver are the caller's concern.
        public void Hide()
        {
            dismissActive = false;
            PauseSchedules();
            HideChromePatches();
            SetTravelOverlayVisible(false);
        }

        // Create (once) or resume the pulse/bob animation schedules. The caller drives its own poll
        // schedule separately; these only animate the ring/finger.
        public void EnsureAnimation()
        {
            if (pulseSchedule == null)
            {
                pulseSchedule = root.schedule.Execute(() =>
                {
                    pulseOn = !pulseOn;
                    ring?.EnableInClassList("tutorial-guide__ring--pulse", pulseOn);
                }).Every(PulseIntervalMs);
            }
            else
            {
                pulseSchedule.Resume();
            }
            if (bobSchedule == null)
            {
                bobSchedule = root.schedule.Execute(() =>
                {
                    bobOn = !bobOn;
                    finger?.EnableInClassList("tutorial-guide__finger--bob", bobOn);
                }).Every(BobIntervalMs);
            }
            else
            {
                bobSchedule.Resume();
            }
        }

        public void PauseSchedules()
        {
            pulseSchedule?.Pause();
            bobSchedule?.Pause();
        }

        // Hide only the highlight indicators (ring + finger), leaving the strips as-is. Used on a
        // stage entry to suppress a flash at the default (top-left) position until the first layout
        // places them; PlaceHighlight re-shows them once a target rect resolves.
        public void HideRingAndFinger()
        {
            if (ring != null)
            {
                ring.style.display = DisplayStyle.None;
            }
            if (finger != null)
            {
                finger.style.display = DisplayStyle.None;
            }
        }

        // Panel-wide lookup (works across ALL UIDocuments sharing DefaultPanelSettings),
        // treating zero-size or display:none targets as unresolved.
        public VisualElement ResolveVisible(string elementName)
        {
            if (string.IsNullOrEmpty(elementName) || root.panel == null)
            {
                return null;
            }
            VisualElement el = root.panel.visualTree.Q<VisualElement>(elementName);
            if (el == null
                || el.resolvedStyle.display == DisplayStyle.None
                || el.worldBound.width < 0.5f
                || float.IsNaN(el.worldBound.width))
            {
                return null;
            }
            return el;
        }

        // worldBound (panel space) → overlay-root local space. The root is a full-screen
        // absolute element, so this is normally an identity/offset transform — but going
        // through WorldToLocal keeps it correct under any panel scaling.
        public Rect ToLocal(Rect world)
        {
            Vector2 min = root.WorldToLocal(new Vector2(world.xMin, world.yMin));
            Vector2 max = root.WorldToLocal(new Vector2(world.xMax, world.yMax));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The card lives inside the tray's horizontal ScrollView — bring it into the
        // viewport once per stage entry so the highlight is never pointing at a clipped cell.
        public static void ScrollIntoView(VisualElement target)
        {
            for (VisualElement p = target.parent; p != null; p = p.parent)
            {
                if (p is ScrollView scrollView)
                {
                    scrollView.ScrollTo(target);
                    return;
                }
            }
        }

        private void RegisterStripDismiss(VisualElement strip)
        {
            if (strip != null)
            {
                strip.RegisterCallback<PointerDownEvent>(OnStripPointerDown);
            }
        }

        // A strip pointer-down is an OFF-target tap. In DismissableHint it ends the hint; a tap in
        // the hole gap hits no pickable element and never bubbles here, so there is no false
        // dismiss. Inert in every blocking mode (dismissActive false).
        private void OnStripPointerDown(PointerDownEvent evt)
        {
            if (!dismissActive)
            {
                return;
            }
            dismissRequested?.Invoke();
        }

        private void PlaceOrHideHighlight(Rect? holeLocal, float pad)
        {
            if (holeLocal != null)
            {
                PlaceHighlight(Pad(holeLocal.Value, pad));
            }
            else
            {
                // ring/finger resolve independently of root, so they can be null while root is
                // fine (UXML drift) — HideRingAndFinger null-guards each; this runs in the 50 ms
                // poll, so an NRE here would spam.
                HideRingAndFinger();
            }
        }

        // 4 strips covering everything OUTSIDE the hole. Negative spans clamp to zero
        // (hole partially off-screen during the tray slide-in).
        private void LayoutHoleStrips(Rect hole, Rect rootBound)
        {
            float w = rootBound.width;
            float h = rootBound.height;
            SetStrip(stripTop, 0, 0, w, Mathf.Max(0, hole.yMin));
            SetStrip(stripBottom, 0, hole.yMax, w, Mathf.Max(0, h - hole.yMax));
            SetStrip(stripLeft, 0, hole.yMin, Mathf.Max(0, hole.xMin), hole.height);
            SetStrip(stripRight, hole.xMax, hole.yMin, Mathf.Max(0, w - hole.xMax), hole.height);
        }

        private void LayoutChromePatches(Rect rootBound)
        {
            // Live-button holes, re-resolved per tick (the action bar can appear a frame late).
            allowedRectBuffer.Clear();
            foreach (string name in ChromeAllowedTargets)
            {
                VisualElement allowed = ResolveVisible(name);
                if (allowed != null)
                {
                    allowedRectBuffer.Add(ToLocal(allowed.worldBound));
                }
            }

            // Seed the block from the WHOLE screen (root-local: origin 0,0, size = root's
            // worldBound — the root is a full-screen absolute element, so LayoutHoleStrips treats
            // it the same way), then subtract the OK + rotation holes. Everything else — all HUD
            // chrome, the rest of the action bar, the world — is covered, so it can't leak. Each
            // hole subtraction splits an overlapping rect into up to 4 disjoint parts.
            patchRectBuffer.Clear();
            patchRectBuffer.Add(new Rect(0f, 0f, rootBound.width, rootBound.height));
            foreach (Rect hole in allowedRectBuffer)
            {
                SubtractRectInPlace(patchRectBuffer, hole);
            }

            int used = 0;
            foreach (Rect r in patchRectBuffer)
            {
                VisualElement patch = GetOrCreatePatch(used);
                used++;
                patch.style.display = DisplayStyle.Flex;
                patch.style.left = r.xMin;
                patch.style.top = r.yMin;
                patch.style.width = r.width;
                patch.style.height = r.height;
            }
            for (int i = used; i < chromePatches.Count; i++)
            {
                chromePatches[i].style.display = DisplayStyle.None;
            }

            // [MQ1DBG] Coverage summary (change-detected so the 50 ms poll doesn't spam): the seed
            // size, how many allowed holes (OK/rotation) resolved, and how many patches now cover
            // the screen. holes=0 → full-screen single patch (everything blocked, incl. OK);
            // patches=0 → NOTHING covered (leak). allowed rects show where the holes are.
            string dbg = $"seed={rootBound.width}x{rootBound.height} holes={allowedRectBuffer.Count} "
                + $"patches={used} allowed=[{string.Join("; ", allowedRectBuffer)}]";
            if (dbg != lastChromeDbgSig)
            {
                lastChromeDbgSig = dbg;
                Debug.Log("[MQ1DBG] LayoutChromePatches " + dbg);
            }
        }

        // Replaces every rect in the list that overlaps `hole` with its parts OUTSIDE the
        // hole (top/bottom full-width bands + left/right middle bands — at most 4). Newly
        // split parts are appended past the backward iterator, which is safe: they are
        // disjoint from THIS hole by construction, and the next hole gets a fresh full pass.
        private static void SubtractRectInPlace(List<Rect> rects, Rect hole)
        {
            for (int i = rects.Count - 1; i >= 0; i--)
            {
                Rect src = rects[i];
                if (!src.Overlaps(hole))
                {
                    continue;
                }
                rects.RemoveAt(i);
                Rect inter = Rect.MinMaxRect(
                    Mathf.Max(src.xMin, hole.xMin), Mathf.Max(src.yMin, hole.yMin),
                    Mathf.Min(src.xMax, hole.xMax), Mathf.Min(src.yMax, hole.yMax));
                AddIfReal(rects, Rect.MinMaxRect(src.xMin, src.yMin, src.xMax, inter.yMin));
                AddIfReal(rects, Rect.MinMaxRect(src.xMin, inter.yMax, src.xMax, src.yMax));
                AddIfReal(rects, Rect.MinMaxRect(src.xMin, inter.yMin, inter.xMin, inter.yMax));
                AddIfReal(rects, Rect.MinMaxRect(inter.xMax, inter.yMin, src.xMax, inter.yMax));
            }
        }

        private static void AddIfReal(List<Rect> rects, Rect r)
        {
            if (r.width > 0.5f && r.height > 0.5f)
            {
                rects.Add(r);
            }
        }

        private VisualElement GetOrCreatePatch(int index)
        {
            while (chromePatches.Count <= index)
            {
                var patch = new VisualElement();
                // Pickable on purpose — same blocking semantics as the strips — but painted
                // fully transparent (--clear): picking is independent of paint, and visible
                // grey boxes over each HUD region read as a glitch (user feedback).
                patch.AddToClassList("tutorial-guide__blocker");
                patch.AddToClassList("tutorial-guide__blocker--clear");
                root.Add(patch);
                chromePatches.Add(patch);
            }
            return chromePatches[index];
        }

        private void HideChromePatches()
        {
            foreach (VisualElement patch in chromePatches)
            {
                patch.style.display = DisplayStyle.None;
            }
        }

        // Hides every highlight-path element (the 4 hole strips + ring + finger). Used when
        // entering Traveling, which renders a full-screen block + message instead of a hole.
        private void HideHighlightElements()
        {
            SetStrip(stripTop, 0, 0, 0, 0);
            SetStrip(stripBottom, 0, 0, 0, 0);
            SetStrip(stripLeft, 0, 0, 0, 0);
            SetStrip(stripRight, 0, 0, 0, 0);
            HideRingAndFinger();
        }

        // Toggles the MQ5 FleetTraveling block + message. The block is pickable (swallows all
        // clicks/taps beneath); the label only displays. Visibility is the shared .hidden class
        // (display:none) so it costs nothing while idle. On show, the label is re-centered by its
        // GeometryChangedEvent (CenterTravelLabel) once it lays out at the new visibility.
        private void SetTravelOverlayVisible(bool visible)
        {
            if (travelBlock != null)
            {
                travelBlock.EnableInClassList("hidden", !visible);
            }
            if (travelLabel != null)
            {
                travelLabel.EnableInClassList("hidden", !visible);
                if (visible)
                {
                    // Resolve the message on show (LOCALIZATION.md §B one-shot): the locale DB is
                    // guaranteed initialized by gameplay time, and this picks up the current locale.
                    travelLabel.text = LocalizationSettings.StringDatabase.GetLocalizedString(
                        TravelMessageTable, TravelMessageKey);
                    // Position now too (not only on the next GeometryChanged) so the first frame is
                    // already anchored; CenterTravelLabel finishes the horizontal/vertical centering
                    // once the text box size resolves.
                    PositionTravelLabel();
                }
            }
        }

        // Anchors the fast-travel label's reference point at panel-mid-width, 3/4 panel-height —
        // relative to the ACTUAL panel (not absolute 1080 coords) so it tracks any aspect ratio
        // (UI_TOOLKIT.md). The final -50%,-50% centering on the box is applied as a pixel translate
        // in CenterTravelLabel once the text box size is known.
        private void PositionTravelLabel()
        {
            if (travelLabel == null || root?.panel == null)
            {
                return;
            }
            VisualElement visualTree = root.panel.visualTree;
            float panelW = visualTree.layout.width;
            float panelH = visualTree.layout.height;
            if (float.IsNaN(panelW) || float.IsNaN(panelH) || panelW <= 0f || panelH <= 0f)
            {
                // Panel not laid out yet — the label's GeometryChangedEvent re-runs centering, and
                // the next poll/show re-anchors once layout is valid.
                return;
            }
            // The anchor is expressed in panel space; the label lives under the overlay root, which
            // is a full-screen absolute element (root-local == panel space, identity offset), so
            // assigning left/top in panel coords positions it correctly.
            travelLabel.style.left = panelW * 0.5f;
            travelLabel.style.top = panelH * TravelLabelHeightFraction;
        }

        // Centers the label box ON its left/top reference point after each layout (pixel translate
        // from the resolved size — same idiom as PrologueOverlay.CenterOnReferencePoint). Runs on
        // the label's GeometryChangedEvent, which fires when it becomes visible and on resize.
        private void CenterTravelLabel(GeometryChangedEvent e)
        {
            var element = (VisualElement)e.target;
            element.style.translate = new Translate(
                -e.newRect.width / 2f, -e.newRect.height / 2f);
        }

        // Ring centered on the hole; the upright finger's TIP touches the hole's center (the
        // target's centre), pointing straight up, with the hand hanging down from there. Each
        // element is null-guarded independently (they resolve separately in the ctor; this
        // runs inside the 50 ms poll, so an NRE here would spam).
        private void PlaceHighlight(Rect hole)
        {
            float ringSide = Mathf.Max(hole.width, hole.height) * RingScale;
            Vector2 center = hole.center;

            if (ring != null)
            {
                ring.style.display = DisplayStyle.Flex;
                ring.style.left = center.x - ringSide * 0.5f;
                ring.style.top = center.y - ringSide * 0.5f;
                ring.style.width = ringSide;
                ring.style.height = ringSide;
            }

            if (finger != null)
            {
                // Tip kisses the hole centre, nudged down a touch so it sits just inside it.
                // tipFractionY≈0 (tip on the element's top edge) so the hand hangs straight down
                // from there; tipFractionX recenters the hand horizontally so the index finger —
                // not the wrist — lines up on the centre.
                finger.style.display = DisplayStyle.Flex;
                finger.style.left = center.x - FingerWidthPx * FingerTipFractionX;
                finger.style.top = center.y - FingerHeightPx * FingerTipFractionY + FingerTipNudgeY;
            }
        }

        private void SetStrip(VisualElement strip, float x, float y, float w, float h)
        {
            if (strip == null)
            {
                return;
            }
            bool visible = w > 0.5f && h > 0.5f;
            strip.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible)
            {
                return;
            }
            strip.style.left = x;
            strip.style.top = y;
            strip.style.width = w;
            strip.style.height = h;
        }

        private static Rect Pad(Rect r, float pad)
        {
            return Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
        }
    }
}
