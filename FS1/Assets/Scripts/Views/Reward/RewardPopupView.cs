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
    /// MainViewModel from a main-quest row) so the popup itself holds no CMS dependency —
    /// any item-acquisition path can construct these and open the popup.
    /// </summary>
    public readonly struct RewardEntry
    {
        public readonly string IconAddress;
        public readonly string Name;
        public readonly EItemGrade Grade;
        public readonly long Amount;

        public RewardEntry(string iconAddress, string name, EItemGrade grade, long amount)
        {
            IconAddress = iconAddress;
            Name = name;
            Grade = grade;
            Amount = amount;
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
        private VisualElement list;
        private Button closeButton;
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
                // "탭하여 닫기" — tapping anywhere on the popup closes it (the bottom hint is
                // just the visible cue). The panel fills the screen.
                panel.RegisterCallback<ClickEvent>(_ => RequestClose());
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
                icon.Bind(null, entry.Grade, entry.Amount, enhanceLevel: 0, showQuantity: true);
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
            icon.Bind(tex, entry.Grade, entry.Amount, enhanceLevel: 0, showQuantity: true);
        }

        private void CancelIconLoads()
        {
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
        }

        private static string L(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }
    }
}
