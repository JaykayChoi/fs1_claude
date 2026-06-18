using System.Collections.Generic;
using FS1.Cms;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Tutorial
{
    // Render-only overlay for the MQ1 guided-build tutorial (CLIENT_RULE §13). Subscribes
    // binder-style to IReadOnlyTutorialGuideState (the MainView/IInteractionState precedent —
    // no ViewModel: there is zero presentation logic beyond Stage → geometry) and draws:
    //   - hole mode (stages ①②③⑤⑥): 4 pickable dim strips around the target's worldBound —
    //     the hole lets clicks reach the target in the LOWER documents (one shared panel),
    //     while the strips swallow everything else AND make FacilityClickHandler's
    //     IsPointerOverUIToolkit treat the dimmed area as UI (kills world taps).
    //   - chrome mode (stage ④ only): pickable patches over each HUD chrome region + the
    //     edit action bar's back/keep/sell buttons ONLY — the world stays un-covered and the
    //     root ignores picking, so facility dragging keeps flowing.
    //   - the highlight (pulse ring VectorImage + finger pointer texture) over the target.
    //
    // The Stage → target ELEMENT NAME mapping lives here, not in the App State, so the
    // state stays UI-agnostic. Targets are resolved panel-wide (root.panel.visualTree.Q)
    // every poll tick (50 ms): tray-open animation, late-created elements and resolution
    // changes all self-heal; an unresolved target in hole mode fails CLOSED (full-screen
    // dim, no highlight) so a missing element can never leave input unblocked.
    [RequireComponent(typeof(UIDocument))]
    public sealed class TutorialGuideOverlayView : MonoBehaviour
    {
        // 50 ms: fast enough that mask geometry visually tracks the tray slide-in, slow
        // enough to be free (a handful of Q calls + rect math).
        private const long PollIntervalMs = 50;
        // Pulse/bob half-periods — must equal the USS transition durations so each class
        // toggle glides exactly one half-cycle (USS has no looping keyframes).
        private const long PulseIntervalMs = 450;
        private const long BobIntervalMs = 525;
        // Breathing room between the target's bound and the dim edge, so the highlight
        // never visually clips the button it is presenting.
        private const float HolePaddingPx = 6f;
        // BuildCategoryTab points at the narrow 보관 tab; 6 px bleeds into the adjacent
        // Infra tab making it accidentally clickable — use a tighter value.
        private const float CategoryTabHolePaddingPx = 2f;
        // Ring element side = max(hole side) × this, centered — the SVG ring sits well
        // inside its viewBox, so the visual circle hugs the hole.
        private const float RingScale = 1.35f;
        // Fingertip position inside TutorialFingerPointer.png as a fraction of the element box.
        // The hand points straight UP, so the tip sits on the TOP edge (Y≈0) ~40% across from
        // the left — measured from the tightly-cropped art (144×192). The View anchors the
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

        // Stage-④ chrome regions to block (verified against main-view.uxml / top-bar.uxml /
        // facility-edit-actionbar). The patches are INVISIBLE (see the --clear USS class):
        // they only swallow clicks, no grey boxes over each region.
        private static readonly string[] ChromePatchTargets =
        {
            "top-bar",
            "main-hud__profile",
            "main-hud__quest",
            "main-hud__chat-bar",
            "main-hud__top-right",
            "main-hud__nav-btns",
            "main-hud__bottom-tray",
            "facility-edit-actionbar__back",
            "facility-edit-actionbar__keep",
            "facility-edit-actionbar__sell",
        };

        // Buttons that stay LIVE in stage ④. The edit action bar floats OVER the bottom
        // tray, so the tray patch would otherwise cover (and swallow clicks on) these — their
        // rects are punched OUT of every overlapping patch. Each hole equals the button's
        // rect exactly: inside it the topmost-drawn button wins the pick, so no tray sliver
        // under a hole ever becomes clickable.
        private static readonly string[] ChromeAllowedTargets =
        {
            "facility-edit-actionbar__ok",
            "facility-edit-actionbar__rotation",
        };

        [SerializeField] private VectorImage pulseRingImage;
        [SerializeField] private Texture2D fingerPointerImage;

        private IReadOnlyTutorialGuideState guideState;

        private VisualElement root;
        private VisualElement stripTop;
        private VisualElement stripBottom;
        private VisualElement stripLeft;
        private VisualElement stripRight;
        private VisualElement ring;
        private VisualElement finger;
        // Pooled stage-④ patches (created lazily, reused, display-toggled).
        private readonly List<VisualElement> chromePatches = new List<VisualElement>();
        // Per-tick rect scratch buffers (no per-frame allocation in the 50 ms poll).
        private readonly List<Rect> patchRectBuffer = new List<Rect>();
        private readonly List<Rect> allowedRectBuffer = new List<Rect>();

        private IVisualElementScheduledItem pollSchedule;
        private IVisualElementScheduledItem pulseSchedule;
        private IVisualElementScheduledItem bobSchedule;
        private bool pulseOn;
        private bool bobOn;
        private bool elementsCached;
        private string currentTargetName;
        // One ScrollTo per FacilityCard entry — keeps the 밭 card inside the tray's
        // horizontal ScrollView viewport without fighting the user every poll tick.
        private bool scrolledToCard;

        [Inject]
        public void Construct(IReadOnlyTutorialGuideState guideState)
        {
            this.guideState = guideState;
        }

        private void Start()
        {
            if (guideState == null)
            {
                Debug.LogError("[TutorialGuideOverlayView] Not VContainer-injected.");
                enabled = false;
                return;
            }
            CacheElements();
            guideState.Stage.ValueChanged += OnStageChanged;
            OnStageChanged(guideState.Stage.Value);
        }

        private void OnDestroy()
        {
            if (guideState != null)
            {
                guideState.Stage.ValueChanged -= OnStageChanged;
            }
        }

        // Idempotent element cache (DialogueOverlayView pattern — UIDocument roots can be
        // rebuilt, so re-resolve lazily rather than assuming Awake-time validity).
        private void CacheElements()
        {
            if (elementsCached)
            {
                return;
            }
            UIDocument doc = GetComponent<UIDocument>();
            VisualElement docRoot = doc != null ? doc.rootVisualElement : null;
            root = docRoot?.Q<VisualElement>("tutorial-guide");
            if (root == null)
            {
                return;
            }
            stripTop = root.Q<VisualElement>("tutorial-guide__strip-top");
            stripBottom = root.Q<VisualElement>("tutorial-guide__strip-bottom");
            stripLeft = root.Q<VisualElement>("tutorial-guide__strip-left");
            stripRight = root.Q<VisualElement>("tutorial-guide__strip-right");
            ring = root.Q<VisualElement>("tutorial-guide__ring");
            finger = root.Q<VisualElement>("tutorial-guide__finger");
            if (ring != null && pulseRingImage != null)
            {
                ring.style.backgroundImage = new StyleBackground(pulseRingImage);
            }
            if (finger != null && fingerPointerImage != null)
            {
                finger.style.backgroundImage = new StyleBackground(fingerPointerImage);
            }
            elementsCached = true;
        }

        private void OnStageChanged(TutorialGuideStage stage)
        {
            CacheElements();
            if (root == null)
            {
                return;
            }

            if (stage == TutorialGuideStage.None)
            {
                root.AddToClassList("hidden");
                pollSchedule?.Pause();
                pulseSchedule?.Pause();
                bobSchedule?.Pause();
                HideChromePatches();
                scrolledToCard = false;
                return;
            }

            if (stage != TutorialGuideStage.FacilityCard)
            {
                scrolledToCard = false;
            }
            currentTargetName = TargetNameFor(stage);
            root.RemoveFromClassList("hidden");
            // Immediate layout — no blind 50 ms window between stage publish and first poll.
            UpdateLayout();
            EnsureSchedules();
        }

        // The Stage → UXML element-name map (the only place UI names appear; see class doc).
        private string TargetNameFor(TutorialGuideStage stage)
        {
            switch (stage)
            {
                case TutorialGuideStage.ConstructButton:
                    return "main-hud__construct-button";
                case TutorialGuideStage.BuildCategoryTab:
                    // TargetBuildCategory is set before the stage is published.
                    // None = Storage sentinel (보관, reconnect path) → dedicated element name.
                    // Any other category (e.g. PrimarySite=2, normal buy) → numeric suffix.
                    EConstructCategory buildCat = guideState.TargetBuildCategory.Value;
                    return buildCat == EConstructCategory.None
                        ? "bottom-tray-tab-storage"
                        : "bottom-tray-tab-" + (int)buildCat;
                case TutorialGuideStage.FacilityCard:
                    // The step publishes TargetFacilityNo BEFORE the stage, so this is set.
                    return "bottom-tray-card-" + guideState.TargetFacilityNo.Value;
                case TutorialGuideStage.EditConfirm:
                    return "facility-edit-actionbar__ok";
                case TutorialGuideStage.CloseTray:
                    // The tray's back/collapse button (« at the tray's left edge).
                    return "main-hud__bottom-tray-back";
                case TutorialGuideStage.ClaimReward:
                    // The whole quest section — clicking it claims when Completable.
                    return "main-hud__quest";
                default:
                    return null;
            }
        }

        private void EnsureSchedules()
        {
            if (pollSchedule == null)
            {
                pollSchedule = root.schedule.Execute(UpdateLayout).Every(PollIntervalMs);
            }
            else
            {
                pollSchedule.Resume();
            }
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

        private void UpdateLayout()
        {
            TutorialGuideStage stage = guideState.Stage.Value;
            if (stage == TutorialGuideStage.None || root == null)
            {
                return;
            }
            Rect rootBound = root.worldBound;
            if (float.IsNaN(rootBound.width) || rootBound.width < 1f)
            {
                // Layout not ready this tick — keep previous geometry (next tick heals).
                return;
            }

            VisualElement target = ResolveVisible(currentTargetName);
            // Single pad drives both the hole strips and the highlight ring so the two
            // never drift apart (e.g. someone adjusts one branch and forgets the other).
            float pad = stage == TutorialGuideStage.BuildCategoryTab
                ? CategoryTabHolePaddingPx
                : HolePaddingPx;

            if (stage == TutorialGuideStage.EditConfirm)
            {
                // Chrome mode: world stays open; dim each chrome region individually.
                SetStrip(stripTop, 0, 0, 0, 0);
                SetStrip(stripBottom, 0, 0, 0, 0);
                SetStrip(stripLeft, 0, 0, 0, 0);
                SetStrip(stripRight, 0, 0, 0, 0);
                LayoutChromePatches();
            }
            else
            {
                HideChromePatches();
                if (target == null)
                {
                    // Fail closed: an unresolved target must never leave input open.
                    SetStrip(stripTop, 0, 0, rootBound.width, rootBound.height);
                    SetStrip(stripBottom, 0, 0, 0, 0);
                    SetStrip(stripLeft, 0, 0, 0, 0);
                    SetStrip(stripRight, 0, 0, 0, 0);
                }
                else
                {
                    if (stage == TutorialGuideStage.FacilityCard && !scrolledToCard)
                    {
                        ScrollIntoView(target);
                        scrolledToCard = true;
                    }
                    Rect hole = Pad(ToLocal(target.worldBound), pad);
                    LayoutHoleStrips(hole, rootBound);
                }
            }

            if (target != null)
            {
                PlaceHighlight(Pad(ToLocal(target.worldBound), pad));
            }
            else
            {
                // ring/finger resolve independently of root in CacheElements, so they can be
                // null while root is fine (UXML drift) — fail soft, this runs in the 50 ms poll.
                if (ring != null)
                {
                    ring.style.display = DisplayStyle.None;
                }
                if (finger != null)
                {
                    finger.style.display = DisplayStyle.None;
                }
            }
        }

        // Panel-wide lookup (works across ALL UIDocuments sharing DefaultPanelSettings),
        // treating zero-size or display:none targets as unresolved.
        private VisualElement ResolveVisible(string elementName)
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

        private void LayoutChromePatches()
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

            int used = 0;
            foreach (string name in ChromePatchTargets)
            {
                VisualElement el = ResolveVisible(name);
                if (el == null)
                {
                    continue;
                }
                patchRectBuffer.Clear();
                patchRectBuffer.Add(ToLocal(el.worldBound));
                foreach (Rect hole in allowedRectBuffer)
                {
                    SubtractRectInPlace(patchRectBuffer, hole);
                }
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
            }
            for (int i = used; i < chromePatches.Count; i++)
            {
                chromePatches[i].style.display = DisplayStyle.None;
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

        // Ring centered on the hole; the upright finger's TIP touches the hole's center (the
        // target's centre), pointing straight up, with the hand hanging down from there. Each
        // element is null-guarded independently (they resolve separately in CacheElements; this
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

        // worldBound (panel space) → overlay-root local space. The root is a full-screen
        // absolute element, so this is normally an identity/offset transform — but going
        // through WorldToLocal keeps it correct under any panel scaling.
        private Rect ToLocal(Rect world)
        {
            Vector2 min = root.WorldToLocal(new Vector2(world.xMin, world.yMin));
            Vector2 max = root.WorldToLocal(new Vector2(world.xMax, world.yMax));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect Pad(Rect r, float pad)
        {
            return Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
        }

        // The 밭 card lives inside the tray's horizontal ScrollView — bring it into the
        // viewport once per stage entry so the highlight is never pointing at a clipped cell.
        private static void ScrollIntoView(VisualElement target)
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
    }
}
