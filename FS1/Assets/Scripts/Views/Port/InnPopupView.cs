using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.Utility;
using FS1.Factories;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // 여관 (Inn) hire popup, opened over the Port HUD from PortHudView's 여관 building
    // tile via the parameterless PopupFactory<InnPopupView>. The visual is the
    // centered gold-bordered 3-card panel (inn-popup-view.uss).
    //
    // Data: on open, InnPopupViewModel fetches the current port's hireable-crew
    // snapshot (crew/port_status) when the cached one is expired, then this View
    // binds up to 3 cards with the crew NAME (from the crew's backing item),
    // INTIMACY (server, 0 today), and HIRE COST (HireItemAmount). When the inn has
    // no hireable crews, the 3 cards are hidden and a centered "no crews" message
    // shows. The card RARITY, the three SKILL lines, and the GIFT price stay as the
    // design's fixed placeholder text — those have no CMS source yet (product
    // decision); only name/intimacy/cost are real.
    //
    // 고용하기 (hire) → crew/hire; on an expired inn (client pre-check OR the server's
    // CodeInnExpired) it toasts "여관 정보가 만료되었습니다" and re-fetches. 선물하기 (gift)
    // is not implemented yet — it toasts "아직 구현되지 않은 기능입니다".
    //
    // ViewKey => EUiView.Inn reports open/close to PopupVisibilityState (quest seam).
    [RequireComponent(typeof(UIDocument))]
    public sealed class InnPopupView : PopupViewBase
    {
        // Localization tables + keys (resolved via CmsLocalization.Get(table, key, fallback)).
        private const string TableCommonUI = "CommonUI";
        private const string TableConstraint = "ConstraintMessage";
        private const string LocDisclaimerKey = "Loc_Inn_HireDisclaimer";
        private const string LocNoCrewKey = "Loc_Inn_NoCrew";
        private const string LocRefreshCountdownKey = "Loc_Inn_RefreshCountdown"; // "{0}" = HH:MM:SS
        private const string LocIntimacyKey = "Loc_Inn_Intimacy";                 // "{0}" = value (… / 100)
        private const string LocGiftNotYetKey = "Loc_FeatureNotYetAvailable";     // shared with UnlockService
        private const string LocInnExpiredKey = "Loc_InnExpired";                 // ConstraintMessage (client guard)
        private const string LocNotEnoughGoldKey = "Loc_NotEnoughGold";           // ConstraintMessage (afford guard)
        private const string LocHireConfirmKey = "Loc_Inn_HireConfirm";           // confirm-before-hire prompt

        // Korean fallbacks — shown if the locale table lacks the entry (CmsLocalization.Get).
        private const string FallbackNoCrew = "고용할 수 있는 동료가 없습니다";
        private const string FallbackRefreshCountdown = "갱신까지 {0}";
        private const string FallbackIntimacy = "{0} / 100";
        private const string FallbackGift = "아직 구현되지 않은 기능입니다";
        private const string FallbackInnExpired = "여관 정보가 만료되었습니다";
        private const string FallbackNotEnoughGold = "골드가 부족합니다";
        private const string FallbackHireConfirm =
            "고용 실패 시 해당 동료는 이 항구의 여관에서 떠납니다. 그래도 고용을 시도하시겠습니까?";

        private const string GoldIconAddress = "Item_Gold";

        // The three card root element names (BEM modifiers from the UXML).
        private static readonly string[] CardNames =
        {
            "inn-popup__card--elena",
            "inn-popup__card--leo",
            "inn-popup__card--isa",
        };

        private InnPopupViewModel viewModel;
        private IAssetLoader assetLoader;
        private ConfirmPopupFactory confirmPopupFactory;

        private Button closeButton;
        private Label disclaimerLabel;
        private Label refreshTimeLabel;
        private Label emptyLabel;
        private VisualElement[] portraitFigures;
        private List<VisualElement> priceIcons;

        // Per-card bound elements (index-aligned with CardNames).
        private VisualElement[] cards;
        private Label[] cardNameLabels;
        private Label[] cardIntimacyLabels;
        private VisualElement[] cardBars;
        private Label[] cardHirePriceLabels;
        private Button[] hireButtons;
        private Button[] giftButtons;
        // The crew_no each card currently binds (default = empty card slot).
        private CrewNo[] cardCrewNos;
        // The portrait address currently loaded into each card's figure — the stale-load
        // guard so a slow load that resolves after the card rebound does not paint the wrong crew.
        private string[] cardPortraitAddresses;

        // Live 시:분:초 refresh countdown — scheduled while the popup is open, paused on close.
        private IVisualElementScheduledItem refreshTick;

        private bool elementsQueried;

        protected override EUiView? ViewKey => EUiView.Inn;

        [Inject]
        public void Construct(
            InnPopupViewModel viewModel, IAssetLoader assetLoader, ConfirmPopupFactory confirmPopupFactory)
        {
            this.viewModel = viewModel;
            this.assetLoader = assetLoader;
            this.confirmPopupFactory = confirmPopupFactory;
        }

        protected override void OnPopupOpened()
        {
            if (!elementsQueried)
            {
                QueryElements();
                elementsQueried = true;
            }

            RefreshLocalizedTexts();
            // Fetch (when expired) then bind the cards + apply the tutorial layout (which starts
            // or pauses the countdown). Popup is already shown; it populates a frame later. The
            // countdown is started inside ApplyTutorialLayout once the tutorial state is known.
            // Binding is a SINGLE explicit pass (here + the hire handler) — there is no reactive
            // Crews subscription, so each open/hire rebinds exactly once (no double-bind churn).
            RefreshInnAsync().Forget();
        }

        protected override void OnPopupClosed()
        {
            // Stop ticking the countdown while the popup is hidden (the prefab instance is
            // cached; OnPopupOpened resumes it).
            refreshTick?.Pause();
        }

        protected override void OnLocaleChanged()
        {
            RefreshLocalizedTexts();
            UpdateRefreshCountdown();
            // Re-render the cards so the localized intimacy text + the empty-state label swap locale.
            if (elementsQueried)
            {
                BindCards(viewModel.Crews.Value);
                ApplyTutorialLayout(viewModel.IsTutorialInn);
            }
        }

        private void QueryElements()
        {
            closeButton = root.Q<Button>("inn-popup__close");
            disclaimerLabel = root.Q<Label>("inn-popup__disclaimer");
            refreshTimeLabel = root.Q<Label>("inn-popup__refresh-time");
            emptyLabel = root.Q<Label>("inn-popup__empty");
            portraitFigures = new[]
            {
                root.Q<VisualElement>("inn-popup__portrait-figure--elena"),
                root.Q<VisualElement>("inn-popup__portrait-figure--leo"),
                root.Q<VisualElement>("inn-popup__portrait-figure--isa"),
            };
            priceIcons = root.Query<VisualElement>(className: "inn-popup__price-ico").ToList();

            int n = CardNames.Length;
            cards = new VisualElement[n];
            cardNameLabels = new Label[n];
            cardIntimacyLabels = new Label[n];
            cardBars = new VisualElement[n];
            cardHirePriceLabels = new Label[n];
            hireButtons = new Button[n];
            giftButtons = new Button[n];
            cardCrewNos = new CrewNo[n];
            cardPortraitAddresses = new string[n];

            for (int i = 0; i < n; i++)
            {
                VisualElement card = root.Q<VisualElement>(CardNames[i]);
                cards[i] = card;
                if (card == null)
                {
                    continue;
                }
                cardNameLabels[i] = card.Q<Label>(className: "inn-popup__cname");
                cardIntimacyLabels[i] = card.Q<Label>(className: "inn-popup__intim-val");
                cardBars[i] = card.Q<VisualElement>(className: "inn-popup__bar");
                hireButtons[i] = card.Q<Button>(className: "inn-popup__btn-hire");
                giftButtons[i] = card.Q<Button>(className: "inn-popup__btn-gift");
                if (hireButtons[i] != null)
                {
                    cardHirePriceLabels[i] = hireButtons[i].Q<Label>(className: "inn-popup__price-num");
                    int captured = i;
                    hireButtons[i].clicked += () => OnHireClicked(captured);
                }
                if (giftButtons[i] != null)
                {
                    giftButtons[i].clicked += OnGiftClicked;
                }
            }

            if (closeButton != null)
            {
                closeButton.clicked += RequestClose;
            }
            AssignGoldIconsAsync().Forget();
        }

        // Fetch the inn (only when the cached snapshot is expired), then bind cards.
        private async UniTaskVoid RefreshInnAsync()
        {
            // FetchAsync self-gates the server call — PortInnService skips the crew/port_status
            // round-trip when CrewStore already holds a fresh snapshot for this port — and always
            // re-reads the CURRENT port's snapshot into Crews. So the cards bind the right port
            // whether or not a fetch happened (cross-port correctness comes from the store being
            // keyed by port_no, not from a VM flag). This explicit bind is the sole binding path,
            // so it also covers the empty-inn case deterministically.
            await viewModel.FetchAsync();
            BindCards(viewModel.Crews.Value);
            ApplyTutorialLayout(viewModel.IsTutorialInn);
        }

        // Tutorial inn (owned crew count 2 → server forces CrewNoTutorial, inn_updated_sec 0):
        // hide ONLY the refresh-time stamp (no countdown to show) and pause the tick — the header
        // itself stays visible so its close button remains. Normal: show the stamp and run the
        // 시:분:초 countdown.
        private void ApplyTutorialLayout(bool tutorial)
        {
            if (refreshTimeLabel != null)
            {
                refreshTimeLabel.style.display = tutorial ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (tutorial)
            {
                refreshTick?.Pause();
            }
            else
            {
                StartRefreshCountdown();
            }
        }

        // Bind up to 3 cards from the crew list; hide unused cards. When the inn is
        // empty, hide every card and show the centered "no crews" message.
        private void BindCards(IReadOnlyList<InnPopupViewModel.InnCrew> crews)
        {
            int count = crews?.Count ?? 0;
            bool empty = count == 0;

            if (emptyLabel != null)
            {
                emptyLabel.text = CmsLocalization.Get(TableCommonUI, LocNoCrewKey, FallbackNoCrew);
                emptyLabel.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            }

            for (int i = 0; i < cards.Length; i++)
            {
                // Constant popup size + left-aligned crews: every one of the 3 slots ALWAYS keeps
                // its 378px footprint (display:flex); an unfilled slot is merely INVISIBLE
                // (visibility:hidden), never collapsed. So N crews fill the leftmost N slots and the
                // rest stay blank-but-present — the popup never resizes with the crew count. The
                // 0-crew "no crew" message overlays the (all-hidden) slots via absolute positioning.
                bool show = i < count;
                if (cards[i] != null)
                {
                    cards[i].style.display = DisplayStyle.Flex;
                    cards[i].style.visibility = show ? Visibility.Visible : Visibility.Hidden;
                }
                if (!show)
                {
                    cardCrewNos[i] = default;
                    cardPortraitAddresses[i] = null;
                    continue;
                }

                InnPopupViewModel.InnCrew crew = crews[i];
                cardCrewNos[i] = crew.CrewNo;
                if (cardNameLabels[i] != null)
                {
                    cardNameLabels[i].text = crew.Name;
                }
                // Intimacy = the hire success-rate signal: the value text + the bar share a tier
                // color (t1 red/low … t5 green/high) and the bar width = the intimacy %.
                int intimacy = Mathf.Clamp(crew.Intimacy, 0, 100);
                int tier = IntimacyTier(intimacy);
                if (cardIntimacyLabels[i] != null)
                {
                    cardIntimacyLabels[i].text = string.Format(
                        CmsLocalization.Get(TableCommonUI, LocIntimacyKey, FallbackIntimacy), intimacy);
                    ApplyTierClass(cardIntimacyLabels[i], "inn-popup__intim-val", tier);
                }
                if (cardBars[i] != null)
                {
                    cardBars[i].style.width = Length.Percent(intimacy);
                    ApplyTierClass(cardBars[i], "inn-popup__bar", tier);
                }
                if (cardHirePriceLabels[i] != null)
                {
                    cardHirePriceLabels[i].text = NumberFormatter.FormatThousands(crew.HireCost);
                }
                // Paint the crew's REAL portrait (CmsCrewRow.Sprite) into this card's figure.
                LoadCardPortraitAsync(i, crew.Sprite).Forget();
            }
        }

        // 고용하기 click → confirm first (a FAILED hire makes the crew LEAVE this inn — the
        // warning text), then run the actual hire only on confirm.
        private void OnHireClicked(int index)
        {
            if (cardCrewNos[index].Value == 0)
            {
                return;
            }
            // Tutorial inn: hire the tutorial crew directly, WITHOUT the confirm prompt.
            if (viewModel.IsTutorialInn)
            {
                OnHireConfirmedAsync(index).Forget();
                return;
            }
            confirmPopupFactory.Open(
                CmsLocalization.Get(TableCommonUI, LocHireConfirmKey, FallbackHireConfirm),
                onConfirm: () => OnHireConfirmedAsync(index).Forget());
        }

        // The actual hire (after the confirm). On an expired inn (client pre-check or the
        // server's CodeInnExpired), toast + re-fetch so the popup reflects the new inn. On a
        // normal success, re-fetch so the just-hired (now owned) crew drops off the inn; a
        // TUTORIAL success defers that crew/port_status to the next popup open / PortScene re-entry.
        private async UniTaskVoid OnHireConfirmedAsync(int index)
        {
            CrewNo crewNo = cardCrewNos[index];
            if (crewNo.Value == 0)
            {
                return;
            }

            InnPopupViewModel.HireOutcome outcome = await viewModel.HireAsync(crewNo);
            switch (outcome)
            {
                case InnPopupViewModel.HireOutcome.Success:
                    // HireAsync already overwrote the inn cache from the hire RESPONSE (no
                    // crew/port_status round-trip) — the just-hired crew is gone. Refresh the popup
                    // from that cache. For a tutorial hire the response inn is empty + inn_updated 0,
                    // so the now-normal inn is fetched on the NEXT popup open (RefreshInnAsync →
                    // IsExpired) or a PortScene re-entry that reopens it.
                    BindCards(viewModel.Crews.Value);
                    ApplyTutorialLayout(viewModel.IsTutorialInn);
                    break;
                case InnPopupViewModel.HireOutcome.ExpiredClient:
                    // Client pre-check blocked it (no request sent) → toast + refresh the inn.
                    ToastMsg.Show(CmsLocalization.Get(TableConstraint, LocInnExpiredKey, FallbackInnExpired));
                    await viewModel.FetchAsync();
                    BindCards(viewModel.Crews.Value);
                    break;
                case InnPopupViewModel.HireOutcome.ExpiredServer:
                    // Server CodeInnExpired → ServerErrorService already toasted it; just refresh.
                    await viewModel.FetchAsync();
                    BindCards(viewModel.Crews.Value);
                    break;
                case InnPopupViewModel.HireOutcome.CannotAfford:
                    // Client affordability pre-check blocked it (no request sent) → toast only; the
                    // inn snapshot is unchanged, so no re-fetch/rebind is needed.
                    ToastMsg.Show(
                        CmsLocalization.Get(TableConstraint, LocNotEnoughGoldKey, FallbackNotEnoughGold));
                    break;
                default:
                    // Failed: the server reject (e.g. insufficient item) already toasts via the
                    // shared ServerError path; nothing more to do here.
                    break;
            }
        }

        // 선물하기 — not implemented yet (shared "feature not yet available" message).
        private void OnGiftClicked()
        {
            ToastMsg.Show(CmsLocalization.Get(TableCommonUI, LocGiftNotYetKey, FallbackGift));
        }

        // Hire success-rate (intimacy) tier 1–5 from the 0–100 value: 1 = 0–19 (red, low success)
        // … 5 = 80–100 (green, high). Boundaries match the common.uss --intimacy-N tokens.
        private static int IntimacyTier(int intimacy)
        {
            if (intimacy < 20)
            {
                return 1;
            }
            if (intimacy < 40)
            {
                return 2;
            }
            if (intimacy < 60)
            {
                return 3;
            }
            if (intimacy < 80)
            {
                return 4;
            }
            return 5;
        }

        // Swap the tier color modifier on an element: drop "{baseClass}--t1".."--t5", add the
        // computed "{baseClass}--t{tier}". Used for both the intimacy value label and its bar.
        private static void ApplyTierClass(VisualElement element, string baseClass, int tier)
        {
            if (element == null)
            {
                return;
            }
            for (int t = 1; t <= 5; t++)
            {
                element.RemoveFromClassList($"{baseClass}--t{t}");
            }
            element.AddToClassList($"{baseClass}--t{tier}");
        }

        // Load the crew's portrait (Addressables address = CmsCrewRow.Sprite) into card `index`'s
        // figure. Tries Texture2D then falls back to Sprite.texture (crew art imports as Sprite),
        // mirroring AssignGoldIconsAsync. The address is recorded as a stale-load guard: if the
        // card rebinds to another crew (or empties) while this awaits, the late result is dropped.
        private async UniTaskVoid LoadCardPortraitAsync(int index, string address)
        {
            cardPortraitAddresses[index] = address;
            VisualElement figure = index < portraitFigures.Length ? portraitFigures[index] : null;
            if (figure == null || string.IsNullOrEmpty(address))
            {
                return;
            }

            Texture2D tex = await assetLoader.TryLoadCachedAsync<Texture2D>(address);
            if (tex == null)
            {
                Sprite sprite = await assetLoader.TryLoadCachedAsync<Sprite>(address);
                if (sprite != null)
                {
                    tex = sprite.texture;
                }
            }

            // Stale-load guard: the card may have rebound to a different crew while awaiting.
            if (cardPortraitAddresses[index] != address)
            {
                return;
            }
            if (tex != null)
            {
                figure.style.backgroundImage = new StyleBackground(tex);
            }
        }

        // Start (or resume) the 1-second 시:분:초 refresh countdown, updating once immediately so
        // the header is correct the instant the popup opens. The scheduled item is created once
        // (lazily) and paused/resumed across open/close.
        private void StartRefreshCountdown()
        {
            UpdateRefreshCountdown();
            if (refreshTick == null)
            {
                refreshTick = root.schedule.Execute(UpdateRefreshCountdown).Every(1000);
            }
            else
            {
                refreshTick.Resume();
            }
        }

        // Header label: "갱신까지 HH:MM:SS" — the live remaining time until the inn refreshes,
        // formatted through the shared DurationHms.FormatColon (시:분:초). 00:00:00 once expired
        // (the next open re-fetches a fresh snapshot).
        private void UpdateRefreshCountdown()
        {
            if (refreshTimeLabel != null)
            {
                refreshTimeLabel.text = string.Format(
                    CmsLocalization.Get(TableCommonUI, LocRefreshCountdownKey, FallbackRefreshCountdown),
                    DurationHms.FormatColon(viewModel.RemainingSec()));
            }
        }

        private async UniTaskVoid AssignGoldIconsAsync()
        {
            if (priceIcons == null || priceIcons.Count == 0)
            {
                return;
            }

            Texture2D tex = await assetLoader.TryLoadCachedAsync<Texture2D>(GoldIconAddress);
            if (tex == null)
            {
                Sprite sprite = await assetLoader.TryLoadCachedAsync<Sprite>(GoldIconAddress);
                if (sprite != null)
                {
                    tex = sprite.texture;
                }
            }

            if (tex == null)
            {
                return;
            }

            foreach (VisualElement ico in priceIcons)
            {
                if (ico != null)
                {
                    ico.style.backgroundImage = new StyleBackground(tex);
                }
            }
        }

        private void RefreshLocalizedTexts()
        {
            if (disclaimerLabel != null)
            {
                disclaimerLabel.text = LocalizationSettings.StringDatabase
                    .GetLocalizedString(TableCommonUI, LocDisclaimerKey);
            }
            // refreshTimeLabel is driven by the live 시:분:초 countdown (UpdateRefreshCountdown),
            // not the localization table.
        }
    }
}
