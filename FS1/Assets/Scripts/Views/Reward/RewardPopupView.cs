using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Models.Application;
using VContainer;

namespace FS1.Views.Reward
{
    /// <summary>
    /// One acquired-reward line for the reward popup: the item's icon address, localized
    /// name, grade (drives the rarity glow + bar), and amount. Built by the caller (e.g.
    /// MainViewModel from a main-quest row, or the harvest-all aggregate grant) so the popup
    /// itself holds no CMS dependency — any item-acquisition path can construct these and
    /// open the popup.
    ///
    /// <see cref="TypeText"/> and <see cref="Description"/> feed the shared
    /// <see cref="ItemTooltip"/> shown when the card icon is tapped (see
    /// <see cref="BuildList"/> → <see cref="ItemIconView.EnableTooltip"/>). They default to
    /// empty so a call site that has no tooltip data (e.g. an early quest-reward path) keeps
    /// compiling and simply shows a name-only / no tooltip card.
    /// </summary>
    public readonly struct RewardEntry
    {
        public readonly string IconAddress;
        public readonly string Name;
        public readonly EItemGrade Grade;
        public readonly long Amount;
        // Tooltip-only fields (localized CMS text resolved by the caller). Empty = the
        // tooltip simply has no type line / description.
        public readonly string TypeText;
        public readonly string Description;

        public RewardEntry(
            string iconAddress, string name, EItemGrade grade, long amount,
            string typeText = "", string description = "")
        {
            IconAddress = iconAddress;
            Name = name;
            Grade = grade;
            Amount = amount;
            TypeText = typeText;
            Description = description;
        }
    }

    /// <summary>
    /// Reward acquired (보상 획득) popup. A full-screen translucent modal shown at the moment
    /// items are granted (first wired to the main-quest reward claim). Lists the acquired
    /// items as grade-glowing <see cref="ItemIconView"/> cards (background ON — unlike the
    /// storage grid) with the amount inside and the name below, wrapping to multiple rows
    /// when numerous. A 닫기 button at the bottom closes it (backdrop click also closes).
    ///
    /// Parameterized popup: opened via <see cref="OpenPopup(IReadOnlyList{RewardEntry})"/>
    /// through <c>RewardPopupFactory</c>; the entries to show are passed per open.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class RewardPopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";
        private const string LocRewardTitle = "Loc_Reward_Title";
        private const string LocRewardClose = "Loc_Reward_Close";
        // Sunburst rays make one full clockwise turn every 45s — a slow, ambient drift
        // (reward_popup4's 26s felt too fast). Linear, infinite.
        private const float RaysDegreesPerSecond = 360f / 180f;

        // Texture for the rotating rays Image element. Assigned in the prefab Inspector — an
        // Image's texture is a C# property, not a USS one. Rendered via a mesh-based Image (not
        // background-image, which mis-maps its texture under rotation).
        [SerializeField]
        private Texture2D raysTexture;

        private IItemIconService iconService;
        // Gate read by MainQuestFlowService to defer the next quest's start dialogue while this
        // popup is up. MainViewModel sets it true before the claim award (the gate must already
        // be set when the quest advances synchronously inside the claim, before this popup
        // opens); this view clears it on close so the deferred dialogue opens afterward.
        private IRewardPresentationState rewardPresentationState;

        private StrokeFillLabel titleLabel;
        private ScrollView scroll;
        private VisualElement list;
        private Button closeButton;
        // Pointer ids whose press (PointerDown) started on an item card or the scrollbar — the
        // only sub-regions a release must NOT close on. Keyed per-pointer (NOT a shared bool)
        // mirroring ScrollViewDragScroll's per-pointer discipline: a second finger releasing on
        // empty chrome must not close the popup while the first finger is mid-scroll on a card.
        // The release handler consults this to suppress the backdrop-close for a gesture that
        // began on the item content.
        private readonly System.Collections.Generic.HashSet<int> pressStartedOnContent
            = new System.Collections.Generic.HashSet<int>();
        // Rotating sunburst overlay + its scheduled spin driver. The driver runs only while
        // the popup is open (resumed on open, paused on close) to avoid idle ticks.
        private VisualElement rays;
        private Image raysImg;
        private IVisualElementScheduledItem raysRotation;

        private bool elementsQueried;
        // The entries to render on the next OnPopupOpened (set by the parameterized open).
        private IReadOnlyList<RewardEntry> pendingEntries;
        // Cancels in-flight icon loads when the popup closes / re-opens with a new set.
        private CancellationTokenSource iconCts;

        [Inject]
        public void Construct(IItemIconService iconService, IRewardPresentationState rewardPresentationState)
        {
            this.iconService = iconService;
            this.rewardPresentationState = rewardPresentationState;
        }

        /// <summary>Open the popup showing the given acquired rewards.</summary>
        public void OpenPopup(IReadOnlyList<RewardEntry> entries)
        {
            pendingEntries = entries;
            OpenPopup();
        }

        protected override void OnPopupOpened()
        {
            if (!elementsQueried)
            {
                QueryElements();
                if (closeButton != null)
                {
                    closeButton.clicked += RequestClose;
                }
                // Mouse drag-to-scroll on the item area (UI_TOOLKIT.md §3 — mandatory on every
                // ScrollView). Registered ONCE here: a drag past the 8px threshold captures the
                // pointer and StopPropagation()s its PointerUp, so the backdrop-close below never
                // sees a drag gesture (AC-12).
                if (scroll != null)
                {
                    FS1.Core.UI.ScrollViewDragScroll.Enable(scroll, FS1.Core.UI.ScrollAxis.Vertical);
                }

                // Release-based backdrop close (replaces the old tap-anywhere ClickEvent close).
                // The panel fills the whole screen, so a tap that lands anywhere EXCEPT on an
                // item card (or the scrollbar) closes the popup. We deliberately do NOT exclude
                // the whole ScrollView: its transparent viewport spans the full screen width and
                // 60% of the height, so excluding it would leave a large invisible dead band in
                // the centre where taps did nothing — the player taps the empty backdrop beside
                // the items and expects it to close. The exclusion is the visible item content
                // only: the cards and the scrollbar (dragging the scrollbar must not close). We
                // close ONLY on a genuine tap (RELEASE, not press) that neither started NOR ended
                // on that content.
                //
                // The gesture cases this partitions (with the helpers above):
                //  (a) drag over the list      → ScrollViewDragScroll StopPropagation()s its
                //                                 PointerUp, so it never reaches here (AC-12).
                //  (b) icon tap                → the tap lands on a card → suppressed below; the
                //                                 icon also StopPropagation()s its ClickEvent so
                //                                 the tooltip still opens (AC-16 coexists).
                //  (c) tap on a card / scrollbar → suppressed by the on-content checks below.
                //  (d) tap on empty panel OR the empty scroll band → passes both checks, closes.
                panel.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (IsOnRewardContent(evt.target))
                    {
                        pressStartedOnContent.Add(evt.pointerId);
                    }
                    else
                    {
                        pressStartedOnContent.Remove(evt.pointerId);
                    }
                });
                panel.RegisterCallback<PointerUpEvent>(evt =>
                {
                    bool startedOnContent = pressStartedOnContent.Contains(evt.pointerId);
                    pressStartedOnContent.Remove(evt.pointerId);
                    // Press began on an item card / scrollbar (a tap or an interrupted drag) —
                    // never close.
                    if (startedOnContent)
                    {
                        return;
                    }
                    // Release landed on an item card / scrollbar — never close.
                    if (IsOnRewardContent(evt.target))
                    {
                        return;
                    }
                    RequestClose();
                });
                elementsQueried = true;
            }

            if (titleLabel != null)
            {
                titleLabel.text = L(LocRewardTitle);
            }
            if (closeButton != null)
            {
                closeButton.text = L(LocRewardClose);
            }
            BuildList();

            // Reset the cached ScrollView to the top on every open (popups are cached prefab
            // instances, so scrollOffset persists across open/close — UI_TOOLKIT.md §3).
            if (scroll != null)
            {
                scroll.scrollOffset = Vector2.zero;
            }

            // Start (or resume) the clockwise sunburst spin while the popup is visible.
            if (rays != null)
            {
                if (raysRotation == null)
                {
                    raysRotation = rays.schedule.Execute(UpdateRaysRotation).Every(16);
                }
                else
                {
                    raysRotation.Resume();
                }
            }
        }

        protected override void OnPopupClosed()
        {
            CancelIconLoads();
            // Dismiss any open item tooltip (programmatic close doesn't fire the outside-press
            // dismiss) — parity with StoragePopupView / ProductionPopupView.
            ItemTooltip.Hide();
            // Drop any stale per-pointer press-on-content flags so a re-open starts clean.
            pressStartedOnContent.Clear();
            // Stop spinning while hidden — the scheduler would otherwise keep ticking on the
            // still-attached (DontDestroyOnLoad) element.
            raysRotation?.Pause();
            // Release the deferral so the next quest's start dialogue (held back while this
            // popup was up) opens now. Idempotent if the popup was opened by a path that never
            // set the gate (ReactiveProperty only fires on an actual value change).
            rewardPresentationState?.SetPresenting(false);
        }

        // Drives the continuous clockwise spin of the sunburst rays. Time.time-based so the
        // rate is frame-rate independent; wraps at 360 to keep the angle bounded. Positive
        // degrees rotate clockwise in UI Toolkit (Y-down, as in CSS).
        private void UpdateRaysRotation()
        {
            if (rays == null)
            {
                return;
            }
            float deg = (UnityEngine.Time.time * RaysDegreesPerSecond) % 360f;
            rays.style.rotate = new Rotate(Angle.Degrees(deg));
        }

        protected override void OnLocaleChanged()
        {
            if (titleLabel != null)
            {
                titleLabel.text = L(LocRewardTitle);
            }
            if (closeButton != null)
            {
                closeButton.text = L(LocRewardClose);
            }
        }

        private void QueryElements()
        {
            titleLabel = root.Q<StrokeFillLabel>("reward-popup__title");
            scroll = root.Q<ScrollView>("reward-popup__scroll");
            list = root.Q<VisualElement>("reward-popup__list");
            closeButton = root.Q<Button>("reward-popup__close");
            rays = root.Q<VisualElement>("reward-popup__rays");
            raysImg = root.Q<Image>("reward-popup__rays-img");
            if (raysImg != null)
            {
                raysImg.image = raysTexture;
                raysImg.scaleMode = ScaleMode.StretchToFill;
            }
        }

        private void BuildList()
        {
            if (list == null)
            {
                return;
            }

            CancelIconLoads();
            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            list.Clear();
            if (pendingEntries == null)
            {
                return;
            }

            foreach (RewardEntry entry in pendingEntries)
            {
                var card = new VisualElement();
                card.AddToClassList("reward-popup__card");

                var slot = new VisualElement();
                slot.AddToClassList("reward-popup__slot");

                // Reward icons turn the grade glow ON (item-icon--bg) — the rarity wash the
                // storage grid omits. The amount shows inside (bottom-right), grade bar at
                // the bottom edge.
                var icon = new ItemIconView();
                icon.AddToClassList("item-icon--bg");
                // compact: abbreviate the granted amount ("1.2K") — a reward grant can be large
                // and the full "1,234" overflows the icon's count badge.
                icon.Bind(null, entry.Grade, entry.Amount, enhanceLevel: 0, showQuantity: true,
                    compact: true);
                // Pressing the icon shows the shared click-anchored tooltip (mirrors
                // StoragePopupView). The icon StopPropagation()s its ClickEvent, so the tap
                // never reaches the panel backdrop-close.
                icon.EnableTooltip(entry.Name, entry.TypeText, entry.Description);
                slot.Add(icon);
                card.Add(slot);

                // Name uses the 8-direction StrokeFillLabel (same as the title) so it reads
                // over the bright/varied reward art. strokeOffset 4 suits the 48px size.
                var nameLabel = new StrokeFillLabel { text = entry.Name, strokeOffset = 3f };
                nameLabel.AddToClassList("reward-popup__name");
                card.Add(nameLabel);

                list.Add(card);

                LoadIconAsync(icon, entry, ct).Forget();
            }
        }

        private async UniTaskVoid LoadIconAsync(ItemIconView icon, RewardEntry entry, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(entry.IconAddress))
            {
                return;
            }
            Texture2D tex;
            try
            {
                tex = await iconService.LoadIconAsync(entry.IconAddress, ct);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested || tex == null)
            {
                return;
            }
            // compact: keep the abbreviated count format after the icon texture resolves
            // (must match the initial Bind above, else the number would switch to full form).
            icon.Bind(tex, entry.Grade, entry.Amount, enhanceLevel: 0, showQuantity: true,
                compact: true);
        }

        private void CancelIconLoads()
        {
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
        }

        // True when the event target is an item card (the visible "아이템 아이콘" region) or the
        // ScrollView's scrollbar — the two sub-regions a backdrop-close must spare. Uses a
        // TARGET-ANCESTOR walk (not a geometric worldBound.Contains test): the geometric test
        // misfires on the ScrollView's elastic-overscroll padding and on children that overflow
        // the viewport bounds, so the suppression must be hit-test based. We intentionally do NOT
        // treat the whole ScrollView as content — its transparent viewport is full-width, so taps
        // in its empty band must still close (see the close-callback comment above).
        private bool IsOnRewardContent(IEventHandler target)
        {
            var element = target as VisualElement;
            while (element != null)
            {
                // An item card (icon + name) — the region the player must be able to tap (e.g.
                // for the tooltip) without closing.
                if (element.ClassListContains("reward-popup__card"))
                {
                    return true;
                }
                // The scrollbar — present only when the grant overflows; dragging it to scroll
                // must not close the popup.
                if (element is Scroller)
                {
                    return true;
                }
                element = element.parent;
            }
            return false;
        }

        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }
    }
}
