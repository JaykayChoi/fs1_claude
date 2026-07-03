using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.UI;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.Localization.Settings;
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

        // MQ3/MQ7 FleetTraveling message: vertical anchor as a fraction of the ACTUAL panel height
        // (3/4 down — sits in the lower quarter, well clear of the HUD chrome). Fraction
        // not absolute px so it tracks any aspect ratio (UI_TOOLKIT.md: anchor to the real panel,
        // never absolute 1080 coords). Horizontal anchor is the panel's mid-width (centered).
        private const float TravelLabelHeightFraction = 3f / 4f;
        // CommonUI string-table key for the fast-travel message (LOCALIZATION.md §B). The entry
        // (KO/EN) is added to the CommonUI table; this one-shot lookup resolves it on show. Locale
        // cannot change during the brief guided fast-travel, so a one-shot read is sufficient.
        private const string TravelMessageTable = "CommonUI";
        private const string TravelMessageKey = "Loc_TutorialFastTravel";

        // Grace before the ProduceButton→world-facility fallback (UpdateLayout) is allowed to fire.
        // ResolveStage flips to ProduceButton the instant the production popup is detected open, but
        // the target recipe's produce-btn-{No} element is built + laid out a tick or two later. Without
        // this grace the overlay flashes the world-facility highlight on every popup open. Only a
        // genuinely WRONG facility's popup — whose rows never contain the target recipe, so the button
        // never resolves — stays unresolved past the grace and earns the self-healing facility
        // highlight. Slightly longer than the popup open animation (UI_RULE: 0.2–0.3s).
        private const float ProduceButtonFacilityFallbackGraceSeconds = 0.35f;

        // Stage-④ chrome regions to block (verified against hud-chrome.uxml / bottom-tray.uxml /
        // facility-edit-actionbar). The patches are INVISIBLE (see the --clear USS class):
        // they only swallow clicks, no grey boxes over each region. Every target resolves by name
        // panel-wide (first match). main-hud__nav-btns is now the SINGLE consolidated medal row, so
        // the former three-identically-named-rows ambiguity is gone. top-bar__res-row is the
        // currency-pill strip folded into the chrome document (TopBarView removed) — it is the
        // visible currency region during the Homestead build tutorial.
        private static readonly string[] ChromePatchTargets =
        {
            "top-bar__res-row",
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
        // Project-scoped bridge to the scene-scoped FacilitySpawner (replaces FacilitySpawner.Current);
        // fails closed (false) between scenes when no spawner is registered.
        private IReadOnlyHomesteadFacilityLocator facilityLocator;

        private VisualElement root;
        private VisualElement stripTop;
        private VisualElement stripBottom;
        private VisualElement stripLeft;
        private VisualElement stripRight;
        private VisualElement ring;
        private VisualElement finger;
        // MQ3 FleetTraveling phase: a full-screen pickable dim (blocks ALL input) + the centered
        // fast-travel StrokeFillLabel. Both hidden except in the FleetTraveling stage.
        private VisualElement travelBlock;
        private StrokeFillLabel travelLabel;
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
        // Set in OnStageChanged on entry to ProduceButton; the world-facility fallback in
        // UpdateLayout is suppressed until ProduceButtonFacilityFallbackGraceSeconds elapses, so the
        // correct facility's popup-open transient never flashes the highlight onto the world facility.
        private float produceButtonEnteredTime;

        [Inject]
        public void Construct(
            IReadOnlyTutorialGuideState guideState,
            IReadOnlyHomesteadFacilityLocator facilityLocator)
        {
            this.guideState = guideState;
            this.facilityLocator = facilityLocator;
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
                // message TEXT is set on show (SetTravelOverlayVisible), not here: at Start()/boot
                // the locale DB may not be initialized, and looking it up on show also picks up the
                // player's current locale.
                travelLabel.RegisterCallback<GeometryChangedEvent>(CenterTravelLabel);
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
                SetTravelOverlayVisible(false);
                scrolledToCard = false;
                return;
            }

            if (stage != TutorialGuideStage.FacilityCard)
            {
                scrolledToCard = false;
            }
            // FleetTraveling is the "block everything + message" state — it has no highlight target,
            // so it does NOT go through the strip/ring/finger highlight path. Show the full-screen
            // travel block + centered message instead, hide the highlight machinery, and skip the
            // poll/pulse/bob schedules (nothing to track). UpdateLayout also early-returns for this
            // stage, so a still-running poll from a prior stage is inert.
            if (stage == TutorialGuideStage.FleetTraveling)
            {
                currentTargetName = null;
                root.RemoveFromClassList("hidden");
                HideHighlightElements();
                HideChromePatches();
                pulseSchedule?.Pause();
                bobSchedule?.Pause();
                SetTravelOverlayVisible(true);
                return;
            }

            // Leaving FleetTraveling for a highlight stage: hide the travel overlay first.
            SetTravelOverlayVisible(false);
            currentTargetName = TargetNameFor(stage);
            if (stage == TutorialGuideStage.ProduceButton)
            {
                // Start the fallback grace clock (read in UpdateLayout's ProduceButton branch).
                produceButtonEnteredTime = Time.unscaledTime;
            }
            // Hide the highlight indicators until UpdateLayout actually places them. On a fresh show
            // (e.g. the Homestead recovery stage firing right after login) the HUD/overlay may not be
            // laid out for a frame or two, so the immediate UpdateLayout below — and the first poll
            // ticks — can early-return (root.worldBound not ready) without positioning. Without this,
            // the ring/finger would flash at their default (top-left, 0,0) position until the 50 ms
            // poll repositions them. PlaceHighlight re-shows them (display:Flex) once a target rect
            // resolves, so they only ever appear correctly placed.
            if (ring != null)
            {
                ring.style.display = DisplayStyle.None;
            }
            if (finger != null)
            {
                finger.style.display = DisplayStyle.None;
            }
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
                case TutorialGuideStage.PortClaimReward:
                    // The whole quest section — clicking it claims when Completable. PortClaimReward
                    // is a distinct stage value (MQ3-final, in PortScene) that targets the SAME
                    // element; it exists only so the MQ1/MQ2 Homestead Dispose backstop cannot stomp
                    // the Port claim stage on the Homestead→Port handoff (see TutorialGuideStage).
                    return "main-hud__quest";
                case TutorialGuideStage.ProduceButton:
                    // The target recipe's 생산 button, named produce-btn-{ProductionNo} in
                    // ProductionPopupView.CreateRecipeRow. The step publishes TargetProductionNo
                    // before this stage, so the value is set when this resolves.
                    return "produce-btn-" + guideState.TargetProductionNo.Value;
                case TutorialGuideStage.ProduceFacility:
                    // The placed facility lives in the WORLD, not the UXML tree — there is no
                    // element name to Q. UpdateLayout handles this stage via the world→panel
                    // projection path instead; returning null keeps the Q(name) lookup inert.
                    return null;
                case TutorialGuideStage.CompanionAssign:
                    // Two-state sequencing driven here in the overlay (one semantic stage, two
                    // visual sub-states). The step cannot read which popup tab is active (View-
                    // internal SwitchTab; CLIENT_RULE §13 "a step must never read Views"), so
                    // the overlay self-sequences via visibility:
                    //   Primary  → first visible crew 배치 button (class production-popup__btn-assign).
                    //              Visible = resolvedStyle.display != None AND real worldBound size.
                    //              A button inside the hidden companions panel fails the worldBound
                    //              size check, so it counts as not-visible until the tab is opened.
                    //   Fallback → highlight the 동료 배치 tab (production-popup__tab-companions)
                    //              so the player opens the companions panel first.
                    // Auto-sequences: player taps tab → panel shows → first button becomes visible
                    // → next 50 ms poll picks it up and switches the highlight.
                    // Returning null here defers resolution to the special CompanionAssign path in
                    // UpdateLayout (see ResolveCompanionAssignLocalRect).
                    return null;
                case TutorialGuideStage.ProductionPopupClose:
                    // The popup's X / close button — guides the player to dismiss the popup
                    // after assigning crew, advancing the guide to ClaimReward.
                    return "production-popup__close-button";
                case TutorialGuideStage.SailButton:
                    // Homestead sail/ocean button (HomesteadBottomButtonsSection). Clicking it leaves
                    // Homestead for Ocean, ending the MQ3 Homestead half.
                    return "main-hud__ocean-button";
                case TutorialGuideStage.PortListButton:
                    // Ocean port-list button (OceanBottomButtonsSection) — opens the bottom tray in
                    // PortList mode so the player can pick the target port's card.
                    return "main-hud__port-list-button";
                case TutorialGuideStage.PortCard:
                    // The bottom-tray PortList card for the target port. The step publishes
                    // TargetPortNo before this stage, so the value is set when this resolves.
                    // Matches BottomTraySection.PortCardName(port.No).
                    return "bottom-tray-port-card-" + guideState.TargetPortNo.Value;
                case TutorialGuideStage.MoveButton:
                    // The open port popup's 이동 button (PortPopupView.actionButton, Move mode).
                    // The step only enters this stage when the TARGET port's popup is open, so a
                    // plain Q(name) is correct — no per-port disambiguation needed at the overlay.
                    return "port-popup__action-button";
                case TutorialGuideStage.InnButton:
                    // Port 여관 building button (PortHudView). Clicking it opens the Inn view, which
                    // satisfies the EnterInn tracking and auto-finishes MQ4. Lives on PortHudView's
                    // UIDocument (sortingOrder -1) but resolves panel-wide like every other target;
                    // the hole lets the click reach that lower document.
                    return "port-hud__building--inn";
                case TutorialGuideStage.InnPopupClose:
                    // The inn popup's 닫기 button — highlighted after the crew is hired so the player
                    // closes the popup before claiming the MQ5 reward at the quest section.
                    return "inn-popup__close";
                case TutorialGuideStage.MarketButton:
                    // Port 교역소(market) building button (PortHudView). Clicking it opens the Market popup.
                    return "port-hud__building--trade";
                case TutorialGuideStage.MarketBuyItem:
                    // The TARGET item's 구매 button, named market-buy-btn-{itemNo} in
                    // MarketPopupView.CreateBuyItemRow. The step publishes TargetItemNo (MQ6
                    // ConditionValue1) before this stage, so the value is set when this resolves.
                    return "market-buy-btn-" + guideState.TargetItemNo.Value;
                case TutorialGuideStage.MarketPopupClose:
                    // The Market popup's 닫기(✕) button — highlighted after the cargo target is met so
                    // the player closes 교역소 before claiming the MQ6 reward at the quest section.
                    return "market-popup__close";
                case TutorialGuideStage.MarketQtyConfirm:
                    // Two-state overlay sequencing inside the quantity popup (one semantic stage, two
                    // visual sub-states), like CompanionAssign: the ×10 chip until it is active, then the
                    // 구매(confirm) button. Resolved by ResolveMarketQtyConfirmLocalRect in UpdateLayout;
                    // null keeps the Q(name) lookup inert.
                    return null;
                case TutorialGuideStage.HarborButton:
                    // Port 출항소(harbor) button (PortHudView). Clicking it sails to the Ocean scene,
                    // starting the MQ7 귀항 chain.
                    return "port-hud__building--harbor";
                case TutorialGuideStage.ReturnHomeButton:
                    // Ocean 귀항(return-home) button (OceanBottomButtonsSection). Clicking it opens the return-home
                    // confirm popup.
                    return "main-hud__return-home-button";
                case TutorialGuideStage.ReturnHomeConfirm:
                    // The return-home confirm popup's 확인 button (ConfirmPopupView). The MQ7 Ocean step
                    // only enters this stage while that confirm popup is open, so a plain Q(name) is
                    // correct (the shared confirm popup has one 확인 button).
                    return "confirm-popup__confirm";
                case TutorialGuideStage.HireButton:
                    // The 고용하기 button has no unique name (class inn-popup__btn-hire per card), so
                    // UpdateLayout resolves the first VISIBLE one via ResolveHireButtonLocalRect.
                    // Returning null keeps the Q(name) lookup inert (same as CompanionAssign).
                    return null;
                case TutorialGuideStage.FleetTraveling:
                    // No highlight target: FleetTraveling renders a full-screen block + centered
                    // message (handled directly in OnStageChanged, not via Q(name)). null keeps the
                    // highlight path inert — this case is never actually reached, since OnStageChanged
                    // sets currentTargetName = null for FleetTraveling without calling TargetNameFor.
                    return null;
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
            // FleetTraveling owns no highlight target — its visuals are driven entirely by
            // OnStageChanged (block + label shown) and the label's GeometryChangedEvent (re-center
            // on panel-relative anchor). A polled UpdateLayout has nothing to do here; bail before
            // the strip/hole math so it never fights the travel overlay.
            if (stage == TutorialGuideStage.FleetTraveling)
            {
                return;
            }
            Rect rootBound = root.worldBound;
            if (float.IsNaN(rootBound.width) || rootBound.width < 1f)
            {
                // Layout not ready this tick — keep previous geometry (next tick heals).
                return;
            }

            // Single pad drives both the hole strips and the highlight ring so the two
            // never drift apart (e.g. someone adjusts one branch and forgets the other).
            float pad = stage == TutorialGuideStage.BuildCategoryTab
                ? CategoryTabHolePaddingPx
                : HolePaddingPx;

            // Resolve the target's hole rect in root-local space. Three sources, ONE downstream
            // path (hole strips + highlight) so all MQ2 stages reuse the exact MQ1 visuals —
            // only where the rect comes from differs:
            //   • ProduceFacility: world sprite bounds → screen → panel projection.
            //   • CompanionAssign: overlay-driven two-state sequencing — first visible crew
            //     배치 button, or the 동료 배치 tab when the companions panel is not yet open.
            //   • every other stage: panel-wide Q(name) element bound → ToLocal(worldBound).
            // null → fail closed (full-screen dim, no highlight) on every path.
            VisualElement target = null;
            Rect? holeLocal = null;
            if (stage == TutorialGuideStage.ProduceFacility)
            {
                holeLocal = ResolveWorldFacilityLocalRect();
            }
            else if (stage == TutorialGuideStage.CompanionAssign)
            {
                holeLocal = ResolveCompanionAssignLocalRect();
            }
            else if (stage == TutorialGuideStage.HireButton)
            {
                holeLocal = ResolveHireButtonLocalRect();
            }
            else if (stage == TutorialGuideStage.MarketQtyConfirm)
            {
                holeLocal = ResolveMarketQtyConfirmLocalRect();
            }
            else
            {
                target = ResolveVisible(currentTargetName);
                if (target != null)
                {
                    if (stage == TutorialGuideStage.FacilityCard && !scrolledToCard)
                    {
                        ScrollIntoView(target);
                        scrolledToCard = true;
                    }
                    holeLocal = ToLocal(target.worldBound);
                }
                else if (stage == TutorialGuideStage.ProduceButton)
                {
                    // Self-heal (AC7): produce-btn-{No} is unresolved. Two causes, disambiguated by
                    // the grace clock set in OnStageChanged on ProduceButton entry:
                    //   • TARGET facility's popup just opened — its recipe rows (and the button) are
                    //     still building/laying out. Transient: resolves within a tick or two. During
                    //     the grace, leave holeLocal null (fail-closed dim) so the highlight does NOT
                    //     flash back onto the world facility every time the popup opens.
                    //   • a DIFFERENT facility's popup is open — its rows never contain the target
                    //     recipe, so the button NEVER resolves here. Past the grace, revert to the
                    //     world-facility highlight so the guide keeps pointing the player at the right
                    //     facility until ITS popup is open (makes a wrong-facility popup harmless).
                    if (Time.unscaledTime - produceButtonEnteredTime
                        >= ProduceButtonFacilityFallbackGraceSeconds)
                    {
                        holeLocal = ResolveWorldFacilityLocalRect();
                    }
                }
            }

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
            }

            if (holeLocal != null)
            {
                PlaceHighlight(Pad(holeLocal.Value, pad));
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

        // Projects the target facility's WORLD sprite bounds into root-local panel space for the
        // ProduceFacility stage — the one genuinely new resolution path (a placed facility is a
        // world sprite, not a UXML element, so Q(name) cannot reach it). Returns null (→ fail
        // closed) when the scene spawner is gone (between scenes), no placed facility of the
        // target No is resolvable, or no world camera exists. Re-run every 50 ms poll tick, so
        // the rect tracks the facility as the camera moves (AC4).
        private Rect? ResolveWorldFacilityLocalRect()
        {
            int facilityNo = guideState.TargetFacilityNo.Value;
            if (facilityNo == 0
                || !facilityLocator.TryGetFacilityWorldBounds(new FacilityNo(facilityNo), out Bounds b))
            {
                return null;
            }
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            if (cam == null || root.panel == null)
            {
                return null;
            }

            // World→panel via RuntimePanelUtils.CameraTransformWorldToPanel — the purpose-built API
            // that projects a world point onto the panel (camera projection + panel scaling + the
            // screen-Y-up → panel-Y-down flip, all handled internally) and returns panel-root space.
            // Project the 4 XY corners of the sprite's world AABB and take their min/max: an
            // orthographic iso camera keeps the AABB axis-aligned on screen, but projecting corners
            // (not center±extents) stays correct under any projection and is cheap. ToLocal then maps
            // the panel-root rect into the overlay root's local space — the same final transform every
            // named-element rect goes through, so the hole/ring math is identical downstream.
            Vector3 min = b.min;
            Vector3 max = b.max;
            float xMin = float.MaxValue;
            float yMin = float.MaxValue;
            float xMax = float.MinValue;
            float yMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                // The 4 footprint+sprite XY corners; z held at the bounds center — the sprite is a
                // flat billboard on the iso plane.
                var corner = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    b.center.z);
                Vector2 panelPt = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, corner, cam);
                if (panelPt.x < xMin) { xMin = panelPt.x; }
                if (panelPt.x > xMax) { xMax = panelPt.x; }
                if (panelPt.y < yMin) { yMin = panelPt.y; }
                if (panelPt.y > yMax) { yMax = panelPt.y; }
            }
            if (float.IsNaN(xMin) || xMax <= xMin || yMax <= yMin)
            {
                return null;
            }
            return ToLocal(Rect.MinMaxRect(xMin, yMin, xMax, yMax));
        }

        // CompanionAssign two-state resolution (called every 50 ms poll from UpdateLayout).
        // The companions panel visibility is View-internal state (SwitchTab) that the step
        // cannot read (CLIENT_RULE §13 — a step must never read Views), so the overlay infers
        // it from element visibility instead:
        //   Primary:  the FIRST element with class production-popup__btn-assign that does NOT
        //             carry the --assigned modifier (the unassign "배치 해제" variant). The
        //             --assigned modifier is added in ProductionPopupView.CreateCrewRow when
        //             the crew is already assigned here — that crew is NOT the target (the step
        //             only enters CompanionAssign when crewAssigned==false). Excluding it is a
        //             correctness guard: targeting the first UN-assigned row's 배치 button, not
        //             a 배치 해제 button that would remove the existing crew instead of adding one.
        //             worldBound must have real size — a button inside the hidden companions panel
        //             (display:none) reports near-zero width, so it is correctly skipped here and
        //             the tab fallback fires until the panel is opened.
        //   Fallback: production-popup__tab-companions — highlighted when no visible unassigned
        //             배치 button exists (companions panel not yet open).
        // Returning null (both unresolved) → fail closed (full-screen dim, no highlight).
        // The 50 ms poll auto-advances: player taps tab → panel shows → first visible unassigned
        // button appears → highlight switches on the next tick. No extra subscription needed.
        private Rect? ResolveCompanionAssignLocalRect()
        {
            if (root.panel == null)
            {
                return null;
            }
            // Walk all elements with the btn-assign class; pick the FIRST visible one that is
            // NOT the --assigned (unassign/"배치 해제") variant. UQueryBuilder.ForEach avoids
            // allocating a list; the early-exit guard keeps it O(first match).
            VisualElement firstVisible = null;
            root.panel.visualTree.Query<VisualElement>(className: "production-popup__btn-assign")
                .ForEach(el =>
                {
                    if (firstVisible != null)
                    {
                        return;
                    }
                    // Skip the "배치 해제" (unassign) variant — it carries the --assigned modifier
                    // and would remove an existing crew rather than assign a new one.
                    if (el.ClassListContains("production-popup__btn-assign--assigned"))
                    {
                        return;
                    }
                    if (el.resolvedStyle.display != DisplayStyle.None
                        && el.worldBound.width >= 0.5f
                        && !float.IsNaN(el.worldBound.width))
                    {
                        firstVisible = el;
                    }
                });
            if (firstVisible != null)
            {
                return ToLocal(firstVisible.worldBound);
            }
            // Companions panel not yet open — highlight the tab so the player opens it.
            VisualElement tab = ResolveVisible("production-popup__tab-companions");
            return tab != null ? ToLocal(tab.worldBound) : (Rect?)null;
        }

        // MQ5 HireButton resolution (called every 50 ms poll from UpdateLayout). The inn popup's
        // 고용하기 buttons share the class inn-popup__btn-hire (one per card) with no unique name, so
        // resolve the FIRST genuinely-visible one — mirroring ResolveCompanionAssignLocalRect. Empty
        // card slots stay display:flex but visibility:Hidden (real worldBound), so the size check
        // alone is not enough; the visibility check excludes them. The tutorial inn holds one crew in
        // the left card, so the first visible hire button is the tutorial crew's. Returns null (→ fail
        // closed) when the popup is not built yet / no visible hire button (e.g. inn still loading).
        private Rect? ResolveHireButtonLocalRect()
        {
            if (root.panel == null)
            {
                return null;
            }
            VisualElement firstVisible = null;
            root.panel.visualTree.Query<VisualElement>(className: "inn-popup__btn-hire")
                .ForEach(el =>
                {
                    if (firstVisible != null)
                    {
                        return;
                    }
                    if (el.resolvedStyle.display != DisplayStyle.None
                        && el.resolvedStyle.visibility == Visibility.Visible
                        && el.worldBound.width >= 0.5f
                        && !float.IsNaN(el.worldBound.width))
                    {
                        firstVisible = el;
                    }
                });
            return firstVisible != null ? ToLocal(firstVisible.worldBound) : (Rect?)null;
        }

        // MQ6 MarketQtyConfirm two-state resolution (called every 50 ms poll from UpdateLayout). The
        // quantity popup's qty value is View-internal state the step cannot read (CLIENT_RULE §13), so
        // the overlay self-sequences from element state, mirroring ResolveCompanionAssignLocalRect:
        //   ×10 chip NOT active (qty != 10) → highlight the ×10 chip (item-quantity-popup__chip-10) so
        //                                     the player taps it to set qty = 10 (= MQ6 QuestCount).
        //   ×10 chip active (--on, qty == 10) → highlight the 구매(confirm) button
        //                                     (item-quantity-popup__buy) so the player buys 10.
        // The 50 ms poll auto-advances: tap ×10 → chip gains --on → next tick switches to 구매. Returns
        // null (→ fail closed) when neither resolves (popup not built yet / chip missing).
        private Rect? ResolveMarketQtyConfirmLocalRect()
        {
            VisualElement chip = ResolveVisible("item-quantity-popup__chip-10");
            if (chip == null)
            {
                return null;
            }
            // qty == 10 once the ×10 chip carries the --on active modifier (RenderChipsActive). Until
            // then keep pointing at the chip; after, point at 구매(confirm).
            if (chip.ClassListContains("item-quantity-popup__chip--on"))
            {
                VisualElement confirm = ResolveVisible("item-quantity-popup__buy");
                if (confirm != null)
                {
                    return ToLocal(confirm.worldBound);
                }
            }
            return ToLocal(chip.worldBound);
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

        // Hides every highlight-path element (the 4 hole strips + ring + finger). Used when
        // entering FleetTraveling, which renders a full-screen block + message instead of a hole.
        private void HideHighlightElements()
        {
            SetStrip(stripTop, 0, 0, 0, 0);
            SetStrip(stripBottom, 0, 0, 0, 0);
            SetStrip(stripLeft, 0, 0, 0, 0);
            SetStrip(stripRight, 0, 0, 0, 0);
            if (ring != null)
            {
                ring.style.display = DisplayStyle.None;
            }
            if (finger != null)
            {
                finger.style.display = DisplayStyle.None;
            }
        }

        // Toggles the MQ3 FleetTraveling block + message. The block is pickable (swallows all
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

        // Anchors the fast-travel label's reference point at panel-mid-width, 2/3 panel-height —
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
