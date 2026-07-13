using FS1.Cms;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Tutorial
{
    // Render-only overlay for the MQ1 guided-build tutorial (CLIENT_RULE §13). Subscribes
    // binder-style to IReadOnlyTutorialGuideState (the MainView/IInteractionState precedent —
    // no ViewModel: there is zero presentation logic beyond Stage → geometry). This view owns the
    // Stage → target ELEMENT NAME mapping and the per-stage target resolution (named element,
    // world-facility projection, companion/hire/qty two-state sequencing), then funnels a resolved
    // root-local Rect? + a BLOCKING GuideOverlayMode into the shared GuideOverlayRenderer, which
    // does all the painting (strips/hole/chrome/ring/finger/travel). The tutorial always requests a
    // blocking mode.
    //
    // This same overlay ALSO drives the non-blocking MainQuestGuide hint (the quest-tap contextual
    // highlight): a dedicated OnGuideStageChanged handler + its OWN guide poll, each gated by a hard
    // tutorial-precedence guard whose first line short-circuits while ANY TutorialGuideStage is live
    // (AC-12) — so the tutorial path renders byte-identically and never crosses the guide. The guide
    // requests GuideOverlayMode.DismissableHint (same hole geometry, but off-target strip taps
    // dismiss via IMainQuestGuideService.Dismiss), engages NO IGameplayInputBlockState, and — being
    // all UI Toolkit — must NEVER read Mouse.current / Pointer.current (CLIENT_RULE §10.13; there is
    // no world-tap path in this feature). Root visibility is a SINGLE folded writer shared by both
    // flows (ApplyRootVisibility: hidden ⟺ both idle); the poll drivers are per-flow so neither
    // teardown stomps the other.
    //
    // Targets are resolved panel-wide (root.panel.visualTree.Q) every poll tick (50 ms): tray-open
    // animation, late-created elements and resolution changes all self-heal; an unresolved target in
    // hole mode fails CLOSED (full-screen dim, no highlight, in the renderer) so a missing element
    // can never leave input unblocked. The Stage → name mapping lives here, not in the App State,
    // so the state stays UI-agnostic.
    [RequireComponent(typeof(UIDocument))]
    public sealed class TutorialGuideOverlayView : MonoBehaviour
    {
        // 50 ms: fast enough that mask geometry visually tracks the tray slide-in, slow
        // enough to be free (a handful of Q calls + rect math).
        private const long PollIntervalMs = 50;
        // Breathing room between the target's bound and the dim edge, so the highlight
        // never visually clips the button it is presenting.
        private const float HolePaddingPx = 6f;
        // BuildCategoryTab points at the narrow 보관 tab; 6 px bleeds into the adjacent
        // Infra tab making it accidentally clickable — use a tighter value.
        private const float CategoryTabHolePaddingPx = 2f;

        // Grace before the ProduceButton→world-facility fallback (UpdateLayout) is allowed to fire.
        // ResolveStage flips to ProduceButton the instant the production popup is detected open, but
        // the target recipe's produce-btn-{No} element is built + laid out a tick or two later. Without
        // this grace the overlay flashes the world-facility highlight on every popup open. Only a
        // genuinely WRONG facility's popup — whose rows never contain the target recipe, so the button
        // never resolves — stays unresolved past the grace and earns the self-healing facility
        // highlight. Slightly longer than the popup open animation (UI_RULE: 0.2–0.3s).
        private const float ProduceButtonFacilityFallbackGraceSeconds = 0.35f;

        [SerializeField] private VectorImage pulseRingImage;
        [SerializeField] private Texture2D fingerPointerImage;

        private IReadOnlyTutorialGuideState tutorialGuideState;
        // The non-blocking MainQuestGuide hint state (read-only) + its service. The service is
        // OUTGOING-only: the overlay calls Dismiss(); nothing calls INTO the overlay. Both are
        // strictly subordinate to the tutorial — every guide-side entry short-circuits while any
        // tutorial stage is live.
        private IReadOnlyMainQuestGuideState mainQuestGuideState;
        private IMainQuestGuideService mainQuestGuideService;
        // Project-scoped bridge to the scene-scoped FacilitySpawner (replaces FacilitySpawner.Current);
        // fails closed (false) between scenes when no spawner is registered.
        private IReadOnlyHomesteadFacilityLocator facilityLocator;

        private VisualElement root;
        private GuideOverlayRenderer overlayRenderer;
        // The TUTORIAL's poll DRIVER (this view owns it); the renderer owns the pulse/bob animation
        // schedules.
        private IVisualElementScheduledItem pollSchedule;
        // The GUIDE flow's OWN poll driver — separate from pollSchedule so a tutorial teardown never
        // pauses a live guide's poll and vice-versa (per-flow schedule ownership). Started/paused by
        // guide stage alone.
        private IVisualElementScheduledItem guidePollSchedule;
        // The element the terminal-tap PointerUp is currently registered on (a highlighted TERMINAL
        // guide button: 모두 획득 / 전량 하역 / 동료 배치 탭 / 영토 확장). null when the current guide
        // stage is not a tap-to-end terminal. Tracked so the handler moves/clears cleanly as the
        // resolved target or stage changes.
        private VisualElement terminalTapTarget;
        private string currentTargetName;
        // One ScrollTo per FacilityCard entry — keeps the 밭 card inside the tray's
        // horizontal ScrollView viewport without fighting the user every poll tick.
        private bool scrolledToCard;
        // Set in OnStageChanged on entry to ProduceButton; the world-facility fallback in
        // UpdateLayout is suppressed until ProduceButtonFacilityFallbackGraceSeconds elapses, so the
        // correct facility's popup-open transient never flashes the highlight onto the world facility.
        private float produceButtonEnteredTime;
        // [MQ1DBG] Change-detection for the EditConfirm coverage log (avoids 50 ms poll spam).
        private string lastEditConfirmDbgSig;

        [Inject]
        public void Construct(
            IReadOnlyTutorialGuideState tutorialGuideState,
            IReadOnlyHomesteadFacilityLocator facilityLocator,
            IReadOnlyMainQuestGuideState mainQuestGuideState,
            IMainQuestGuideService mainQuestGuideService)
        {
            this.tutorialGuideState = tutorialGuideState;
            this.facilityLocator = facilityLocator;
            this.mainQuestGuideState = mainQuestGuideState;
            this.mainQuestGuideService = mainQuestGuideService;
        }

        private void Start()
        {
            if (tutorialGuideState == null)
            {
                Debug.LogError("[TutorialGuideOverlayView] Not VContainer-injected.");
                enabled = false;
                return;
            }
            CacheElements();
            tutorialGuideState.Stage.ValueChanged += OnStageChanged;
            mainQuestGuideState.Stage.ValueChanged += OnGuideStageChanged;
            // Prime both flows from their current stage. Tutorial first so the folded root writer
            // sees the tutorial's base state; the guide handler's precedence guard defers to it.
            OnStageChanged(tutorialGuideState.Stage.Value);
            OnGuideStageChanged(mainQuestGuideState.Stage.Value);
        }

        private void OnDestroy()
        {
            if (tutorialGuideState != null)
            {
                tutorialGuideState.Stage.ValueChanged -= OnStageChanged;
            }
            if (mainQuestGuideState != null)
            {
                mainQuestGuideState.Stage.ValueChanged -= OnGuideStageChanged;
            }
            // Release any terminal-tap handler still bound to a resolved target.
            UpdateTerminalTapHandler(MainQuestGuideStage.None, null);
        }

        // Resolve the overlay root and build the shared renderer once (DialogueOverlayView pattern —
        // UIDocument roots can be rebuilt, so resolve lazily rather than assuming Awake-time validity).
        private void CacheElements()
        {
            if (overlayRenderer != null)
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
            // DismissRequested → IMainQuestGuideService.Dismiss(): a DismissableHint off-target
            // strip tap ends the guide. Inert in every blocking mode (the renderer arms it only
            // while DismissableHint is the active mode), so the tutorial's masks never dismiss.
            overlayRenderer = new GuideOverlayRenderer(
                root, pulseRingImage, fingerPointerImage, () => mainQuestGuideService.Dismiss());
        }

        private void OnStageChanged(TutorialGuideStage stage)
        {
            CacheElements();
            Debug.Log($"[MQ1DBG] overlay OnStageChanged -> {stage} (root={(root == null ? "null" : "ok")})");
            if (root == null)
            {
                return;
            }

            if (stage == TutorialGuideStage.None)
            {
                // Folded writer, not a direct root-hide: a tutorial teardown must never stomp a
                // live guide's root (it stays shown while the guide is non-None).
                ApplyRootVisibility();
                pollSchedule?.Pause();
                overlayRenderer.Hide();
                scrolledToCard = false;
                // Tutorial → guide handoff: if a guide stage went live WHILE a tutorial was
                // masking (its handler short-circuited on the precedence guard), nothing else
                // re-enters the guide path — the Hide() above would leave a live guide with a
                // shown root but no paint, no dismiss surface, and no poll. Re-kick it now that
                // the guard passes; a None guide stage makes this a no-op.
                OnGuideStageChanged(mainQuestGuideState.Stage.Value);
                return;
            }

            if (stage != TutorialGuideStage.FacilityCard)
            {
                scrolledToCard = false;
            }
            // FleetTraveling is the "block everything + message" state — it has no highlight target,
            // so it does NOT go through the strip/ring/finger highlight path. Show the full-screen
            // travel block + centered message instead, hide the highlight machinery, and skip the
            // pulse/bob schedules (nothing to track). The poll keeps running but UpdateLayout
            // early-returns for this stage, so it is inert.
            if (stage == TutorialGuideStage.FleetTraveling)
            {
                currentTargetName = null;
                ApplyRootVisibility();
                overlayRenderer.ApplyTravel(true);
                return;
            }

            // Leaving FleetTraveling for a highlight stage: hide the travel overlay first.
            overlayRenderer.ApplyTravel(false);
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
            overlayRenderer.HideRingAndFinger();
            ApplyRootVisibility();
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
                    EConstructCategory buildCat = tutorialGuideState.TargetBuildCategory.Value;
                    return buildCat == EConstructCategory.None
                        ? "bottom-tray-tab-storage"
                        : "bottom-tray-tab-" + (int)buildCat;
                case TutorialGuideStage.FacilityCard:
                    // The step publishes TargetFacilityNo BEFORE the stage, so this is set.
                    return "bottom-tray-card-" + tutorialGuideState.TargetFacilityNo.Value;
                case TutorialGuideStage.EditConfirm:
                    return "facility-edit-actionbar__ok";
                case TutorialGuideStage.CloseTray:
                    // The tray's back/collapse button (« at the tray's left edge).
                    return "main-hud__bottom-tray-back";
                case TutorialGuideStage.ClaimReward:
                case TutorialGuideStage.PortClaimReward:
                    // The whole quest section — clicking it claims when Completable. PortClaimReward
                    // is a distinct stage value (MQ5-final, in PortScene) that targets the SAME
                    // element; it exists only so the MQ1/MQ2 Homestead Dispose backstop cannot stomp
                    // the Port claim stage on the Homestead→Port handoff (see TutorialGuideStage).
                    return "main-hud__quest";
                case TutorialGuideStage.ProduceButton:
                    // The target recipe's 생산 button, named produce-btn-{ProductionNo} in
                    // ProductionPopupView.CreateRecipeRow. The step publishes TargetProductionNo
                    // before this stage, so the value is set when this resolves.
                    return "produce-btn-" + tutorialGuideState.TargetProductionNo.Value;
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
                    // Homestead for Ocean, ending the MQ5 Homestead half.
                    return "main-hud__ocean-button";
                case TutorialGuideStage.PortListButton:
                    // Ocean port-list button (OceanBottomButtonsSection) — opens the bottom tray in
                    // PortList mode so the player can pick the target port's card.
                    return "main-hud__port-list-button";
                case TutorialGuideStage.PortCard:
                    // The bottom-tray PortList card for the target port. The step publishes
                    // TargetPortNo before this stage, so the value is set when this resolves.
                    // Matches BottomTraySection.PortCardName(port.No).
                    return "bottom-tray-port-card-" + tutorialGuideState.TargetPortNo.Value;
                case TutorialGuideStage.MoveButton:
                    // The open port popup's 이동 button (PortPopupView.actionButton, Move mode).
                    // The step only enters this stage when the TARGET port's popup is open, so a
                    // plain Q(name) is correct — no per-port disambiguation needed at the overlay.
                    return "port-popup__action-button";
                case TutorialGuideStage.InnButton:
                    // Port 여관 building button (PortHudView). Clicking it opens the Inn view, which
                    // satisfies the EnterInn tracking and auto-finishes MQ6. Lives on PortHudView's
                    // UIDocument (sortingOrder -1) but resolves panel-wide like every other target;
                    // the hole lets the click reach that lower document.
                    return "port-hud__building--inn";
                case TutorialGuideStage.InnPopupClose:
                    // The inn popup's 닫기 button — highlighted after the crew is hired so the player
                    // closes the popup before claiming the MQ7 reward at the quest section.
                    return "inn-popup__close";
                case TutorialGuideStage.MarketButton:
                    // Port 교역소(market) building button (PortHudView). Clicking it opens the Market popup.
                    return "port-hud__building--trade";
                case TutorialGuideStage.MarketBuyItem:
                    // The TARGET item's 구매 button, named market-buy-btn-{itemNo} in
                    // MarketPopupView.CreateBuyItemRow. The step publishes TargetItemNo (MQ8
                    // ConditionValue1) before this stage, so the value is set when this resolves.
                    return "market-buy-btn-" + tutorialGuideState.TargetItemNo.Value;
                case TutorialGuideStage.MarketPopupClose:
                    // The Market popup's 닫기(✕) button — highlighted after the cargo target is met so
                    // the player closes 교역소 before claiming the MQ8 reward at the quest section.
                    return "market-popup__close";
                case TutorialGuideStage.MarketQtyConfirm:
                    // Two-state overlay sequencing inside the quantity popup (one semantic stage, two
                    // visual sub-states), like CompanionAssign: the ×10 chip until it is active, then the
                    // 구매(confirm) button. Resolved by ResolveMarketQtyConfirmLocalRect in UpdateLayout;
                    // null keeps the Q(name) lookup inert.
                    return null;
                case TutorialGuideStage.HarborButton:
                    // Port 출항소(harbor) button (PortHudView). Clicking it sails to the Ocean scene,
                    // starting the MQ9 귀항 chain.
                    return "port-hud__building--harbor";
                case TutorialGuideStage.ReturnHomeButton:
                    // Ocean 귀항(return-home) button (OceanBottomButtonsSection). Clicking it opens the return-home
                    // confirm popup.
                    return "main-hud__return-home-button";
                case TutorialGuideStage.ReturnHomeConfirm:
                    // The return-home confirm popup's 확인 button (ConfirmPopupView). The MQ9 Ocean step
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
            overlayRenderer.EnsureAnimation();
        }

        private void UpdateLayout()
        {
            TutorialGuideStage stage = tutorialGuideState.Stage.Value;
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

            // Resolve the target's hole rect in root-local space. Four sources, ONE downstream
            // path (the renderer's hole/highlight) so all MQ2 stages reuse the exact MQ1 visuals —
            // only where the rect comes from differs:
            //   • ProduceFacility: world sprite bounds → screen → panel projection.
            //   • CompanionAssign: overlay-driven two-state sequencing — first visible crew
            //     배치 button, or the 동료 배치 tab when the companions panel is not yet open.
            //   • HireButton / MarketQtyConfirm: first-visible / two-state popup sequencing.
            //   • every other stage: panel-wide Q(name) element bound → ToLocal(worldBound).
            // null → fail closed (full-screen dim, no highlight) on every path.
            VisualElement target = null;
            Rect? holeLocal = null;
            if (stage == TutorialGuideStage.ProduceFacility)
            {
                holeLocal = ResolveWorldFacilityLocalRect(tutorialGuideState.TargetFacilityNo.Value);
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
                target = overlayRenderer.ResolveVisible(currentTargetName);
                if (target != null)
                {
                    if (stage == TutorialGuideStage.FacilityCard && !scrolledToCard)
                    {
                        GuideOverlayRenderer.ScrollIntoView(target);
                        scrolledToCard = true;
                    }
                    holeLocal = overlayRenderer.ToLocal(target.worldBound);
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
                        holeLocal = ResolveWorldFacilityLocalRect(tutorialGuideState.TargetFacilityNo.Value);
                    }
                }
            }

            if (stage == TutorialGuideStage.EditConfirm)
            {
                // [MQ1DBG] Coverage snapshot on EditConfirm (change-detected so the 50 ms poll
                // doesn't spam). Shows the full-screen seed, whether OK/rotation resolved, root
                // visibility, and root worldBound — enough to see if the chrome block is real.
                bool rootHidden = root.ClassListContains("hidden");
                DisplayStyle rootDisp = root.resolvedStyle.display;
                bool okVis = overlayRenderer.ResolveVisible("facility-edit-actionbar__ok") != null;
                bool rotVis = overlayRenderer.ResolveVisible("facility-edit-actionbar__rotation") != null;
                string sig = $"EditConfirm root={rootBound} hidden={rootHidden} disp={rootDisp} "
                    + $"ok={okVis} rot={rotVis} hole={holeLocal}";
                if (sig != lastEditConfirmDbgSig)
                {
                    lastEditConfirmDbgSig = sig;
                    Debug.Log("[MQ1DBG] overlay UpdateLayout " + sig);
                }
                // Chrome mode: full-screen block minus the OK + rotation holes, ring/finger on the
                // live OK button (holeLocal above). rootBound seeds the full-screen coverage.
                overlayRenderer.ApplyChrome(holeLocal, rootBound, pad);
            }
            else
            {
                // Tutorial always requests a BLOCKING hole mode.
                overlayRenderer.ApplyHole(holeLocal, rootBound, pad, GuideOverlayMode.BlockingHole);
            }
        }

        // Projects the target facility's WORLD sprite bounds into root-local panel space for the
        // ProduceFacility stage — the one genuinely new resolution path (a placed facility is a
        // world sprite, not a UXML element, so Q(name) cannot reach it). Returns null (→ fail
        // closed) when the scene spawner is gone (between scenes), no placed facility of the
        // target No is resolvable, or no world camera exists. Re-run every 50 ms poll tick, so
        // the rect tracks the facility as the camera moves (AC4).
        private Rect? ResolveWorldFacilityLocalRect(int facilityNo)
        {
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
            return overlayRenderer.ToLocal(Rect.MinMaxRect(xMin, yMin, xMax, yMax));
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
                return overlayRenderer.ToLocal(firstVisible.worldBound);
            }
            // Companions panel not yet open — highlight the tab so the player opens it.
            VisualElement tab = overlayRenderer.ResolveVisible("production-popup__tab-companions");
            return tab != null ? overlayRenderer.ToLocal(tab.worldBound) : (Rect?)null;
        }

        // MQ7 HireButton resolution (called every 50 ms poll from UpdateLayout). The inn popup's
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
            return firstVisible != null ? overlayRenderer.ToLocal(firstVisible.worldBound) : (Rect?)null;
        }

        // MQ8 MarketQtyConfirm two-state resolution (called every 50 ms poll from UpdateLayout). The
        // quantity popup's qty value is View-internal state the step cannot read (CLIENT_RULE §13), so
        // the overlay self-sequences from element state, mirroring ResolveCompanionAssignLocalRect:
        //   ×10 chip NOT active (qty != 10) → highlight the ×10 chip (item-quantity-popup__chip-10) so
        //                                     the player taps it to set qty = 10 (= MQ8 QuestCount).
        //   ×10 chip active (--on, qty == 10) → highlight the 구매(confirm) button
        //                                     (item-quantity-popup__buy) so the player buys 10.
        // The 50 ms poll auto-advances: tap ×10 → chip gains --on → next tick switches to 구매. Returns
        // null (→ fail closed) when neither resolves (popup not built yet / chip missing).
        private Rect? ResolveMarketQtyConfirmLocalRect()
        {
            VisualElement chip = overlayRenderer.ResolveVisible("item-quantity-popup__chip-10");
            if (chip == null)
            {
                return null;
            }
            // qty == 10 once the ×10 chip carries the --on active modifier (RenderChipsActive). Until
            // then keep pointing at the chip; after, point at 구매(confirm).
            if (chip.ClassListContains("item-quantity-popup__chip--on"))
            {
                VisualElement confirm = overlayRenderer.ResolveVisible("item-quantity-popup__buy");
                if (confirm != null)
                {
                    return overlayRenderer.ToLocal(confirm.worldBound);
                }
            }
            return overlayRenderer.ToLocal(chip.worldBound);
        }

        // Single folded writer of the overlay root's `hidden` class (HUD_COMPOSITION
        // single-writer rule). Both flows share this one root; either being live must keep it
        // shown, so a tutorial teardown (Stage → None) can never stomp a live guide and
        // vice-versa. hidden ⟺ BOTH flows idle. This is the ONLY place the tutorial path reads
        // guide state — the rest of the tutorial path is byte-identical to a guide-free build.
        private void ApplyRootVisibility()
        {
            if (root == null)
            {
                return;
            }
            bool hidden = tutorialGuideState.Stage.Value == TutorialGuideStage.None
                && mainQuestGuideState.Stage.Value == MainQuestGuideStage.None;
            root.EnableInClassList("hidden", hidden);
        }

        // Dedicated guide-flow stage handler (STRUCTURAL tutorial-precedence guard). Subscribed
        // to MainQuestGuideState.Stage. First line: while any tutorial stage is live NO guide
        // code runs (AC-12), so the tutorial's OnStageChanged/UpdateLayout path renders
        // byte-identically and the two flows never cross. Past the guard it mirrors the tutorial's
        // stage entry: place the hole IMMEDIATELY on stage publish (not only on the next 50 ms
        // guide-poll tick) so the moved-target window never grows, then let the guide poll track.
        private void OnGuideStageChanged(MainQuestGuideStage stage)
        {
            if (tutorialGuideState.Stage.Value != TutorialGuideStage.None)
            {
                return;
            }
            CacheElements();
            if (root == null)
            {
                return;
            }
            if (stage == MainQuestGuideStage.None)
            {
                // Guide idle: stop the guide's OWN poll + hide the renderer; the folded writer
                // hides the root only if the tutorial is idle too. Also release any terminal-tap
                // handler (the guide ended — via a terminal tap, an off-target dismiss, or quest
                // completion).
                guidePollSchedule?.Pause();
                overlayRenderer.Hide();
                UpdateTerminalTapHandler(MainQuestGuideStage.None, null);
                ApplyRootVisibility();
                return;
            }
            // Suppress the ring/finger until the immediate layout places them (mirrors the
            // tutorial stage entry) so they never flash at their default (top-left) position.
            overlayRenderer.HideRingAndFinger();
            ApplyRootVisibility();
            UpdateGuideLayout();
            EnsureGuideSchedules();
        }

        // The guide's polled layout pass — driven by guidePollSchedule (its OWN 50 ms driver,
        // never the tutorial's pollSchedule). First line is the precedence guard again (AC-12):
        // while any tutorial stage is live the guide paints nothing. Resolves the current guide
        // stage's target element panel-wide and paints a DismissableHint hole: the hole is
        // uncovered so the on-target tap passes THROUGH to the real button below, while an
        // off-target strip pick dismisses (renderer's dismissRequested → Dismiss). Unresolved /
        // zero-size fails CLOSED to a full-screen dim (same as the tutorial) but STILL in
        // DismissableHint mode, so a strip tap still dismisses. No IGameplayInputBlockState and no
        // Mouse.current / Pointer.current read anywhere on this path — it is all UI Toolkit
        // (CLIENT_RULE §10.13; there is no world-tap in this feature).
        private void UpdateGuideLayout()
        {
            if (tutorialGuideState.Stage.Value != TutorialGuideStage.None)
            {
                return;
            }
            MainQuestGuideStage stage = mainQuestGuideState.Stage.Value;
            if (stage == MainQuestGuideStage.None || root == null)
            {
                return;
            }
            Rect rootBound = root.worldBound;
            if (float.IsNaN(rootBound.width) || rootBound.width < 1f)
            {
                // Layout not ready this tick — keep previous geometry (next tick heals).
                return;
            }
            // CategoryTab points at the narrow 보관/category tab; the wider pad bleeds into the
            // adjacent tab, so use the tighter value there (mirrors the tutorial).
            float pad = stage == MainQuestGuideStage.CategoryTab
                ? CategoryTabHolePaddingPx
                : HolePaddingPx;
            Rect? holeLocal;
            if (stage == MainQuestGuideStage.ProductionFacility
                || stage == MainQuestGuideStage.GoverFacility)
            {
                // A placed world facility is not a UXML element — project its world sprite bounds
                // to panel space (keyed by the guide's TargetFacilityNo), same path the tutorial's
                // ProduceFacility uses. Null → fail closed (full-screen dim). World-facility stages
                // are never tap-to-end terminals (they advance when the popup opens).
                holeLocal = ResolveWorldFacilityLocalRect(mainQuestGuideState.TargetFacilityNo.Value);
                UpdateTerminalTapHandler(stage, null);
            }
            else
            {
                VisualElement target = overlayRenderer.ResolveVisible(GuideTargetNameFor(stage));
                holeLocal = target != null
                    ? overlayRenderer.ToLocal(target.worldBound)
                    : (Rect?)null;
                // For a TERMINAL button stage, bind a PointerUp on the resolved target so tapping it
                // (through the hole) ends the guide; a no-op for advancing stages.
                UpdateTerminalTapHandler(stage, target);
            }
            overlayRenderer.ApplyHole(holeLocal, rootBound, pad, GuideOverlayMode.DismissableHint);
        }

        // Create (once) or resume the guide's OWN poll driver, then ensure the shared pulse/bob
        // animation. Kept separate from the tutorial's EnsureSchedules so the two poll drivers are
        // never entangled (per-flow schedule ownership).
        private void EnsureGuideSchedules()
        {
            if (guidePollSchedule == null)
            {
                guidePollSchedule = root.schedule.Execute(UpdateGuideLayout).Every(PollIntervalMs);
            }
            else
            {
                guidePollSchedule.Resume();
            }
            overlayRenderer.EnsureAnimation();
        }

        // Guide stages whose highlighted target is a TERMINAL button: tapping it (through the hole)
        // means the guided action was taken, so the guide must END on that tap rather than persist
        // until the quest/state settles (harvest/unload keep the quest active for a server
        // roundtrip; the 동료 배치 tab and 영토 확장 button leave no App-State signal at all, so the
        // resolver would otherwise keep re-highlighting). Advancing stages (construct → category,
        // 창고 button → 모두 하역, facility → 생산, etc.) are NOT here — their tap changes App State and
        // the controller's resolver advances naturally.
        private static bool IsTerminalTapStage(MainQuestGuideStage stage)
        {
            return stage == MainQuestGuideStage.HarvestAllButton
                || stage == MainQuestGuideStage.UnloadAllButton
                || stage == MainQuestGuideStage.CrewCategory
                || stage == MainQuestGuideStage.ExpandTileButton;
        }

        // (Re)bind the terminal-tap PointerUp to the resolved target for terminal stages; unbind
        // otherwise. Tracks the element it registered on so a target change / stage change / guide
        // end cleanly moves or removes the handler (idempotent when the desired target is unchanged).
        private void UpdateTerminalTapHandler(MainQuestGuideStage stage, VisualElement target)
        {
            VisualElement desired = IsTerminalTapStage(stage) ? target : null;
            if (ReferenceEquals(desired, terminalTapTarget))
            {
                return;
            }
            if (terminalTapTarget != null)
            {
                terminalTapTarget.UnregisterCallback<PointerUpEvent>(OnTerminalTargetTapped);
            }
            terminalTapTarget = desired;
            if (terminalTapTarget != null)
            {
                terminalTapTarget.RegisterCallback<PointerUpEvent>(OnTerminalTargetTapped);
            }
        }

        // The highlighted terminal button was tapped (through the hole) — the guided action was
        // taken, so end the guide. The button's own click still fires (harvest / unload / open the
        // 동료 배치 panel / expand); this only ends the hint, and is a COMPLETION not a user dismiss
        // (NotifyStepButtonTapped does not raise GuideDismissed).
        private void OnTerminalTargetTapped(PointerUpEvent evt)
        {
            mainQuestGuideService.NotifyStepButtonTapped();
        }

        // Guide Stage → UXML element-name map (Step h), reusing the SAME element-name strings as
        // the tutorial's TargetNameFor so both flows resolve the identical HUD elements panel-wide
        // via ResolveVisible.
        private string GuideTargetNameFor(MainQuestGuideStage stage)
        {
            switch (stage)
            {
                case MainQuestGuideStage.QuestSection:
                    // The idle auto-trigger's first highlight: the quest section itself. Tapping it
                    // (through the overlay hole) runs the quest section's own OnQuestClicked.
                    return "main-hud__quest";
                case MainQuestGuideStage.ConstructButton:
                    return "main-hud__construct-button";
                case MainQuestGuideStage.CategoryTab:
                    // None = Storage/보관 sentinel (reconnect path) → dedicated element name; any
                    // other category → numeric suffix (mirrors the tutorial CategoryTab map).
                    EConstructCategory buildCat = mainQuestGuideState.TargetBuildCategory.Value;
                    return buildCat == EConstructCategory.None
                        ? "bottom-tray-tab-storage"
                        : "bottom-tray-tab-" + (int)buildCat;
                case MainQuestGuideStage.FacilityCard:
                    return "bottom-tray-card-" + mainQuestGuideState.TargetFacilityNo.Value;
                case MainQuestGuideStage.HomesteadButton:
                    return "main-hud__homestead-button";
                case MainQuestGuideStage.AuctionButton:
                    return "main-hud__auction-button";
                case MainQuestGuideStage.HarvestAllButton:
                    return "main-hud__harvest-all-button";
                case MainQuestGuideStage.StorageButton:
                    return "main-hud__storage-button";
                case MainQuestGuideStage.UnloadAllButton:
                    return "storage-popup__sh-moveall";
                case MainQuestGuideStage.ProduceButton:
                    // The target recipe's 생산 button, named produce-btn-{ProductionNo} in
                    // ProductionPopupView (mirrors the tutorial's ProduceButton map).
                    return "produce-btn-" + mainQuestGuideState.TargetProductionNo.Value;
                case MainQuestGuideStage.CrewCategory:
                    return "production-popup__tab-companions";
                case MainQuestGuideStage.ExpandTileButton:
                    return "gover-popup__expand-button";
                case MainQuestGuideStage.ProductionFacility:
                case MainQuestGuideStage.GoverFacility:
                    // A placed world facility is not a UXML element — resolved by the world→panel
                    // projection path in UpdateGuideLayout, so return null here (like the tutorial's
                    // ProduceFacility).
                    return null;
                default:
                    return null;
            }
        }
    }
}
